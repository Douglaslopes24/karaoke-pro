using System.Net;
using System.Text.RegularExpressions;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Microphones;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Security;
using KaraokePro.Tests;
using Microsoft.AspNetCore.Http.Metadata;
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

    /// <summary>Percorre a API inteira com campos faltando, nulos, vazios e fora de qualquer limite.</summary>
    [Fact]
    public async Task Nenhum_pedido_estranho_vira_erro_interno()
    {
        await using var server = await TestServer.StartAsync();
        var songs = Samples.Fill(server.Get<SongRepository>());
        using var admin = await server.PairAsync(DeviceRole.Admin);
        var people = new List<long>();
        foreach (var name in new[] { "Ana", "Bia", "Rui" })
        {
            people.Add((await admin.PostAsync("/api/participants", new { name })).GetProperty("id").GetInt64());
        }

        // Os números da rota viram 1: existe um de cada.
        server.Get<PerformanceRepository>().Add(Samples.Sung(songs[0], (people[0], 90)));
        await admin.PostAsync("/api/competitions", new { name = "Copa", kind = "league", participants = people });
        await admin.PostAsync("/api/playlists", new { name = "Festa", songIds = songs });
        await admin.PostAsync("/api/queue", new { songId = songs[0] });
        server.Get<SettingsStore>().Update<MicrophoneSettings>(_ => new() { Microphones = [new() { Id = "1", Name = "Um", DeviceId = "usb", DeviceName = "USB" }] });

        var failures = new List<string>();
        var bodies = 0;
        var routes = server.Get<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(method => (
                Method: method,
                Path: "/" + Regex.Replace(e.RoutePattern.RawText!.TrimStart('/'), @"\{[^}]+\}", "1"),
                Body: e.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType)))
            .Where(r => r.Path.StartsWith("/api/", StringComparison.Ordinal) && r is not { Method: "DELETE", Path: "/api/session" })
            .OrderBy(r => r.Method == "DELETE");
        foreach (var (method, path, declared) in routes)
        {
            // Nestas, o corpo é livre: vale o que cada seção guarda.
            var body = declared != typeof(System.Text.Json.Nodes.JsonObject) ? declared
                : path.StartsWith("/api/microphones/", StringComparison.Ordinal) ? typeof(MicrophoneProfile)
                : Sections.Single(s => path == $"/api/settings/{s.GetProperty("SectionName")!.GetValue(null)}");
            foreach (var text in body is null ? [null] : Strange(body))
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = text is null ? null : new StringContent(text, System.Text.Encoding.UTF8, "application/json") };
                using var response = await admin.Http.SendAsync(request);
                bodies += text is null ? 0 : 1;
                if ((int)response.StatusCode >= 500)
                {
                    failures.Add($"{method} {path} {text}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures.Select(f => f[..Math.Min(f.Length, 200)])));
        Assert.InRange(bodies, 150, 1000);
    }

    private static IEnumerable<Type> Sections => new[] { typeof(StageSettings), typeof(Scoring.ScoringSettings) }.SelectMany(t => t.Assembly.GetTypes())
        .Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISettingsSection<>)));

    private static IEnumerable<string?> Strange(Type body)
    {
        yield return "null";
        yield return "[]";
        yield return "{}";
        var fields = body.GetProperties().Select(p => (Name: System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(p.Name), p.PropertyType)).ToList();
        for (var variant = 0; variant < 4; variant++)
        {
            yield return "{" + string.Join(',', fields.Select(f => $"\"{f.Name}\":{Value(f.PropertyType, variant)}")) + "}";
        }

        static string Value(Type type, int variant) => (Nullable.GetUnderlyingType(type) ?? type) switch
        {
            _ when variant == 0 => "null",
            var t when t == typeof(string) => variant switch { 1 => "\"\"", 2 => "\"  \\u0000\\n \"", _ => $"\"{new string('ã', 5000)}\"" },
            var t when t == typeof(bool) => variant == 1 ? "false" : "true",
            var t when t == typeof(double) => variant switch { 1 => "-1", 2 => "1e308", _ => "0.5" },
            { IsPrimitive: true } => variant switch { 1 => "0", 2 => "-1", _ => "2147483647" },
            { IsEnum: true } => variant.ToString(System.Globalization.CultureInfo.InvariantCulture),
            { IsGenericType: true } t when t.GetInterfaces().Contains(typeof(System.Collections.IEnumerable)) => variant switch { 1 => "[]", 2 => "[null]", _ => $"[{Value(t.GetGenericArguments()[0], 3)}]" },
            var t => "{" + string.Join(',', t.GetProperties().Where(p => p.CanWrite).Select(p => $"\"{System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(p.Name)}\":{Value(p.PropertyType, variant)}")) + "}",
        };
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
