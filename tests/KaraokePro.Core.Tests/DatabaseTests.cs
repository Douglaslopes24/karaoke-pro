using KaraokePro.Core.Data;
using KaraokePro.Core.Settings;

namespace KaraokePro.Core.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Migrar_duas_vezes_nao_altera_nada()
    {
        using var database = new Database(_temp.File("a.db"));
        var first = database.Migrate();
        var second = database.Migrate();

        Assert.Equal(first, second);
        Assert.Equal(Database.LoadMigrations()[^1].Version, first);
    }

    [Fact]
    public void Migracoes_tem_numeros_em_sequencia()
    {
        var versions = Database.LoadMigrations().Select(m => m.Version).ToList();
        Assert.Equal(Enumerable.Range(1, versions.Count), versions);
    }

    [Fact]
    public void Atualizar_um_banco_com_dados_guarda_uma_copia_antes()
    {
        var database = _temp.CreateDatabase();
        database.Write(c => c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ('x', '1', 0)"));
        // Simula um banco de versão anterior, em que a última migração ainda não rodou.
        var last = Database.LoadMigrations()[^1].Version;
        if (last == 1)
        {
            return;
        }

        database.Write(c => c.Execute("DELETE FROM schema_migrations WHERE version = $v", ("$v", last)));
        Assert.ThrowsAny<Exception>(() => database.Migrate());

        var copy = Assert.Single(Directory.GetFiles(_temp.File("copias")));
        using var restored = new Database(copy);
        Assert.Equal("1", restored.Read(c => c.Scalar<string>("SELECT value FROM settings WHERE section = 'x'")));
    }

    [Fact]
    public void Erro_no_meio_da_gravacao_desfaz_tudo()
    {
        var database = _temp.CreateDatabase();
        Assert.Throws<InvalidOperationException>(() => database.Write(c =>
        {
            c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ('meio', '1', 0)");
            throw new InvalidOperationException();
        }));

        Assert.Equal(0, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM settings WHERE section = 'meio'")));
    }

    [Fact]
    public async Task Gravacoes_simultaneas_nao_dao_banco_ocupado()
    {
        var database = _temp.CreateDatabase();
        await Parallel.ForEachAsync(Enumerable.Range(0, 200), async (i, _) =>
        {
            await Task.Yield();
            database.Write(c => c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ($s, '1', 0)", ("$s", $"n{i}")));
        });

        Assert.Equal(200, database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM settings WHERE section LIKE 'n%'")));
    }

    [Fact]
    public void Configuracao_volta_ao_padrao_se_o_valor_estiver_corrompido()
    {
        var database = _temp.CreateDatabase();
        database.Write(c => c.Execute("INSERT INTO settings (section, value, updated_at) VALUES ('server', '{quebrado', 0)"));

        Assert.Equal("Karaokê Pro", new SettingsStore(database).Get<ServerSettings>().Name);
    }

    [Fact]
    public void Configuracao_persiste_avisa_e_e_trazida_aos_limites()
    {
        var database = _temp.CreateDatabase();
        var store = new SettingsStore(database);
        var changes = new List<string>();
        store.Changed += changes.Add;

        store.Update<ServerSettings>(s => s with { Name = "  Karaokê da Sala  ", HttpPort = 99999 });
        store.Update<ServerSettings>(s => s with { Name = "Karaokê da Sala" });

        var reloaded = new SettingsStore(database).Get<ServerSettings>();
        Assert.Equal("Karaokê da Sala", reloaded.Name);
        Assert.Equal(80, reloaded.HttpPort);
        Assert.Equal(["server"], changes);
    }
}
