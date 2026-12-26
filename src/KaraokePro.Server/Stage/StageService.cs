using System.Threading.Channels;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.Queue;
using KaraokePro.Core.Settings;
using KaraokePro.Core.Time;
using KaraokePro.Server.Diagnostics;
using KaraokePro.Server.Library;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Server.Stage;

public enum StagePhase
{
    /// <summary>Ninguém no palco.</summary>
    Idle,

    /// <summary>A próxima apresentação está na tela, esperando a contagem ou alguém tocar.</summary>
    Announcing,
    Playing,
    Paused,

    /// <summary>A música acabou e o resultado está na tela.</summary>
    Results,
}

/// <summary>
/// Ponto da música num instante do relógio do servidor. Quem recebe calcula o resto:
/// <c>ms + (agora - at)</c> enquanto <paramref name="Moving"/>.
/// </summary>
public sealed record StagePosition(double Ms, double At, bool Moving);

public sealed record StageState
{
    public required StagePhase Phase { get; init; }

    /// <summary>Muda a cada apresentação e a cada recomeço da mesma música.</summary>
    public long Take { get; init; }

    public QueueItem? Item { get; init; }

    /// <summary>No duelo um de cada vez, a posição de quem canta agora; nulo quando não há vez.</summary>
    public int? Turn { get; init; }

    public int DurationMs { get; init; }

    public StagePosition? Position { get; init; }

    /// <summary>Quando a contagem acaba, no relógio do servidor. Nulo: espera alguém tocar.</summary>
    public double? ContinuesAt { get; init; }

    /// <summary>A música ainda está sendo aberta.</summary>
    public bool Loading { get; init; }

    /// <summary>Andamento, em porcento, do vídeo que está sendo convertido para a televisão.</summary>
    public int? Preparing { get; init; }

    /// <summary>Por que a última música não tocou.</summary>
    public string? Problem { get; init; }
}

/// <summary>O que há para mostrar de uma apresentação que acabou.</summary>
public enum Outcome
{
    Nothing,

    /// <summary>Não vai haver nota, e quem cantou merece saber por quê.</summary>
    Explanation,
    Score,

    /// <summary>No duelo um de cada vez, o primeiro acabou: falta o segundo.</summary>
    NextTurn,
}

/// <summary>Quem avalia as apresentações. O palco só avisa que uma acabou; a conta é feita fora dele.</summary>
public interface IPerformanceJudge
{
    /// <summary>Este duelo só tem duas notas se cada pessoa cantar na sua vez?</summary>
    bool NeedsTurns(QueueItem item);

    /// <param name="hasEnded">Tocou até o fim; se não, parou em <paramref name="positionMs"/>.</param>
    /// <param name="wasPlayed">Tocou o bastante para contar como cantada.</param>
    /// <param name="canGoOn">Se ainda faltar alguém cantar, o palco vai chamar.</param>
    Outcome Close(long take, double positionMs, bool hasEnded, bool wasPlayed, bool canGoOn);
}

/// <summary>O comando não faz sentido agora; a mensagem é para quem usa.</summary>
public sealed class StageException(string message) : Exception(message);

/// <summary>
/// Conduz a festa: chama a próxima, conta o tempo, toca, pausa e passa adiante. Todos os comandos
/// entram numa fila e são atendidos um a um, então dois tablets apertando juntos não se atropelam.
/// </summary>
public sealed class StageService : LastingService
{
    private const int TickMs = 40;
    private const double PublishDriftMs = 12;
    private const double ProblemPauseMs = 5000;
    private const int VideoCheckMs = 150;

    /// <summary>Um intervalo destes entre dois tiques não é demora: o computador dormiu.</summary>
    private const double SleptMs = 10_000;

    /// <summary>Faltando menos que isto, um arquivo que para de ser lido só tinha lixo no fim: a música acabou.</summary>
    private const double TailMs = 2000;

    /// <summary>Ler por que não houve nota leva menos tempo que ver o resultado.</summary>
    private const int LongestExplanationSeconds = 8;

    /// <summary>O microfone precisa trocar de mão, mesmo que a festa não faça pausa entre as músicas.</summary>
    private const int HandOverSeconds = 6;

    private readonly QueueRepository _queue;
    private readonly SongRepository _songs;
    private readonly SettingsStore _settings;
    private readonly SongPlayer _player;
    private readonly SongSounds _sounds;
    private readonly VideoStore _videos;
    private readonly Screens _screens;
    private readonly IMonotonicClock _clock;
    private readonly Channel<Func<Task>> _commands = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });

    // Só a linha dos comandos altera os campos abaixo.
    private volatile StageState _state = new() { Phase = StagePhase.Idle };
    // O que se vê de fora: muda em passo completo, e entre a música e o resultado dela não aparece um palco vazio.
    private volatile StageState _shown = new() { Phase = StagePhase.Idle };
    private SongMedia? _media;
    private long _take;
    private bool _isArmed;
    private double? _nextAt;
    private bool _isSeeking;
    private double? _wantedSeek;
    private long _reportedUnderruns;
    private CancellationTokenSource _loading = new();
    private volatile StagePosition? _published;
    private Task<bool>? _nextCommand;

    public StageService(QueueRepository queue, SongRepository songs, SettingsStore settings, SongPlayer player, SongSounds sounds, SongPreparer preparer, VideoStore videos, Screens screens, IMonotonicClock clock, ILogger<StageService> log)
        : base(log)
    {
        _queue = queue;
        _songs = songs;
        _settings = settings;
        _player = player;
        _sounds = sounds;
        _videos = videos;
        _screens = screens;
        _clock = clock;
        queue.Changed += () => Post(OnQueueChanged);
        preparer.Measured += songId => Post(() => OnMeasured(songId));
        settings.Changed += section =>
        {
            if (section == SoundSettings.SectionName)
            {
                Post(() =>
                {
                    ApplyVolume();
                    return Task.CompletedTask;
                });
            }
        };
    }

    public event Action? StateChanged;

    public IPerformanceJudge? Judge { private get; set; }

    /// <summary>A música não abriu, com a mensagem pronta para mostrar.</summary>
    public event Action<QueueItem, string>? SongFailed;

    /// <summary>O estado com a posição de agora.</summary>
    public StageState State
    {
        get
        {
            var shown = _shown;
            return shown with { Position = ReferenceEquals(shown, _state) ? CurrentPosition(shown) : _published };
        }
    }

    /// <summary>O mesmo que <see cref="State"/>, guardado como o que os aparelhos sabem: a partir dele se mede o desvio.</summary>
    public StageState Announce()
    {
        var state = State;
        _published = state.Position;
        return state;
    }

    /// <summary>Começa a próxima, encurta a contagem ou retoma, conforme o momento.</summary>
    public Task PlayAsync() => Ask(() =>
    {
        switch (_state.Phase)
        {
            case StagePhase.Idle:
                _isArmed = true;
                StartNext(null);
                break;
            case StagePhase.Announcing:
                _isArmed = true;
                Set(_state with { ContinuesAt = _clock.NowMs });
                break;
            case StagePhase.Paused:
                _player.Play();
                Set(_state with { Phase = StagePhase.Playing });
                break;
            case StagePhase.Results:
                Continue();
                break;
        }

        return Task.CompletedTask;
    });

    /// <summary>Chama uma música específica da fila. A que está tocando termina ali.</summary>
    public Task StartAsync(long itemId) => Ask(() =>
    {
        // Confere antes de tirar do palco quem está cantando.
        var item = _queue.Find(itemId) ?? throw new StageException("Essa música não está mais na fila.");
        if (item.Id == _state.Item?.Id)
        {
            throw new StageException("Essa música já está no palco.");
        }

        if (!item.Song.Available)
        {
            throw new StageException("O arquivo dessa música não foi encontrado no computador.");
        }

        _isArmed = true;
        StartNext(itemId);
        return Task.CompletedTask;
    });

    /// <summary>Pausa a música, ou segura a contagem até alguém tocar.</summary>
    public Task PauseAsync() => Ask(() =>
    {
        Hold();
        return Task.CompletedTask;
    });

    /// <summary>Encerra a apresentação atual e segue para a próxima.</summary>
    /// <param name="take">A apresentação que a pessoa via ao pedir: dois tablets pulando juntos pulam uma vez só.</param>
    public Task SkipAsync(long? take) => Ask(() =>
    {
        if (_state.Phase == StagePhase.Idle)
        {
            throw new StageException("Não há nenhuma música tocando.");
        }

        if (take is not null && take != _take)
        {
            return Task.CompletedTask;
        }

        if (_state.Phase == StagePhase.Results)
        {
            Continue();
        }
        else
        {
            EndSong(hasEnded: false);
        }

        return Task.CompletedTask;
    });

    public Task RestartAsync() => Ask(() =>
    {
        RequireSong();
        _take++;
        Set(_state with { Phase = StagePhase.Playing, Take = _take });
        SeekTo(0);
        return Task.CompletedTask;
    });

    public Task SeekAsync(double positionMs) => Ask(() =>
    {
        RequireSong();
        SeekTo(Math.Clamp(positionMs, 0, Math.Max(0, _state.DurationMs - 1000)));
        return Task.CompletedTask;
    });

    /// <summary>Interrompe a festa: a música volta a ser a primeira da fila e nada começa sozinho.</summary>
    public Task InterruptAsync() => Ask(() =>
    {
        _isArmed = false;
        _nextAt = null;
        if (_state.Phase is StagePhase.Idle)
        {
            return Task.CompletedTask;
        }

        // Depois do resultado a música já saiu da fila; antes dele, volta a ser a primeira.
        _queue.ReturnOnStage();
        Unload();
        Set(new StageState { Phase = StagePhase.Idle, Take = _take });
        return Task.CompletedTask;
    });

    protected override async Task RunAsync(CancellationToken stopping)
    {
        // O servidor caiu no meio de uma música: ela volta a ser a próxima, e só toca quando pedirem.
        _queue.ReturnOnStage();
        Set(new StageState { Phase = StagePhase.Idle, Take = _take });
        ApplyVolume();
        try
        {
            // Encerrando, a música no palco fica marcada e volta ao topo na próxima abertura.
            while (!stopping.IsCancellationRequested)
            {
                var (since, isResting) = (_clock.NowMs, IsResting);
                await WaitAsync(stopping);
                if (!isResting && _clock.NowMs - since > SleptMs)
                {
                    Log.LogInformation("O computador ficou {Seconds:0} segundos parado; o palco espera alguém continuar", (_clock.NowMs - since) / 1000);
                    Hold();
                }

                while (_commands.Reader.TryRead(out var command))
                {
                    await RunAsync(command);
                }

                await RunAsync(() =>
                {
                    Tick();
                    return Task.CompletedTask;
                });
            }
        }
        finally
        {
            Unload();
        }
    }

    /// <summary>Palco vazio e nada marcado para começar.</summary>
    private bool IsResting => _state.Phase == StagePhase.Idle && _nextAt is null;

    /// <summary>Para a música, ou a contagem, até alguém mandar seguir.</summary>
    private void Hold()
    {
        _nextAt = null;
        switch (_state.Phase)
        {
            case StagePhase.Playing:
                _player.Pause();
                Set(_state with { Phase = StagePhase.Paused });
                break;
            case StagePhase.Announcing or StagePhase.Results:
                Set(_state with { ContinuesAt = null });
                break;
        }
    }

    /// <summary>Espera um comando; com algo no palco, também o passar do tempo.</summary>
    private async Task WaitAsync(CancellationToken stopping)
    {
        _nextCommand ??= _commands.Reader.WaitToReadAsync(stopping).AsTask();
        if (IsResting)
        {
            await _nextCommand;
        }
        else
        {
            await Task.WhenAny(_nextCommand, Task.Delay(TickMs, stopping));
            stopping.ThrowIfCancellationRequested();
        }

        if (_nextCommand.IsCompleted)
        {
            _nextCommand = null;
        }
    }

    private async Task RunAsync(Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception error)
        {
            // Um defeito aqui não pode calar o karaokê para sempre.
            Log.LogError(error, "Falha na condução do palco");
        }

        if (!ReferenceEquals(_shown, _state))
        {
            // O passo parou no meio: mostra o que ficou.
            Set(_state);
        }
    }

    private void Tick()
    {
        var now = _clock.NowMs;
        switch (_state.Phase)
        {
            case StagePhase.Idle when _nextAt <= now:
                Continue();
                break;

            case StagePhase.Announcing when _state is { Turn: not 1, Item: { } item } && FirstTurn(item) is var turn && turn != _state.Turn:
                // Um microfone foi ligado, ou caiu, antes de o duelo começar.
                Set(_state with { Turn = turn });
                break;

            case StagePhase.Announcing when !_state.Loading && _state.ContinuesAt <= now:
                _player.Play();
                Set(_state with { Phase = StagePhase.Playing, ContinuesAt = null });
                break;

            case StagePhase.Playing when _player.HasEnded:
                var cut = _state.DurationMs - _player.PositionAt(now).Ms > TailMs ? _player.Error : null;
                EndSong(hasEnded: cut is null, cut);
                break;

            case StagePhase.Playing or StagePhase.Paused:
                // A placa de som tem relógio próprio: quando ele se afasta do que foi publicado, avisa.
                if (Drift() > PublishDriftMs)
                {
                    Notify();
                }

                break;

            case StagePhase.Results when _state.ContinuesAt <= now:
                Continue();
                break;
        }
    }

    /// <summary>A música acabou ou foi pulada: mostra o resultado, se houver, e segue.</summary>
    /// <param name="cut">O que fez o som parar antes do fim.</param>
    private void EndSong(bool hasEnded, Exception? cut = null)
    {
        var item = _state.Item;
        var outcome = LeaveStage(hasEnded, canGoOn: true);
        if (outcome == Outcome.NextTurn)
        {
            Call(item!, 1);
            return;
        }

        if (cut is not null && outcome != Outcome.Score)
        {
            Fail(item!, (cut as SongSoundException)?.Message ?? "O som parou no meio da música.");
            return;
        }

        var seconds = outcome switch
        {
            Outcome.Score => _settings.Get<StageSettings>().ResultsSeconds,
            Outcome.Explanation => Math.Min(_settings.Get<StageSettings>().ResultsSeconds, LongestExplanationSeconds),
            _ => 0,
        };
        if (seconds > 0)
        {
            Set(new StageState { Phase = StagePhase.Results, Take = _take, Item = item, ContinuesAt = _clock.NowMs + (seconds * 1000) });
        }
        else
        {
            Continue();
        }
    }

    /// <summary>Segue para a próxima da fila, ou descansa se ela acabou ou se é para esperar.</summary>
    private void Continue()
    {
        try
        {
            if (ShouldGoOn())
            {
                StartNext(null);
            }
            else
            {
                _nextAt = null;
                Set(new StageState { Phase = StagePhase.Idle, Take = _take });
            }
        }
        catch (SqliteException error)
        {
            Log.LogError(error, "A próxima música não pôde ser chamada");
            Explain(DatabaseTrouble.Explain(error)!);
        }
    }

    /// <summary>A música não toca, ou parou de tocar. Ela já saiu da fila, para não travar a festa.</summary>
    private void Fail(QueueItem item, string problem)
    {
        Explain($"{item.Song.Title}: {problem}");
        SongFailed?.Invoke(item, problem);
    }

    /// <summary>Palco vazio, com o motivo na tela. Daqui a pouco a festa tenta seguir.</summary>
    private void Explain(string problem)
    {
        Set(new StageState { Phase = StagePhase.Idle, Take = _take, Problem = problem });
        _nextAt = _clock.NowMs + ProblemPauseMs;
    }

    private void StartNext(long? itemId)
    {
        if (_state.Phase is not (StagePhase.Idle or StagePhase.Results))
        {
            LeaveStage(hasEnded: false, canGoOn: false);
            _nextAt = _clock.NowMs + ProblemPauseMs;
        }

        // Se a fila não puder ser lida nem gravada agora, continua marcado tentar de novo daqui a pouco.
        var next = _queue.TakeNext(itemId);
        _nextAt = null;
        if (next is not { } item)
        {
            Set(new StageState { Phase = StagePhase.Idle, Take = _take });
            throw new StageException(_queue.Waiting().Count == 0
                ? "A fila está vazia. Escolha uma música para começar."
                : "Os arquivos das músicas da fila não foram encontrados no computador.");
        }

        Call(item, FirstTurn(item));
    }

    /// <summary>Põe na tela quem vai cantar e abre a música.</summary>
    private void Call(QueueItem item, int? turn)
    {
        _take++;
        _media = _songs.Media(item.Song.Id);
        var pause = _settings.Get<StageSettings>().AnnounceSeconds;
        Set(new StageState
        {
            Phase = StagePhase.Announcing,
            Take = _take,
            Item = item,
            Turn = turn,
            DurationMs = _media?.DurationMs ?? item.Song.DurationMs,
            ContinuesAt = _clock.NowMs + (Math.Max(pause, turn == 1 ? HandOverSeconds : 0) * 1000),
            Loading = true,
        });
        Log.LogInformation("No palco: {Title}, de {Artist}", item.Song.Title, item.Song.Artist);
        _ = LoadAsync(_take, _media);
    }

    /// <summary>Zero se este duelo é um de cada vez, porque pediram ou porque só assim há duas notas.</summary>
    private int? FirstTurn(QueueItem item)
        => item is { Mode: SingingMode.Duel, Singers.Count: 2 } && (item.Duet == DuetKind.Turns || AskJudge(judge => judge.NeedsTurns(item), false)) ? 0 : null;

    /// <summary>Abre a música fora da linha dos comandos: o palco continua respondendo enquanto isso.</summary>
    private async Task LoadAsync(long take, SongMedia? media)
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        var cancellation = _loading.Token;
        string? problem = null;
        try
        {
            ApplyVolume();
            await _player.LoadAsync(_sounds.Create(media ?? throw new SongSoundException("Essa música não está mais na biblioteca.")), 0, cancellation);
            await WaitForVideoAsync(take, media, cancellation);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (SongSoundException error)
        {
            problem = error.Message;
            Log.LogWarning(error, "A música {Id} não abriu", media?.Id);
        }
        catch (Exception error)
        {
            problem = "A música não abriu. O detalhe está no registro do PC.";
            Log.LogError(error, "A música {Id} não abriu", media?.Id);
        }

        Post(() => OnLoaded(take, problem));
    }

    /// <summary>
    /// Num vídeo de karaokê a letra está na imagem: a música espera ele ficar pronto. Costuma já
    /// estar, porque a conversão começa quando a música entra na fila.
    /// </summary>
    private async Task WaitForVideoAsync(long take, SongMedia media, CancellationToken cancellation)
    {
        int? shown = null;
        while (_screens.IsAnyOnline && _videos.State(media) is { Status: VideoStatus.Waiting or VideoStatus.Working } video)
        {
            if (video.Status == VideoStatus.Working && video.Percent != shown)
            {
                shown = video.Percent;
                Post(() =>
                {
                    if (take == _take && _state.Loading)
                    {
                        Set(_state with { Preparing = video.Percent });
                    }

                    return Task.CompletedTask;
                });
            }

            await Task.Delay(VideoCheckMs, cancellation);
        }
    }

    private Task OnLoaded(long take, string? problem)
    {
        if (take != _take || _state.Item is not { } item)
        {
            return Task.CompletedTask;
        }

        if (problem is null)
        {
            Set(_state with { Loading = false, Preparing = null });
            return Task.CompletedTask;
        }

        Unload();
        Save(_queue.FinishOnStage);
        Fail(item, problem);
        return Task.CompletedTask;
    }

    /// <summary>Tira a música do palco e entrega a apresentação a quem avalia.</summary>
    /// <param name="canGoOn">Num duelo um de cada vez, chamar o segundo se o primeiro cantou até o fim.</param>
    private Outcome LeaveStage(bool hasEnded, bool canGoOn)
    {
        var outcome = Outcome.Nothing;
        if (_state.Item is { } item)
        {
            var position = _player.PositionAt(_clock.NowMs).Ms;
            var wasPlayed = hasEnded || position > _state.DurationMs * 0.5;
            outcome = AskJudge(judge => judge.Close(_take, position, hasEnded, wasPlayed, canGoOn), Outcome.Nothing);
            if ((wasPlayed || _state.Turn == 1) && outcome != Outcome.NextTurn)
            {
                // Quem canta na segunda vez pode desistir logo: a música já tocou inteira para a primeira pessoa.
                Save(() => _songs.CountPlay(item.Song.Id, DateTimeOffset.UtcNow));
            }

            if (_player.Error is { } error)
            {
                Log.LogWarning(error, "O áudio de {Title} terminou antes da hora", item.Song.Title);
            }

            if (_player.Underruns - _reportedUnderruns is > 0 and var missed)
            {
                _reportedUnderruns = _player.Underruns;
                Log.LogWarning("Faltou áudio em {Count} blocos durante {Title}: o disco ou o computador não acompanhou", missed, item.Song.Title);
            }
        }

        Unload();
        _state = new StageState { Phase = StagePhase.Idle, Take = _take };
        if (outcome != Outcome.NextTurn)
        {
            Save(_queue.FinishOnStage);
        }

        return outcome;
    }

    /// <summary>Com o disco cheio ou o banco preso, a festa segue: o que ficar na fila sai dela quando a próxima for chamada.</summary>
    private void Save(Action write)
    {
        try
        {
            write();
        }
        catch (SqliteException error)
        {
            Log.LogError(error, "O fim da música não pôde ser gravado");
        }
    }

    private void Unload()
    {
        _loading.Cancel();
        _player.Unload();
        _media = null;
        _wantedSeek = null;
    }

    private void SeekTo(double positionMs)
    {
        if (_isSeeking)
        {
            // Arrastando a barra chegam muitos pedidos: vale o último.
            _wantedSeek = positionMs;
            return;
        }

        _isSeeking = true;
        _ = CueAsync(positionMs);
    }

    private async Task CueAsync(double target)
    {
        try
        {
            await _player.SeekAsync(target);
        }
        catch (Exception error)
        {
            Log.LogWarning(error, "Não foi possível ir para {Position:0} ms", target);
        }

        Post(() =>
        {
            _isSeeking = false;
            if (_wantedSeek is { } wanted)
            {
                _wantedSeek = null;
                SeekTo(wanted);
                return Task.CompletedTask;
            }

            if (_state.Phase == StagePhase.Playing)
            {
                // Recomeçar uma música pausada só solta o som no ponto novo.
                _player.Play();
            }

            Notify();
            return Task.CompletedTask;
        });
    }

    private Task OnQueueChanged()
    {
        // A festa já começou e a fila tinha acabado: quem pede uma música é atendido na hora.
        if (IsResting && ShouldGoOn())
        {
            StartNext(null);
        }

        return Task.CompletedTask;
    }

    private Task OnMeasured(long songId)
    {
        if (_media?.Id != songId || _songs.Media(songId) is not { } media)
        {
            return Task.CompletedTask;
        }

        if (_state.Phase == StagePhase.Announcing)
        {
            // Só antes de começar: mudar o volume no meio da música chamaria atenção.
            _media = media;
            ApplyVolume();
        }

        Set(_state with { DurationMs = media.DurationMs });
        return Task.CompletedTask;
    }

    private bool ShouldGoOn() => _isArmed && _settings.Get<StageSettings>().AutoPlay && _queue.Waiting().Any(i => i.Song.Available);

    private void ApplyVolume()
    {
        var sound = _settings.Get<SoundSettings>();
        var level = sound.MusicVolume / 100.0;
        var correction = sound.EvenVolume ? _media?.GainDb ?? 0 : 0;
        // Ao quadrado: a metade do controle soa como metade do volume.
        _player.Gain = (float)(level * level * Math.Pow(10, correction / 20));
    }

    private void RequireSong()
    {
        if (_state.Phase is not (StagePhase.Playing or StagePhase.Paused))
        {
            throw new StageException("Não há nenhuma música tocando.");
        }
    }

    private StagePosition? CurrentPosition(StageState state)
    {
        if (state.Phase is not (StagePhase.Playing or StagePhase.Paused))
        {
            return null;
        }

        var now = _clock.NowMs;
        var position = _player.PositionAt(now);
        return new StagePosition(Math.Round(position.Ms, 1), Math.Round(now, 1), position.IsMoving && state.Phase == StagePhase.Playing);
    }

    private double Drift()
    {
        if (_published is not { } published || CurrentPosition(_state) is not { } current)
        {
            return double.PositiveInfinity;
        }

        if (published.Moving != current.Moving)
        {
            return double.PositiveInfinity;
        }

        return Math.Abs(current.Ms - (published.Ms + (published.Moving ? current.At - published.At : 0)));
    }

    private void Set(StageState state)
    {
        _state = state;
        _shown = state;
        Notify();
    }

    /// <summary>Quem acompanha o palco pode falhar. A festa, não.</summary>
    private void Notify()
    {
        foreach (var follow in StateChanged?.GetInvocationList().Cast<Action>() ?? [])
        {
            try
            {
                follow();
            }
            catch (Exception error)
            {
                Log.LogError(error, "Falha ao acompanhar o palco");
            }
        }
    }

    private T AskJudge<T>(Func<IPerformanceJudge, T> question, T otherwise)
    {
        try
        {
            return Judge is { } judge ? question(judge) : otherwise;
        }
        catch (Exception error)
        {
            Log.LogError(error, "Falha na avaliação");
            return otherwise;
        }
    }

    private void Post(Func<Task> command) => _commands.Writer.TryWrite(command);

    private Task Ask(Func<Task> command)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () =>
        {
            try
            {
                await command();
                done.SetResult();
            }
            catch (Exception error)
            {
                done.SetException(error);
            }
        });
        return done.Task;
    }
}
