using System.Net;
using System.Text.Json;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Queue;
using KaraokePro.Tests;

namespace KaraokePro.Server.Tests;

public sealed class ImportApiTests : IAsyncLifetime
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
    public async Task Musica_copiada_para_a_pasta_aparece_sozinha_nos_aparelhos()
    {
        using var tablet = await _server.PairAsync();
        await using var socket = await tablet.ConnectAsync("library");
        await socket.StateAsync("library", l => l.GetProperty("songs").GetInt32() == 0);
        SampleFiles.Wav(Path.Combine(_server.Music, "Novos", "Cartola - Alvorada.wav"), 3);

        await socket.StateAsync("library", l => l.GetProperty("songs").GetInt32() == 1);
        var song = (await tablet.GetJsonAsync("/api/songs")).GetProperty("items")[0];
        Assert.Equal(("Alvorada", "Cartola"), (song.GetProperty("title").GetString(), song.GetProperty("artist").GetString()));
        // Sem melodia de referência ela toca, mas não recebe nota.
        Assert.Equal(0, song.GetProperty("parts").GetInt32());
    }

    [Fact]
    public async Task Pastas_problemas_e_correcao_pelo_painel()
    {
        var other = Directory.CreateDirectory(Path.Combine(_server.Folder, "outras")).FullName;
        SampleFiles.Wav(Path.Combine(other, "Garota de Ipanema - Tom Jobim.wav"), 2);
        File.WriteAllBytes(Path.Combine(other, "Estragada.mp3"), new byte[4000]);
        await using var socket = await _panel.ConnectAsync("import");
        await _panel.PutAsync("/api/library/folders", new { folders = new[] { new { path = Path.Combine(_server.Folder, "não existe"), order = "auto" } } }, HttpStatusCode.BadRequest);
        await _panel.PutAsync("/api/library/folders", new { folders = new object[] { new { path = _server.Music, order = "auto" }, new { path = other, order = "titleFirst" } } });
        var state = await socket.StateAsync("import", s => s.GetProperty("scan").GetProperty("last") is { ValueKind: JsonValueKind.Object } last && last.GetProperty("songs").GetInt32() == 1);
        Assert.Equal(2, state.GetProperty("folders").GetArrayLength());

        var problem = Assert.Single((await _panel.GetJsonAsync("/api/library/problems")).EnumerateArray());
        Assert.EndsWith("Estragada.mp3", problem.GetProperty("path").GetString(), StringComparison.Ordinal);

        var song = (await _panel.GetJsonAsync("/api/songs")).GetProperty("items")[0];
        Assert.Equal("Tom Jobim", song.GetProperty("artist").GetString());
        var id = song.GetProperty("id").GetInt64();
        await _panel.PutAsync($"/api/songs/{id}", new { title = "", artist = "x", lyricsOffsetMs = 0 }, HttpStatusCode.BadRequest);
        await _panel.PutAsync($"/api/songs/{id}", new { title = "Garota de Ipanema (ao vivo)", artist = "Tom Jobim", genre = "Bossa Nova", year = 1962, lyricsOffsetMs = -150 });
        Assert.Equal(-150, _server.Get<SongRepository>().Media(id)!.LyricsOffsetMs);

        // A correção vale mais que o nome do arquivo, mesmo relendo tudo.
        socket.Forget();
        await _panel.PostAsync("/api/library/scan", new { rereadAll = true });
        await socket.StateAsync("import", s => !s.GetProperty("scan").GetProperty("running").GetBoolean() && s.GetProperty("scan").GetProperty("progress").ValueKind == JsonValueKind.Null);
        Assert.Equal("Garota de Ipanema (ao vivo)", _server.Get<SongRepository>().Find(id)!.Title);
    }

    [Fact]
    public async Task Navegar_pelas_pastas_do_computador()
    {
        Directory.CreateDirectory(Path.Combine(_server.Folder, "Festa", "Sertanejo"));
        SampleFiles.Wav(Path.Combine(_server.Folder, "Festa", "a.wav"), 1);
        var roots = await _panel.GetJsonAsync("/api/library/browse");
        Assert.True(roots.GetProperty("folders").GetArrayLength() > 0);
        var party = await _panel.GetJsonAsync("/api/library/browse?path=" + Uri.EscapeDataString(Path.Combine(_server.Folder, "Festa")));
        Assert.Equal(("Sertanejo", 1), (party.GetProperty("folders")[0].GetProperty("name").GetString(), party.GetProperty("files").GetInt32()));
        Assert.Equal(_server.Folder, party.GetProperty("parent").GetString());
        await _panel.SendAsync(HttpMethod.Get, "/api/library/browse?path=relativa", null, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task So_o_painel_mexe_nas_pastas()
    {
        using var tablet = await _server.PairAsync();
        await tablet.PutAsync("/api/library/folders", new { folders = Array.Empty<object>() }, HttpStatusCode.Forbidden);
        await tablet.PostAsync("/api/library/scan", new { }, HttpStatusCode.Forbidden);
        await tablet.SendAsync(HttpMethod.Get, "/api/library/browse", null, HttpStatusCode.Forbidden);
        await tablet.SendAsync(HttpMethod.Get, "/api/library/problems", null, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Musica_na_fila_tem_volume_e_duracao_medidos()
    {
        SampleFiles.Wav(Path.Combine(_server.Music, "Cartola - Alvorada.wav"), 3);
        var songs = _server.Get<SongRepository>();
        await _server.UntilAsync(() => songs.Count() == 1, "a música nova");
        var id = songs.Search(new SongQuery()).Items[0].Id;
        Assert.False(songs.Media(id)!.Measured);
        _server.Get<QueueRepository>().Add(new QueueRequest(id, SingingMode.Solo, null, []), "a", "Teste", next: false);
        await _server.UntilAsync(() => songs.Media(id)!.Measured, "a medição");
        Assert.Equal(3000, songs.Media(id)!.DurationMs, 30.0);
        Assert.NotNull(songs.Media(id)!.GainDb);
    }
}
