using System.Net;

namespace KaraokePro.Server.Tests;

public sealed class WebFilesTests
{
    [Fact]
    public async Task Entrega_as_telas_as_rotas_internas_e_os_arquivos()
    {
        var web = Directory.CreateTempSubdirectory("karaokepro-web-");
        try
        {
            Directory.CreateDirectory(Path.Combine(web.FullName, "assets"));
            File.WriteAllText(Path.Combine(web.FullName, "index.html"), "controle");
            File.WriteAllText(Path.Combine(web.FullName, "tv.html"), "televisao");
            File.WriteAllText(Path.Combine(web.FullName, "painel.html"), "painel");
            File.WriteAllText(Path.Combine(web.FullName, "assets", "app-abc123.js"), "codigo");
            File.WriteAllText(Path.Combine(web.FullName, "app.webmanifest"), "{}");

            await using var server = await TestServer.StartAsync(options: o => o with { WebRoot = web.FullName });
            using var client = server.Client();

            Assert.Equal("controle", await client.Http.GetStringAsync("/"));
            Assert.Equal("controle", await client.Http.GetStringAsync("/artistas/12"));
            Assert.Equal("televisao", await client.Http.GetStringAsync("/tv"));
            Assert.Equal("painel", await client.Http.GetStringAsync("/painel/aparelhos"));

            using var asset = await client.Http.GetAsync("/assets/app-abc123.js");
            Assert.Equal("codigo", await asset.Content.ReadAsStringAsync());
            Assert.Equal("text/javascript", asset.Content.Headers.ContentType?.MediaType);
            Assert.Contains("immutable", asset.Headers.CacheControl!.ToString());

            using var manifest = await client.Http.GetAsync("/app.webmanifest");
            Assert.Equal("application/manifest+json", manifest.Content.Headers.ContentType?.MediaType);

            using var missing = await client.Http.GetAsync("/assets/nao-existe.js");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

            using var outside = await client.Http.GetAsync("/assets/..%2f..%2fetc%2fpasswd");
            Assert.NotEqual(HttpStatusCode.OK, outside.StatusCode);
        }
        finally
        {
            web.Delete(recursive: true);
        }
    }
}
