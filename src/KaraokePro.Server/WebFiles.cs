using KaraokePro.Server.Security;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace KaraokePro.Server;

/// <summary>Entrega as três telas: controle (/), televisão (/tv) e painel do PC (/painel).</summary>
internal static class WebFiles
{
    private const string NotBuilt = """
        <!doctype html><html lang="pt-BR"><meta charset="utf-8"><title>Karaokê Pro</title>
        <body style="font:18px system-ui;background:#111;color:#eee;padding:3rem;max-width:40rem;margin:auto">
        <h1>Servidor no ar</h1><p>As telas ainda não foram compiladas. Rode <code>npm install</code> e
        <code>npm run build</code> em <code>src/web</code>.</p></body></html>
        """;

    public static void Use(WebApplication app, string webRoot)
    {
        app.MapFallback("/api/{**rest}", () => Api.ApiErrors.NotFound("Endereço inexistente na API.")).AllowUnpaired();
        if (!File.Exists(Path.Combine(webRoot, "index.html")))
        {
            app.MapFallback(() => Results.Content(NotBuilt, "text/html; charset=utf-8")).AllowUnpaired();
            return;
        }

        var files = new PhysicalFileProvider(webRoot);
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".webmanifest"] = "application/manifest+json";
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            ContentTypeProvider = types,
            OnPrepareResponse = context =>
            {
                // Os arquivos em /assets têm o hash do conteúdo no nome e nunca mudam.
                var isHashed = context.Context.Request.Path.StartsWithSegments("/assets");
                context.Context.Response.Headers.CacheControl = isHashed ? "public, max-age=31536000, immutable" : "no-cache";
            },
        });

        // Rotas internas das telas ("/fila", "/painel/audio") devolvem a página correspondente.
        // O "nonfile" deixa de fora o que tem extensão: esses são os arquivos entregues acima.
        app.MapFallback("/{**path:nonfile}", Page).AllowUnpaired();
        // Um gênero pode ter ponto no nome ("R.E.M.", "J.Pop") e mesmo assim é uma tela.
        app.MapFallback("/generos/{name}", Page).AllowUnpaired();

        IResult Page(HttpContext context)
        {
            var path = context.Request.Path;
            var page = path.StartsWithSegments("/tv") ? "tv.html" : path.StartsWithSegments("/painel") ? "painel.html" : "index.html";
            context.Response.Headers.CacheControl = "no-cache";
            return Results.File(Path.Combine(webRoot, page), "text/html; charset=utf-8");
        }
    }
}
