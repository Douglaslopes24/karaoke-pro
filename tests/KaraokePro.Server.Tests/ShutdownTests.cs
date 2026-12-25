namespace KaraokePro.Server.Tests;

public sealed class ShutdownTests
{
    [Fact]
    public async Task Ao_encerrar_solta_o_banco_e_o_arquivo_de_registro()
    {
        var folder = Directory.CreateTempSubdirectory("karaokepro-fim-").FullName;
        var server = await TestServer.StartAsync(folder);
        await server.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var log = Assert.Single(Directory.GetFiles(Path.Combine(folder, "registros")));
        // Abrir sem compartilhar só funciona se ninguém mais estiver com o arquivo.
        using (var file = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(file.Length > 0);
        }

        Directory.Delete(folder, recursive: true);
    }
}
