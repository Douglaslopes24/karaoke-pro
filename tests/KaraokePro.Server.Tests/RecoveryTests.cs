using System.Net;
using System.Text.Json;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Diagnostics;
using KaraokePro.Server.Security;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Server.Tests;

/// <summary>O que o servidor faz quando algo dele estraga.</summary>
public sealed class RecoveryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("karaokepro-socorro-").FullName;

    [Fact]
    public async Task Banco_estragado_volta_a_copia_do_dia_e_o_painel_conta()
    {
        await using (var server = await TestServer.StartAsync(_folder))
        {
            using var tablet = await server.PairAsync();
            await tablet.PostAsync("/api/participants", new { name = "Ana" });
            var keeper = server.Get<Housekeeping>();
            Assert.True(keeper.Tidy());
            Assert.False(keeper.Tidy());
            await tablet.PostAsync("/api/participants", new { name = "Rui" });
            Assert.Equal(["Ana", "Rui"], await NamesAsync(tablet));
        }

        using (var file = File.OpenWrite(Path.Combine(_folder, "karaokepro.db")))
        {
            file.Write(new byte[4096]);
        }

        await using var again = await TestServer.StartAsync(_folder);
        using var panel = await again.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
        Assert.Equal(["Ana"], await NamesAsync(panel));
        var system = await panel.GetJsonAsync("/api/system");
        Assert.False(system.GetProperty("isDamaged").GetBoolean());
        Assert.Equal(system.GetProperty("copiedAt").GetDateTimeOffset(), system.GetProperty("restoration").GetProperty("copiedAt").GetDateTimeOffset());
        Assert.True(File.Exists(system.GetProperty("restoration").GetProperty("damagedFile").GetString()));
    }

    [Fact]
    public async Task Copia_do_dia_seguinte_so_e_feita_quando_a_ultima_envelhece()
    {
        await using var server = await TestServer.StartAsync(_folder);
        var (keeper, database) = (server.Get<Housekeeping>(), server.Get<Database>());
        Assert.True(keeper.Tidy());
        var first = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "copias")));
        File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddHours(-19));
        Assert.False(keeper.Tidy());
        File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddHours(-21));
        Assert.True(keeper.Tidy());
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "copias")).Length);
        Assert.InRange(DateTimeOffset.UtcNow - database.LastCopyAt()!.Value, TimeSpan.Zero, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Banco_que_estraga_com_o_programa_aberto_e_explicado_e_consertado_ao_reabrir()
    {
        await using (var server = await TestServer.StartAsync(_folder))
        {
            using var panel = await server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
            await panel.PostAsync("/api/participants", new { name = "Ana" });
            server.Get<Housekeeping>().Tidy();

            var database = server.Get<Database>();
            Assert.Throws<SqliteException>(() => database.Read<int>(_ => throw new SqliteException("estragou", 11)));
            Assert.True((await panel.GetJsonAsync("/api/system")).GetProperty("isDamaged").GetBoolean());
        }

        // O começo do arquivo está bom. Só uma conferência completa acha o estrago, e ela é feita porque ele foi notado antes.
        using (var file = File.OpenWrite(Path.Combine(_folder, "karaokepro.db")))
        {
            file.Position = 8192;
            file.Write(Enumerable.Repeat((byte)0xEE, 40_000).ToArray());
        }

        await using var again = await TestServer.StartAsync(_folder);
        using var tablet = await again.PairAsync();
        Assert.Equal(["Ana"], await NamesAsync(tablet));
        Assert.NotNull(again.Get<Database>().Restoration);
    }

    [Fact]
    public async Task Com_outro_programa_segurando_o_banco_quem_esta_na_festa_ainda_manda()
    {
        var time = new FakeTime();
        TestClient tablet;
        await using (var server = await TestServer.StartAsync(_folder, configure: services => services.AddSingleton<TimeProvider>(time)))
        {
            tablet = await server.PairAsync(name: "Tablet da sala");
            time.Advance(TimeSpan.FromMinutes(7));
            using var other = new SqliteConnection($"Data Source={server.Get<Database>().FilePath};Pooling=False");
            other.Open();
            other.Execute("BEGIN IMMEDIATE;");

            await tablet.PutAsync("/api/sound/volume", new { music = 15 });
            await tablet.PostAsync("/api/stage/stop");
            Assert.Equal(time.GetUtcNow(), Seen(server), TimeSpan.FromSeconds(1));

            other.Execute("COMMIT;");
        }

        await using var again = await TestServer.StartAsync(_folder);
        Assert.Equal(time.GetUtcNow(), Seen(again), TimeSpan.FromSeconds(1));
        Assert.Equal(15, again.Get<SettingsStore>().Get<SoundSettings>().MusicVolume);
        tablet.Dispose();

        static DateTimeOffset Seen(TestServer server) => Assert.Single(server.Get<DeviceDirectory>().List()).LastSeenAt;
    }

    [Fact]
    public async Task Gravacao_recusada_vira_um_aviso_que_se_entende()
    {
        await using var server = await TestServer.StartAsync(_folder);
        using var panel = await server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
        server.Get<Database>().Write(c => c.Execute("CREATE TRIGGER cheio BEFORE INSERT ON settings BEGIN SELECT RAISE(ABORT, 'sem espaço'); END;"));
        var answer = await panel.PatchAsync("/api/settings/stage", new { announceSeconds = 17 }, HttpStatusCode.ServiceUnavailable);
        Assert.Equal(("dados_indisponiveis", "O karaokê não conseguiu gravar os dados."), (answer.GetProperty("error").GetString(), answer.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task Servico_que_falha_recomeca_sozinho_ate_o_programa_fechar()
    {
        using var service = new Unlucky { Rest = TimeSpan.FromMilliseconds(20) };
        await service.StartAsync(CancellationToken.None);
        for (var i = 0; i < 500 && service.Runs < 3; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(3, service.Runs);
        await service.StopAsync(CancellationToken.None);
        Assert.True(service.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(3, service.Runs);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static async Task<IEnumerable<string>> NamesAsync(TestClient client)
        => (await client.GetJsonAsync("/api/participants")).EnumerateArray().Select(p => p.GetProperty("name").GetString()!).Order(StringComparer.Ordinal);

    private sealed class Unlucky() : LastingService(NullLogger.Instance)
    {
        public int Runs { get; private set; }

        protected override async Task RunAsync(CancellationToken stopping)
        {
            Runs++;
            if (Runs < 3)
            {
                throw new InvalidOperationException("azar");
            }

            await Task.Delay(Timeout.Infinite, stopping);
        }
    }
}
