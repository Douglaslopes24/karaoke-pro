using System.Net;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;

namespace KaraokePro.Server.Tests;

public sealed class SettingsApiTests : IAsyncLifetime
{
    private TestServer _server = null!;
    private TestClient _panel = null!;

    public async Task InitializeAsync()
    {
        _server = await TestServer.StartAsync();
        _panel = await _server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
    }

    public async Task DisposeAsync()
    {
        _panel.Dispose();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Dois_ajustes_ao_mesmo_tempo_nao_desfazem_um_ao_outro()
    {
        using var other = await _server.PairAsync(DeviceRole.Admin, "Outro painel", DeviceKind.Tablet);
        await Task.WhenAll(
            _panel.PatchAsync("/api/settings/screen", new { lyricsSize = 120 }),
            other.PatchAsync("/api/settings/screen", new { margin = 4 }),
            _panel.PatchAsync("/api/settings/screen", new { pictureLagMs = 60 }));

        Assert.Equal(new ScreenSettings { LyricsSize = 120, Margin = 4, PictureLagMs = 60 }, _server.Get<SettingsStore>().Get<ScreenSettings>());
        var stage = await _panel.PatchAsync("/api/settings/stage", new { announceSeconds = 20, naoExiste = true });
        Assert.Equal((20, true), (stage.GetProperty("announceSeconds").GetInt32(), stage.GetProperty("autoPlay").GetBoolean()));
        Assert.False(stage.TryGetProperty("naoExiste", out _));
    }

    [Fact]
    public async Task Valor_de_outro_tipo_e_recusado_e_nada_muda()
    {
        await _panel.PatchAsync("/api/settings/screen", new { margin = 5, lyricsSize = "grande" }, HttpStatusCode.BadRequest);
        Assert.Equal(new ScreenSettings(), _server.Get<SettingsStore>().Get<ScreenSettings>());
    }

    [Fact]
    public async Task O_pin_nao_sai_nem_entra_pelos_ajustes()
    {
        var pin = _server.Get<SettingsStore>().Get<ServerSettings>().Pin;
        var server = await _panel.PatchAsync("/api/settings/server", new { name = "Sala", pin = "000000" });
        Assert.Equal("Sala", server.GetProperty("name").GetString());
        Assert.False(server.TryGetProperty("pin", out _));
        Assert.Equal(pin, _server.Get<SettingsStore>().Get<ServerSettings>().Pin);
    }
}
