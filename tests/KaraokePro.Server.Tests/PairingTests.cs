using System.Net;
using System.Text.Json;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Tests;

public sealed class PairingTests
{
    [Fact]
    public async Task Pin_certo_pareia_e_o_aparelho_continua_pareado_depois_de_reiniciar()
    {
        var folder = Directory.CreateTempSubdirectory("karaokepro-pin-").FullName;
        TestClient tablet;
        await using (var server = await TestServer.StartAsync(folder))
        {
            tablet = server.Client();
            await tablet.SendAsync(HttpMethod.Get, "/api/pairing/inexistente", expect: HttpStatusCode.NotFound);
            var session = await tablet.PostAsync("/api/session", new { pin = server.Get<PairingService>().Pin, name = "Tablet da sala", kind = "tablet", platform = "Android" });

            Assert.True(session.GetProperty("paired").GetBoolean());
            Assert.Equal("operator", session.GetProperty("device").GetProperty("role").GetString());
        }

        await using (var restarted = await TestServer.StartAsync(folder))
        {
            var device = Assert.Single(restarted.Get<DeviceDirectory>().List());
            Assert.Equal("Tablet da sala", device.Name);

            // Mesmos cookies, servidor novo.
            var cookies = tablet.Http;
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(restarted.Url, "/api/session"));
            using var response = await cookies.SendAsync(request);
            Assert.Contains("\"paired\":true", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task Televisao_que_entra_pelo_pin_so_mostra()
    {
        await using var server = await TestServer.StartAsync();
        using var tv = server.Client();
        var session = await tv.PostAsync("/api/session?as=tv", new { pin = server.Get<PairingService>().Pin, name = "TV do quintal", kind = "computer" });
        Assert.Equal(("display", "tv"), (session.GetProperty("device").GetProperty("role").GetString(), session.GetProperty("device").GetProperty("kind").GetString()));

        await tv.SendAsync(HttpMethod.Get, "/api/stage/sheet?as=tv", expect: HttpStatusCode.NoContent);
        await tv.PostAsync("/api/stage/play?as=tv", expect: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Pin_errado_e_recusado_e_tentativas_demais_sao_bloqueadas()
    {
        await using var server = await TestServer.StartAsync();
        var pin = server.Get<PairingService>().Pin;
        var wrong = pin == "000000" ? "111111" : "000000";
        using var intruder = server.Client();

        for (var i = 0; i < PinThrottle.FreeAttempts - 1; i++)
        {
            await intruder.PostAsync("/api/session", new { pin = wrong }, HttpStatusCode.Forbidden);
        }

        var blocked = await intruder.PostAsync("/api/session", new { pin = wrong }, HttpStatusCode.TooManyRequests);
        Assert.InRange(blocked.GetProperty("retryAfterSeconds").GetDouble(), 1, 30);

        // Bloqueado, nem o PIN certo entra: senão bastaria tentar mais rápido.
        await intruder.PostAsync("/api/session", new { pin }, HttpStatusCode.TooManyRequests);

        // O QR Code continua valendo para quem está na sala.
        await intruder.PostAsync("/api/session", new { ticket = server.Get<PairingService>().CurrentQrTicket() });
    }

    [Fact]
    public void Espera_dobra_a_cada_erro_e_esquece_depois_de_uma_hora()
    {
        var time = new FakeTime();
        var throttle = new PinThrottle(time);
        var address = IPAddress.Parse("192.168.0.50");
        for (var i = 0; i < PinThrottle.FreeAttempts; i++)
        {
            throttle.RecordFailure(address);
        }

        Assert.Equal(30, throttle.BlockedFor(address)!.Value.TotalSeconds, 0.1);
        throttle.RecordFailure(address);
        Assert.Equal(60, throttle.BlockedFor(address)!.Value.TotalSeconds, 0.1);
        Assert.Null(throttle.BlockedFor(IPAddress.Parse("192.168.0.51")));

        time.Advance(TimeSpan.FromHours(2));
        throttle.RecordFailure(address);
        Assert.Null(throttle.BlockedFor(address));
    }

    [Fact]
    public void Trocar_de_endereco_nao_escapa_do_limite_geral()
    {
        var throttle = new PinThrottle(new FakeTime());
        for (var i = 0; i < PinThrottle.GlobalLimit; i++)
        {
            throttle.RecordFailure(new IPAddress([10, 0, (byte)(i / 200), (byte)(i % 200 + 1)]));
        }

        Assert.NotNull(throttle.BlockedFor(IPAddress.Parse("10.9.9.9")));
    }

    [Fact]
    public void Enderecos_ipv6_do_mesmo_aparelho_contam_como_um()
    {
        var throttle = new PinThrottle(new FakeTime());
        for (var i = 1; i <= PinThrottle.FreeAttempts; i++)
        {
            throttle.RecordFailure(IPAddress.Parse($"2001:db8:1:2::{i}"));
        }

        Assert.NotNull(throttle.BlockedFor(IPAddress.Parse("2001:db8:1:2::ffff")));
        Assert.Null(throttle.BlockedFor(IPAddress.Parse("2001:db8:1:3::1")));
    }

    [Fact]
    public async Task Qr_antigo_vale_ate_vencer_e_depois_e_recusado()
    {
        var time = new FakeTime();
        await using var server = await TestServer.StartAsync(configure: s => Replace(s, time));
        var pairing = server.Get<PairingService>();
        var first = pairing.CurrentQrTicket();

        time.Advance(PairingService.QrTicketLife / 2 + TimeSpan.FromSeconds(1));
        Assert.NotEqual(first, pairing.CurrentQrTicket());
        using var quick = server.Client();
        await quick.PostAsync("/api/session", new { ticket = first });

        time.Advance(PairingService.QrTicketLife);
        using var late = server.Client();
        var refused = await late.PostAsync("/api/session", new { ticket = first }, HttpStatusCode.Forbidden);
        Assert.Equal("qr_vencido", refused.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Bilhete_do_proprio_pc_vale_uma_vez_so()
    {
        await using var server = await TestServer.StartAsync();
        var ticket = server.Server.CreatePanelUrl().Split("?t=")[1];
        using var panel = server.Client();
        var session = await panel.PostAsync("/api/session", new { ticket });
        Assert.Equal("admin", session.GetProperty("device").GetProperty("role").GetString());

        using var copy = server.Client();
        await copy.PostAsync("/api/session", new { ticket }, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Passagem_para_o_nome_fixo_mantem_o_mesmo_aparelho()
    {
        await using var server = await TestServer.StartAsync();
        using var byIp = await server.PairAsync(DeviceRole.Guest, "Celular da Bia", DeviceKind.Phone);
        var handoff = await byIp.PostAsync("/api/session/handoff");
        var ticket = handoff.GetProperty("url").GetString()!.Split("?t=")[1];

        using var byName = server.Client();
        var session = await byName.PostAsync("/api/session", new { ticket });

        Assert.Equal("Celular da Bia", session.GetProperty("device").GetProperty("name").GetString());
        Assert.Equal("guest", session.GetProperty("device").GetProperty("role").GetString());
        Assert.Single(server.Get<DeviceDirectory>().List());
    }

    [Fact]
    public async Task Quem_so_acompanhou_foi_visto_ate_a_hora_em_que_saiu()
    {
        var time = new FakeTime();
        await using var server = await TestServer.StartAsync(configure: services => Replace(services, time));
        using var panel = await server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
        using var phone = await server.PairAsync(DeviceRole.Guest, "Celular da Bia", DeviceKind.Phone);
        await using var list = await panel.ConnectAsync("devices");
        await using (await phone.ConnectAsync("queue"))
        {
            await list.StateAsync("devices", s => Phone(s).GetProperty("online").GetBoolean());
            list.Forget();
            time.Advance(TimeSpan.FromHours(3));
        }

        var state = await list.StateAsync("devices", s => !Phone(s).GetProperty("online").GetBoolean());
        Assert.Equal(time.GetUtcNow(), Phone(state).GetProperty("lastSeenAt").GetDateTimeOffset(), TimeSpan.FromSeconds(1));
        Assert.Equal("127.0.0.1", Phone(state).GetProperty("address").GetString()!.Replace("::ffff:", "", StringComparison.Ordinal));

        static JsonElement Phone(JsonElement devices) => devices.EnumerateArray().Single(d => d.GetProperty("name").GetString() == "Celular da Bia");
    }

    [Fact]
    public async Task O_banco_nao_guarda_o_token_do_aparelho()
    {
        await using var server = await TestServer.StartAsync();
        var (_, token) = server.Get<DeviceDirectory>().Register(null, "Tablet", DeviceKind.Tablet, "Android", DeviceRole.Guest, "qr", null);

        foreach (var file in Directory.GetFiles(server.Folder, "karaokepro.db*"))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            Assert.DoesNotContain(token, await reader.ReadToEndAsync(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Quem_entra_pelo_qr_nunca_vira_administrador()
    {
        await using var server = await TestServer.StartAsync();
        server.Get<SettingsStore>().Update<ServerSettings>(s => s with { DefaultRole = DeviceRole.Admin });
        using var phone = server.Client();
        var session = await phone.PostAsync("/api/session", new { ticket = server.Get<PairingService>().CurrentQrTicket() });
        Assert.Equal("operator", session.GetProperty("device").GetProperty("role").GetString());
    }

    private static void Replace(Microsoft.Extensions.DependencyInjection.IServiceCollection services, TimeProvider time)
        => Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, time);
}

public sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 10, 20, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
