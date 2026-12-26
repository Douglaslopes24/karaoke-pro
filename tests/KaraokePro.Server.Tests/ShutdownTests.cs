using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace KaraokePro.Server.Tests;

public sealed class ShutdownTests
{
    [Fact]
    public async Task Ao_encerrar_solta_o_banco_e_o_arquivo_de_registro()
    {
        var folder = Directory.CreateTempSubdirectory("karaokepro-fim-").FullName;
        var server = await TestServer.StartAsync(folder);
        await server.DisposeAsync();

        AssertReleased(folder);
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task Se_nao_consegue_abrir_o_registro_diz_por_que_e_nada_fica_preso()
    {
        var folder = Directory.CreateTempSubdirectory("karaokepro-fim-").FullName;
        await Assert.ThrowsAsync<InvalidOperationException>(() => TestServer.StartAsync(folder, configure: services => services.AddHostedService<NoNetwork>()));

        AssertReleased(folder);
        var log = await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(folder, "registros"))[0]);
        Assert.Contains("GRAVE KaraokeServer: O servidor não conseguiu abrir | InvalidOperationException: A rede não respondeu.", log);
        Assert.Contains("Causa: SocketException: ", log);
        Assert.Contains(nameof(NoNetwork), log);

        // Resolvido o problema, abre como se nada tivesse acontecido.
        await (await TestServer.StartAsync(folder)).DisposeAsync();
        AssertReleased(folder);
        Directory.Delete(folder, recursive: true);
    }

    private static void AssertReleased(string folder)
    {
        // Sem diário pendente: o arquivo do banco sozinho já é uma cópia completa.
        Assert.Equal(["karaokepro.db"], Directory.GetFiles(folder, "karaokepro.db*").Select(Path.GetFileName));
        foreach (var file in new[] { Path.Combine(folder, "karaokepro.db"), Assert.Single(Directory.GetFiles(Path.Combine(folder, "registros"))) })
        {
            // Abrir sem compartilhar só funciona se ninguém mais estiver com o arquivo.
            using var exclusive = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.True(exclusive.Length > 0);
        }
    }

    private sealed class NoNetwork : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("A rede não respondeu.", new SocketException((int)SocketError.NetworkDown));

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
