using System.Net;
using System.Text.RegularExpressions;
using KaraokePro.Core.Devices;
using KaraokePro.Server.Security;
using Microsoft.AspNetCore.Routing;

namespace KaraokePro.Server.Tests;

public sealed class AccessTests
{
    [Fact]
    public async Task Todo_endpoint_declara_uma_regra_de_acesso()
    {
        await using var server = await TestServer.StartAsync();
        var endpoints = server.Get<EndpointDataSource>().Endpoints;

        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, e => Assert.True(e.Metadata.GetMetadata<AccessRule>() is not null, $"Sem regra: {e.DisplayName}"));
    }

    [Fact]
    public async Task Sem_parear_so_o_publico_responde()
    {
        await using var server = await TestServer.StartAsync();
        string[] open = ["/api/info", "/api/session", "/api/session/handoff", "/api/certificate", "/healthz", "/ws", "/api/{**rest}", "/{**path:nonfile}"];
        var protectedGets = server.Get<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => !open.Contains("/" + e.RoutePattern.RawText!.TrimStart('/')))
            .Where(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Select(e => "/" + Regex.Replace(e.RoutePattern.RawText!.TrimStart('/'), @"\{[^}]+\}", "1"))
            .ToList();

        using var stranger = server.Client();
        Assert.NotEmpty(protectedGets);
        foreach (var path in protectedGets)
        {
            await stranger.SendAsync(HttpMethod.Get, path, expect: HttpStatusCode.Unauthorized);
        }

        await stranger.PostAsync("/api/session/handoff", expect: HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Toda_rota_esta_na_documentacao_com_o_papel_certo()
    {
        await using var server = await TestServer.StartAsync();
        var actual = server.Get<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => (Path: "/" + Regex.Replace(e.RoutePattern.RawText!.TrimStart('/'), @":\w+\}", "}"), Methods: e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods, Rule: e.Metadata.GetMetadata<AccessRule>()!))
            .Where(e => e.Methods is not null && Regex.IsMatch(e.Path, "^/(api|media|healthz)") && !e.Path.Contains('*'))
            .SelectMany(e => e.Methods!.Select(method => $"{method} {e.Path}: {Role(e.Rule)}"));

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "KaraokePro.slnx")))
        {
            root = root.Parent!;
        }

        var documented = Regex.Matches(await File.ReadAllTextAsync(Path.Combine(root.FullName, "docs", "api.md")), @"^\| `([A-Z]+ [^`]+)` \| ([^|]+) \|", RegexOptions.Multiline)
            .Select(row => $"{row.Groups[1].Value}: {row.Groups[2].Value}");
        Assert.Equal(actual.Order(StringComparer.Ordinal), documented.Order(StringComparer.Ordinal));

        static string Role(AccessRule rule) => rule.Minimum switch
        {
            null => "qualquer um",
            DeviceRole.Guest => "convidado",
            DeviceRole.Operator => "operador",
            _ => "administrador",
        } + (rule is { Minimum: not null, AllowDisplay: true } ? ", TV" : "");
    }

    [Theory]
    [InlineData(DeviceRole.Guest)]
    [InlineData(DeviceRole.Operator)]
    [InlineData(DeviceRole.Display)]
    public async Task So_administrador_ve_e_altera_aparelhos(DeviceRole role)
    {
        await using var server = await TestServer.StartAsync();
        using var client = await server.PairAsync(role);

        await client.SendAsync(HttpMethod.Get, "/api/devices", expect: HttpStatusCode.Forbidden);
        await client.SendAsync(HttpMethod.Get, "/api/settings/server", expect: HttpStatusCode.Forbidden);
        await client.PostAsync("/api/pairing/pin", expect: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Nome_de_outro_site_apontado_para_o_pc_e_recusado()
    {
        await using var server = await TestServer.StartAsync();
        using var client = await server.PairAsync(DeviceRole.Admin);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/devices");
        request.Headers.Host = "ataque.exemplo.com";
        using var response = await client.Http.SendAsync(request);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("http://ataque.exemplo.com", HttpStatusCode.Forbidden)]
    [InlineData("null", HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.OK)]
    public async Task Alteracao_vinda_de_outro_site_e_recusada_mesmo_com_o_cookie(string? origin, HttpStatusCode expected)
    {
        await using var server = await TestServer.StartAsync();
        using var client = await server.PairAsync(DeviceRole.Admin);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/pairing/pin");
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        using var response = await client.Http.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Origem_do_proprio_servidor_e_aceita()
    {
        await using var server = await TestServer.StartAsync();
        using var client = await server.PairAsync(DeviceRole.Admin);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/pairing/pin");
        request.Headers.Add("Origin", server.Server.LocalUrl);
        using var response = await client.Http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Pedido_malformado_devolve_mensagem_e_nao_erro_interno()
    {
        await using var server = await TestServer.StartAsync();
        using var client = server.Client();
        using var content = new StringContent("{quebrado", System.Text.Encoding.UTF8, "application/json");
        using var response = await client.Http.PostAsync("/api/session", content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Aparelho_interno_do_pc_nao_pode_ser_removido()
    {
        await using var server = await TestServer.StartAsync();
        using var panel = server.Client();
        await panel.PostAsync("/api/session", new { ticket = server.Server.CreatePanelUrl().Split("?t=")[1] });
        await panel.DeleteAsync("/api/devices/pc-painel", HttpStatusCode.Conflict);
    }
}
