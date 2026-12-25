namespace KaraokePro.Server.Tests;

public sealed class ShutdownTests
{
    [Fact]
    public async Task Ao_encerrar_solta_o_banco_e_o_arquivo_de_registro()
    {
        var folder = Directory.CreateTempSubdirectory("karaokepro-fim-").FullName;
        var server = await TestServer.StartAsync(folder);
        await server.DisposeAsync();

        // Sem diário pendente: o arquivo do banco sozinho já é uma cópia completa.
        Assert.Equal(["karaokepro.db"], Directory.GetFiles(folder, "karaokepro.db*").Select(Path.GetFileName));
        foreach (var file in new[] { Path.Combine(folder, "karaokepro.db"), Assert.Single(Directory.GetFiles(Path.Combine(folder, "registros"))) })
        {
            // Abrir sem compartilhar só funciona se ninguém mais estiver com o arquivo.
            using var exclusive = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.True(exclusive.Length > 0);
        }

        Directory.Delete(folder, recursive: true);
    }
}
