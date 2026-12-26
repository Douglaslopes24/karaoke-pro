using System.Net;
using System.Text.Json;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Queue;
using KaraokePro.Core.Time;
using KaraokePro.Server.Library;
using KaraokePro.Server.Stage;
using KaraokePro.Tests;
using Microsoft.Extensions.DependencyInjection;

namespace KaraokePro.Server.Tests;

/// <summary>A festa inteira, com músicas de verdade e o tempo empurrado à mão.</summary>
public sealed class StageTests : IAsyncLifetime
{
    private readonly ManualClock _clock = new(50_000);
    private readonly string _folder = Directory.CreateTempSubdirectory("karaokepro-palco-").FullName;
    private VirtualBackend _sound = null!;
    private TestServer _server = null!;
    private TestClient _tablet = null!;

    public async Task InitializeAsync()
    {
        var music = Directory.CreateDirectory(Path.Combine(_folder, "musicas")).FullName;
        SampleFiles.Wav(Path.Combine(music, "Ana - Primeira.wav"), 20, hertz: 300);
        SampleFiles.Wav(Path.Combine(music, "Bia - Segunda.wav"), 20, hertz: 500);
        SampleFiles.Wav(Path.Combine(music, "Caio - Terceira.wav"), 20, hertz: 700);
        await StartAsync();
    }

    public async Task DisposeAsync()
    {
        await StopAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task A_fila_toca_inteira_e_a_musica_pedida_no_fim_entra_sozinha()
    {
        await _server.UntilAsync(() => Songs().All(s => _server.Get<SongRepository>().Media(s.Id)!.DurationMs == 20_000), "as durações");
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        Assert.Equal(StagePhase.Idle, Stage.Phase);

        await _tablet.PostAsync("/api/stage/play");
        Assert.Equal((StagePhase.Announcing, "Primeira"), (Stage.Phase, Stage.Item!.Song.Title));
        await PlayingAsync("Primeira");
        await AdvanceAsync(19_000);
        Assert.Equal(StagePhase.Playing, Stage.Phase);

        // Acabou: a próxima é chamada e começa depois da contagem.
        await UntilStageAsync(s => s is { Phase: StagePhase.Announcing, Item.Song.Title: "Segunda" });
        await PlayingAsync("Segunda");
        Assert.Equal(1, Songs().Single(s => s.Title == "Primeira").PlayCount);
        await UntilStageAsync(s => s.Phase == StagePhase.Idle, step: 500);
        Assert.Empty(_server.Get<QueueRepository>().Waiting());

        // A festa está em andamento: quem pede agora não precisa apertar nada.
        await AddAsync("Terceira");
        await UntilStageAsync(s => s is { Phase: StagePhase.Announcing, Item.Song.Title: "Terceira" });
    }

    [Fact]
    public async Task A_festa_continua_mesmo_que_a_avaliacao_ou_quem_a_acompanha_falhe()
    {
        var stage = _server.Get<StageService>();
        stage.Judge = new BrokenJudge();
        stage.StateChanged += () => throw new InvalidOperationException("defeito de quem acompanha");
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await UntilStageAsync(s => s is { Phase: StagePhase.Announcing, Item.Song.Title: "Segunda" }, step: 500);
        await PlayingAsync("Segunda");
        await _tablet.PostAsync("/api/stage/skip");
        Assert.Equal(StagePhase.Idle, Stage.Phase);
    }

    private sealed class BrokenJudge : IPerformanceJudge
    {
        public bool NeedsTurns(QueueItem item) => throw new InvalidOperationException("defeito na avaliação");

        public Outcome Close(long take, double positionMs, bool hasEnded, bool wasPlayed, bool canGoOn) => throw new InvalidOperationException("defeito na avaliação");
    }

    [Fact]
    public async Task Entre_uma_musica_e_outra_ninguem_ve_o_palco_vazio()
    {
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await AdvanceAsync(3000);

        // A fila muda no meio da passagem: é a hora em que um aparelho pode perguntar pelo palco.
        var seen = new List<StageState>();
        _server.Get<QueueRepository>().Changed += () => seen.Add(Stage);
        await _tablet.PostAsync("/api/stage/skip", new { take = Stage.Take });
        await UntilStageAsync(s => s is { Phase: StagePhase.Announcing, Item.Song.Title: "Segunda" });

        Assert.NotEmpty(seen);
        Assert.All(seen, s => Assert.Equal((StagePhase.Playing, "Primeira", true), (s.Phase, s.Item?.Song.Title, s.Position!.Moving)));
    }

    [Fact]
    public async Task Pausar_ir_a_outro_ponto_e_recomecar()
    {
        await AddAsync("Primeira");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await AdvanceAsync(5000);
        await _tablet.PostAsync("/api/stage/pause");
        await AdvanceAsync(100);
        var paused = Stage.Position!;
        Assert.InRange(paused.Ms, 4000, 6000);
        await AdvanceAsync(3000);
        Assert.Equal((paused.Ms, false), (Stage.Position!.Ms, Stage.Position.Moving));

        await _tablet.PostAsync("/api/stage/seek", new { positionMs = 12_000 });
        await UntilStageAsync(s => s.Position!.Ms == 12_000);
        Assert.Equal(StagePhase.Paused, Stage.Phase);
        await _tablet.PostAsync("/api/stage/play");
        await AdvanceAsync(1000);
        Assert.InRange(Stage.Position!.Ms, 12_800, 13_000);

        var take = Stage.Take;
        await _tablet.PostAsync("/api/stage/pause");
        await _tablet.PostAsync("/api/stage/restart");
        await UntilStageAsync(s => s.Position is { Moving: true, Ms: < 1000 }, step: 20);
        Assert.Equal((StagePhase.Playing, take + 1), (Stage.Phase, Stage.Take));

        // Arrastar a barra manda muitos pedidos; vale o último.
        await Task.WhenAll(Enumerable.Range(1, 9).Select(i => _tablet.PostAsync("/api/stage/seek", new { positionMs = i * 1000 })));
        await _tablet.PostAsync("/api/stage/seek", new { positionMs = 15_000 });
        await UntilStageAsync(s => s.Position!.Ms is > 15_000 and < 17_000, step: 20);
    }

    [Fact]
    public async Task Todos_os_aparelhos_calculam_o_mesmo_ponto_da_musica()
    {
        using var phone = await _server.PairAsync(DeviceRole.Guest, "Celular", DeviceKind.Phone);
        await using var socket = await phone.ConnectAsync("stage");
        await AddAsync("Primeira");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await AdvanceAsync(2000);
        var early = (await socket.StateAsync("stage", s => s.GetProperty("phase").GetString() == "playing" && s.GetProperty("position").GetProperty("moving").GetBoolean())).GetProperty("position");
        var received = socket.Received.Count;
        await AdvanceAsync(12_000);

        // Uma mensagem no começo basta para a música inteira: nada é mandado a cada segundo.
        var expected = Stage.Position!;
        Assert.Equal(expected.Ms, early.GetProperty("ms").GetDouble() + expected.At - early.GetProperty("at").GetDouble(), 12.0);
        Assert.InRange(socket.Received.Count - received, 0, 2);
    }

    [Fact]
    public async Task Musica_que_nao_abre_avisa_sai_da_fila_e_a_festa_segue()
    {
        await using var socket = await _tablet.ConnectAsync("stage");
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        // O arquivo estraga depois de entrar na fila, com o mesmo tamanho e data.
        var path = Path.Combine(_server.Music, "Ana - Primeira.wav");
        var date = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path, new byte[new FileInfo(path).Length]);
        File.SetLastWriteTimeUtc(path, date);

        await _tablet.PostAsync("/api/stage/play");
        var failure = (await socket.EventAsync("song-failed")).GetProperty("data");
        Assert.Equal("Primeira", failure.GetProperty("title").GetString());
        Assert.Contains("danificado", failure.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("danificado", Stage.Problem, StringComparison.Ordinal);
        await PlayingAsync("Segunda");
        Assert.Empty(_server.Get<QueueRepository>().Waiting());
    }

    [Fact]
    public async Task Musica_cortada_no_meio_diz_o_que_houve_e_a_festa_segue()
    {
        await using var socket = await _tablet.ConnectAsync("stage");
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        SampleFiles.CutShort(Path.Combine(_server.Music, "Ana - Primeira.wav"), 8);
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await AdvanceAsync(7000);
        Assert.Equal((StagePhase.Playing, null), (Stage.Phase, Stage.Problem));

        // O programa ainda insiste por alguns segundos, e nesse meio-tempo a música espera calada.
        await _server.UntilAsync(() => _server.Get<SongPlayer>().Error is not null, "o fim das tentativas", 20_000);
        await UntilStageAsync(s => s.Phase == StagePhase.Idle);
        Assert.Contains("Primeira: O arquivo parou de ser lido", Stage.Problem, StringComparison.Ordinal);
        Assert.Equal("Primeira", (await socket.EventAsync("song-failed")).GetProperty("data").GetProperty("title").GetString());
        Assert.Equal(0, Songs().Single(s => s.Title == "Primeira").PlayCount);
        await PlayingAsync("Segunda");
        Assert.Empty(_server.Get<QueueRepository>().Waiting());
    }

    [Fact]
    public async Task Sem_conseguir_gravar_a_festa_explica_espera_e_segue_de_onde_parou()
    {
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        var database = _server.Get<Database>();
        database.Write(c => c.Execute("""
            CREATE TRIGGER sem_espaco BEFORE UPDATE ON queue_items BEGIN SELECT RAISE(ABORT, 'sem espaço'); END;
            CREATE TRIGGER sem_saida BEFORE DELETE ON queue_items BEGIN SELECT RAISE(ABORT, 'sem espaço'); END;
            CREATE TRIGGER sem_conta BEFORE UPDATE ON songs BEGIN SELECT RAISE(ABORT, 'sem espaço'); END;
            """));

        await UntilStageAsync(s => s.Phase == StagePhase.Idle, step: 500);
        Assert.Equal("O karaokê não conseguiu gravar os dados.", Stage.Problem);
        var refused = await _tablet.PostAsync("/api/stage/start", new { itemId = _server.Get<QueueRepository>().Waiting().Single().Id }, HttpStatusCode.ServiceUnavailable);
        Assert.Equal("dados_indisponiveis", refused.GetProperty("error").GetString());
        await AdvanceAsync(12_000);
        Assert.Equal(StagePhase.Idle, Stage.Phase);

        // Liberado o espaço, a próxima entra sozinha, e a que já tocou não volta.
        database.Write(c => c.Execute("DROP TRIGGER sem_espaco; DROP TRIGGER sem_saida; DROP TRIGGER sem_conta;"));
        await PlayingAsync("Segunda");
        Assert.Empty(_server.Get<QueueRepository>().Waiting());
    }

    [Fact]
    public async Task Computador_que_dormiu_no_meio_da_musica_acorda_em_pausa()
    {
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await AdvanceAsync(3000);
        var before = Stage.Position!.Ms;

        _clock.Advance(3_600_000);
        await _server.UntilAsync(() => Stage.Phase == StagePhase.Paused, "a pausa");
        await AdvanceAsync(5000);
        Assert.InRange(Stage.Position!.Ms, before, before + 1000);

        await _tablet.PostAsync("/api/stage/play");
        await AdvanceAsync(1000);
        Assert.InRange(Stage.Position!.Ms, before + 800, before + 2000);
    }

    [Fact]
    public async Task Servidor_reiniciado_no_meio_da_musica_devolve_ela_ao_topo_sem_tocar()
    {
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await AdvanceAsync(3000);

        await StopAsync();
        await StartAsync();
        var queue = _server.Get<QueueRepository>();
        await _server.UntilAsync(() => queue.OnStage() is null, "a volta à fila");
        Assert.Equal(["Primeira", "Segunda"], queue.Waiting().Select(i => i.Song.Title));
        await AdvanceAsync(20_000);
        Assert.Equal(StagePhase.Idle, Stage.Phase);

        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
    }

    [Fact]
    public async Task Dois_tablets_pulando_juntos_pulam_uma_musica_so()
    {
        await AddAsync("Primeira");
        await AddAsync("Segunda");
        await AddAsync("Terceira");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");

        using var other = await _server.PairAsync(name: "Outro tablet");
        var take = Stage.Take;
        await Task.WhenAll(_tablet.PostAsync("/api/stage/skip", new { take }), other.PostAsync("/api/stage/skip", new { take }));
        Assert.Equal("Segunda", Stage.Item!.Song.Title);

        // Escolher uma da fila passa na frente; interromper devolve ao topo e nada mais toca sozinho.
        var third = _server.Get<QueueRepository>().Waiting().Single();
        await _tablet.PostAsync("/api/stage/start", new { itemId = third.Id });
        Assert.Equal("Terceira", Stage.Item!.Song.Title);
        await _tablet.PostAsync("/api/stage/start", new { itemId = third.Id }, HttpStatusCode.Conflict);
        await _tablet.PostAsync("/api/stage/stop");
        Assert.Equal(StagePhase.Idle, Stage.Phase);
        await AddAsync("Primeira");
        await AdvanceAsync(15_000);
        Assert.Equal(StagePhase.Idle, Stage.Phase);
        Assert.Equal(["Terceira", "Primeira"], _server.Get<QueueRepository>().Waiting().Select(i => i.Song.Title));
    }

    [Fact]
    public async Task Volume_chega_na_caixa_e_convidado_nao_controla()
    {
        using var guest = await _server.PairAsync(DeviceRole.Guest, "Convidado", DeviceKind.Phone);
        await using var socket = await guest.ConnectAsync("sound");
        await AddAsync("Primeira");
        foreach (var command in new[] { "play", "pause", "restart", "stop", "skip" })
        {
            await guest.PostAsync("/api/stage/" + command, new { }, HttpStatusCode.Forbidden);
        }

        await guest.PutAsync("/api/sound/volume", new { music = 10 }, HttpStatusCode.Forbidden);
        await _tablet.PostAsync("/api/stage/skip", new { }, HttpStatusCode.Conflict);

        await _tablet.PatchAsync("/api/settings/sound", new { bufferMs = 30, evenVolume = false }, HttpStatusCode.Forbidden);
        using var panel = await _server.PairAsync(DeviceRole.Admin, "Painel", DeviceKind.Computer);
        await panel.PatchAsync("/api/settings/sound", new { bufferMs = 30, evenVolume = false });
        await panel.PutAsync("/api/sound/volume", new { music = 100 });
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await AdvanceAsync(1000);
        var loud = PeakOfLast(500);
        await _tablet.PutAsync("/api/sound/volume", new { music = 50 });
        Assert.Equal(50, (await socket.StateAsync("sound", s => s.GetProperty("musicVolume").GetInt32() == 50)).GetProperty("musicVolume").GetInt32());
        // O comando passa pela fila do palco; o som muda logo depois.
        await _tablet.PostAsync("/api/stage/play");
        await AdvanceAsync(1000);
        Assert.Equal(loud / 4, PeakOfLast(500), loud * 0.02);
    }

    [Fact]
    public async Task Tom_da_musica_chega_na_caixa_e_o_medidor_mostra_quanto_sai()
    {
        using var guest = await _server.PairAsync(DeviceRole.Guest, "Convidado", DeviceKind.Phone);
        await using var screen = await guest.ConnectAsync("sound", "output-level");
        await using var desk = await _tablet.ConnectAsync("output-level");
        await guest.PatchAsync("/api/settings/mix", new { bass = 6 }, HttpStatusCode.Forbidden);
        await AddAsync("Primeira");
        await _tablet.PostAsync("/api/stage/play");
        await PlayingAsync("Primeira");
        await AdvanceAsync(1000);
        var flat = PeakOfLast(500);
        var level = await desk.StateAsync("output-level", s => s.ValueKind == JsonValueKind.Object && s.GetProperty("peakDb").GetDouble() > -60);
        Assert.Equal(20 * Math.Log10(flat), level.GetProperty("peakDb").GetDouble(), 1.0);

        // A música é um tom de 300 Hz, entre a segunda e a terceira faixa.
        await _tablet.PatchAsync("/api/settings/mix", new { equalizer = new[] { 0, -12, -12, 0, 0, 0, 0 } });
        var mix = (await screen.StateAsync("sound", s => s.GetProperty("mix").GetProperty("equalizer")[1].GetInt32() == -12)).GetProperty("mix");
        Assert.Equal((0, 35), (mix.GetProperty("bass").GetInt32(), mix.GetProperty("echo").GetInt32()));
        await AdvanceAsync(1000);
        Assert.InRange(PeakOfLast(500), flat * 0.1, flat * 0.5);

        // Convidado não recebe o medidor: a tela dele não o mostra.
        Assert.DoesNotContain(screen.Received, m => m.GetProperty("t").GetString() == "state" && m.GetProperty("topic").GetString() == "output-level");
    }

    private StageState Stage => _server.Get<StageService>().State;

    private IReadOnlyList<SongSummary> Songs() => _server.Get<SongRepository>().Search(new SongQuery()).Items;

    private async Task StartAsync()
    {
        _sound = new VirtualBackend(_clock) { Record = true };
        _sound.Add("caixa", isDefault: true);
        _server = await TestServer.StartAsync(_folder, configure: services =>
        {
            services.AddSingleton<IMonotonicClock>(_clock);
            services.AddSingleton<IAudioBackend>(_sound);
        });
        _tablet = await _server.PairAsync();
        await _server.UntilAsync(() => _sound.Outputs.Count == 1, "a saída de som");
        Assert.Equal(3, Songs().Count);
    }

    private async Task StopAsync()
    {
        _tablet.Dispose();
        await _server.DisposeAsync();
    }

    private async Task AddAsync(string title)
        => await _tablet.PostAsync("/api/queue", new { songId = Songs().Single(s => s.Title == title).Id });

    /// <summary>Passa a contagem e espera a música soar.</summary>
    private async Task PlayingAsync(string title)
    {
        await UntilStageAsync(s => s.Item?.Song.Title == title && s is { Phase: StagePhase.Playing, Position.Moving: true });
    }

    /// <summary>O tempo anda em passos, com folga para o servidor acompanhar.</summary>
    private async Task AdvanceAsync(double ms)
    {
        for (var left = ms; left > 0; left -= 100)
        {
            _sound.Advance(Math.Min(100, left));
            await Task.Delay(1);
        }

        await Task.Delay(120);
    }

    private async Task UntilStageAsync(Func<StageState, bool> condition, double step = 100)
    {
        for (var i = 0; i < 1500; i++)
        {
            if (condition(Stage))
            {
                return;
            }

            _sound.Advance(step);
            await Task.Delay(5);
        }

        Assert.Fail($"O palco não chegou lá: {JsonSerializer.Serialize(Stage)}");
    }

    private float PeakOfLast(int ms) => _sound.Outputs[0].Recording.AsSpan()[^(ms * 96)..].ToArray().Max(Math.Abs);
}
