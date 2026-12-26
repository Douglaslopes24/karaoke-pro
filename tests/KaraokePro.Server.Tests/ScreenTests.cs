using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using KaraokePro.Audio.Devices;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Time;
using KaraokePro.Server.Library;
using KaraokePro.Server.Stage;
using KaraokePro.Tests;
using Microsoft.Extensions.DependencyInjection;

namespace KaraokePro.Server.Tests;

/// <summary>Dois vídeos feitos uma vez só para todos os testes: um que a tela conhece e um antigo.</summary>
public sealed class SampleVideos : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("karaokepro-videos-").FullName;

    public SampleVideos()
    {
        Make("Ana - Pronto.webm", "libvpx", "libopus");
        Make("Bia - Antigo.avi", "mpeg4", "libmp3lame");
    }

    public void CopyTo(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(_folder))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Make(string name, string video, string audio) => SampleFiles.Ffmpeg(
        "-f", "lavfi", "-i", "testsrc2=s=160x120:r=25:d=4", "-f", "lavfi", "-i", "sine=f=400:d=4",
        "-c:v", video, "-b:v", "300k", "-c:a", audio, Path.Combine(_folder, name));
}

/// <summary>O que a televisão recebe: letra, vídeo no formato dela e ajustes da tela.</summary>
public sealed class ScreenTests(SampleVideos videos) : IClassFixture<SampleVideos>, IAsyncLifetime
{
    // O VP8 é o único formato que o FFmpeg de qualquer computador de teste sabe gravar.
    private static readonly string[] Plays = ["vp8", "vp9", "formato-do-futuro"];

    private readonly ManualClock _clock = new(50_000);
    private readonly string _folder = Directory.CreateTempSubdirectory("karaokepro-tela-").FullName;
    private VirtualBackend _sound = null!;
    private TestServer _server = null!;
    private TestClient _tablet = null!;
    private TestClient _tv = null!;

    public async Task InitializeAsync()
    {
        var music = Directory.CreateDirectory(Path.Combine(_folder, "musicas")).FullName;
        videos.CopyTo(music);
        SampleFiles.Wav(Path.Combine(music, "Caio - Letra.wav"), 20);
        await File.WriteAllTextAsync(Path.Combine(music, "Caio - Letra.lrc"), SampleFiles.Lrc(6));
        SampleFiles.Wav(Path.Combine(music, "Duda - Imagens.wav"), 20);
        await File.WriteAllBytesAsync(Path.Combine(music, "Duda - Imagens.cdg"), new byte[24 * 300]);

        _sound = new VirtualBackend(_clock) { Record = true };
        _sound.Add("caixa", isDefault: true);
        _server = await TestServer.StartAsync(_folder, configure: services =>
        {
            services.AddSingleton<IMonotonicClock>(_clock);
            services.AddSingleton<IAudioBackend>(_sound);
        });
        _tablet = await _server.PairAsync();
        _tv = await _server.PairAsync(DeviceRole.Display, "TV", DeviceKind.Tv);
        Assert.Equal(4, _server.Get<SongRepository>().Search(new SongQuery()).Items.Count);
    }

    public async Task DisposeAsync()
    {
        _tv.Dispose();
        _tablet.Dispose();
        await _server.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Video_que_a_tv_conhece_vai_direto_e_em_pedacos()
    {
        await using var socket = await TurnOnAsync(Plays);
        await PlayAsync("Pronto");
        var video = (await SheetAsync(s => s.GetProperty("video").ValueKind == JsonValueKind.Object)).GetProperty("video");
        Assert.Equal(0, _server.Get<VideoStore>().Usage().Files);

        using var request = new HttpRequestMessage(HttpMethod.Get, video.GetProperty("url").GetString()) { Headers = { Range = new RangeHeaderValue(100, 199) } };
        using var response = await _tv.Http.SendAsync(request);
        Assert.Equal((HttpStatusCode.PartialContent, "video/webm", 100L), (response.StatusCode, response.Content.Headers.ContentType!.MediaType, response.Content.Headers.ContentLength));

        // O arquivo da música é só para quem conduz a festa e para a tela.
        using var guest = await _server.PairAsync(DeviceRole.Guest, "Convidado", DeviceKind.Phone);
        await guest.SendAsync(HttpMethod.Get, video.GetProperty("url").GetString()!, expect: HttpStatusCode.Forbidden);
        await guest.SendAsync(HttpMethod.Get, "/api/stage/sheet", expect: HttpStatusCode.Forbidden);
        await _tablet.PostAsync("/api/screen", new { plays = Plays }, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Video_antigo_e_convertido_na_fila_e_a_musica_espera_por_ele()
    {
        await using var socket = await TurnOnAsync(Plays);
        await AddAsync("Antigo");
        await _tablet.PostAsync("/api/stage/play");
        await UntilStageAsync(s => s is { Phase: StagePhase.Playing, Position.Moving: true });

        // A música só começou depois que o vídeo estava pronto.
        Assert.Equal(1, _server.Get<VideoStore>().Usage().Files);
        var url = (await SheetAsync()).GetProperty("video").GetProperty("url").GetString()!;
        using var response = await _tv.Http.GetAsync(url);
        Assert.Equal("video/webm", response.Content.Headers.ContentType!.MediaType);
        Assert.True((await response.Content.ReadAsByteArrayAsync()).Length > 1000);

        // O que está no palco não é apagado; depois que sai, pode ser.
        using var panel = await _server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
        Assert.Equal(1, (await panel.DeleteAsync("/api/library/prepared")).GetProperty("files").GetInt32());
        await _tablet.PostAsync("/api/stage/skip");
        Assert.Equal(0, (await panel.DeleteAsync("/api/library/prepared")).GetProperty("files").GetInt32());
    }

    [Fact]
    public async Task Sem_televisao_ligada_a_musica_nao_espera_o_video()
    {
        _server.Get<SongRepository>().SetMeasured(Song("Antigo").Id, 4000, 0);
        await PlayAsync("Antigo");

        // A televisão ligada no meio da música recebe o vídeo assim que ele fica pronto.
        await using var socket = await TurnOnAsync(["vp8"]);
        await SheetAsync(s => s.GetProperty("video").ValueKind == JsonValueKind.Object);
    }

    [Fact]
    public async Task Video_recusado_pela_tv_e_refeito_e_depois_desiste_com_motivo()
    {
        await using var socket = await TurnOnAsync(Plays);
        await PlayAsync("Pronto");
        var first = (await SheetAsync(s => s.GetProperty("video").ValueKind == JsonValueKind.Object)).GetProperty("video").GetProperty("url").GetString();
        var take = _server.Get<StageService>().State.Take;

        socket.Forget();
        await _tv.PostAsync("/api/stage/video-problem", new { take = take - 1, message = "de outra música" });
        await _tv.PostAsync("/api/stage/video-problem", new { take, message = "MEDIA_ERR_DECODE" });
        await socket.EventAsync("sheet-changed");
        var second = (await SheetAsync()).GetProperty("video").GetProperty("url").GetString();
        Assert.NotEqual(first, second);
        Assert.Equal(1, _server.Get<VideoStore>().Usage().Files);

        await _tv.PostAsync("/api/stage/video-problem", new { take, message = "MEDIA_ERR_DECODE" });
        var sheet = await SheetAsync(s => s.GetProperty("videoProblem").ValueKind == JsonValueKind.String);
        Assert.Equal(JsonValueKind.Null, sheet.GetProperty("video").ValueKind);
    }

    [Fact]
    public async Task Letra_chega_corrigida_e_com_a_vez_de_cada_um()
    {
        var song = Song("Letra");
        _server.Get<SongRepository>().Edit(song.Id, new SongEdit(song.Title, song.Artist, null, null, null, 250));
        var singers = new List<object>();
        foreach (var name in new[] { "Lia", "Rui" })
        {
            singers.Add(new { participantId = (await _tablet.PostAsync("/api/participants", new { name })).GetProperty("id").GetInt64() });
        }

        await _tablet.PostAsync("/api/queue", new { songId = song.Id, mode = "duet", duet = "alternating", singers });
        await _tablet.PostAsync("/api/stage/play");
        var sheet = await SheetAsync(s => s.ValueKind == JsonValueKind.Object);
        var lines = sheet.GetProperty("lyrics").GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(["first", "first", "second", "second", "first", "first"], lines.Select(l => l.GetProperty("voice").GetString()));
        Assert.Equal(2250, lines[0].GetProperty("start").GetDouble());
        Assert.Equal((false, JsonValueKind.Null, JsonValueKind.Null), (sheet.GetProperty("split").GetBoolean(), sheet.GetProperty("video").ValueKind, sheet.GetProperty("cdg").ValueKind));
    }

    [Fact]
    public async Task Arquivo_cujo_tempo_nao_comeca_em_zero_leva_a_diferenca()
    {
        var path = Path.Combine(_server.Music, "Eva - Recorte.webm");
        SampleFiles.Ffmpeg("-itsoffset", "0.5", "-i", Path.Combine(_server.Music, "Ana - Pronto.webm"), "-map", "0", "-c", "copy", path);
        _server.Get<LibraryService>().RequestScan();
        await _server.UntilAsync(() => _server.Get<SongRepository>().Count() == 5, "a música nova");
        await using var socket = await TurnOnAsync(Plays);
        await PlayAsync("Recorte");
        var video = (await SheetAsync(s => s.GetProperty("video").ValueKind == JsonValueKind.Object)).GetProperty("video");
        Assert.InRange(video.GetProperty("gapMs").GetInt32(), 480, 510);
    }

    [Fact]
    public async Task Imagens_cdg_chegam_inteiras()
    {
        await PlayAsync("Imagens");
        var url = (await SheetAsync()).GetProperty("cdg").GetString()!;
        Assert.Equal(24 * 300, (await _tv.Http.GetByteArrayAsync(url)).Length);
        using var guest = await _server.PairAsync(DeviceRole.Guest, "Convidado", DeviceKind.Phone);
        await guest.SendAsync(HttpMethod.Get, url, expect: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Ajuste_da_tela_chega_na_hora_e_fica_nos_limites()
    {
        await using var socket = await _tv.ConnectAsync("screen");
        await socket.StateAsync("screen", s => s.GetProperty("lyricsSize").GetInt32() == 100);
        await _tablet.PatchAsync("/api/settings/screen", new { lyricsSize = 120 }, HttpStatusCode.Forbidden);
        using var panel = await _server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
        await panel.PatchAsync("/api/settings/screen", new { lyricsSize = 500, margin = 3, pictureLagMs = 80 });
        var screen = await socket.StateAsync("screen", s => s.GetProperty("margin").GetInt32() == 3);
        Assert.Equal((130, 80), (screen.GetProperty("lyricsSize").GetInt32(), screen.GetProperty("pictureLagMs").GetInt32()));
    }

    [Fact]
    public async Task Teste_de_imagem_e_som_pisca_e_estala_e_para_quando_alguem_vai_cantar()
    {
        await using var socket = await _tv.ConnectAsync("screen");
        Assert.False((await socket.StateAsync("screen")).GetProperty("syncTest").GetBoolean());
        await _tablet.PutAsync("/api/screen/sync-test", new { enabled = true }, HttpStatusCode.Forbidden);
        using var panel = await _server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
        await panel.PutAsync("/api/screen/sync-test", new { enabled = true });
        await socket.StateAsync("screen", s => s.GetProperty("syncTest").GetBoolean());
        _sound.Advance(2500);
        Assert.InRange(_sound.Outputs[0].Recording[^200_000..].Max(), 0.05, 1);

        await PlayAsync("Letra");
        await socket.StateAsync("screen", s => !s.GetProperty("syncTest").GetBoolean());
        await panel.PutAsync("/api/screen/sync-test", new { enabled = true }, HttpStatusCode.Conflict);
        await _tablet.PostAsync("/api/stage/stop");
        await UntilStageAsync(s => s.Phase == StagePhase.Idle);
        await panel.PutAsync("/api/screen/sync-test", new { enabled = true });
        await panel.PutAsync("/api/screen/sync-test", new { enabled = false });
        await socket.StateAsync("screen", s => !s.GetProperty("syncTest").GetBoolean());
    }

    private SongSummary Song(string title) => _server.Get<SongRepository>().Search(new SongQuery()).Items.Single(s => s.Title == title);

    private async Task<TestSocket> TurnOnAsync(string[] plays)
    {
        var socket = await _tv.ConnectAsync("stage");
        await socket.StateAsync("stage");
        await _tv.PostAsync("/api/screen", new { plays });
        return socket;
    }

    private async Task AddAsync(string title) => await _tablet.PostAsync("/api/queue", new { songId = Song(title).Id });

    private async Task PlayAsync(string title)
    {
        await AddAsync(title);
        await _tablet.PostAsync("/api/stage/play");
        await UntilStageAsync(s => s is { Phase: StagePhase.Playing, Position.Moving: true });
    }

    private async Task<JsonElement> SheetAsync(Func<JsonElement, bool>? condition = null)
    {
        for (var i = 0; i < 400; i++)
        {
            var sheet = await _tv.GetJsonAsync("/api/stage/sheet");
            if (condition?.Invoke(sheet) ?? true)
            {
                return sheet;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("A folha não chegou ao estado esperado.");
    }

    private async Task UntilStageAsync(Func<StageState, bool> condition)
    {
        var stage = _server.Get<StageService>();
        for (var i = 0; i < 2000; i++)
        {
            if (condition(stage.State))
            {
                return;
            }

            // Com a música andando devagar, sobra tempo para a conversão, que não segue o relógio de mentira.
            _sound.Advance(stage.State.Phase == StagePhase.Announcing ? 100 : 10);
            await Task.Delay(5);
        }

        Assert.Fail($"O palco não chegou lá: {JsonSerializer.Serialize(stage.State)}");
    }
}
