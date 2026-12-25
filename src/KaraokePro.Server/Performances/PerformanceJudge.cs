using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Music;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Settings;
using KaraokePro.Core.Time;
using KaraokePro.Scoring;
using KaraokePro.Server.Library;
using KaraokePro.Server.Microphones;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Performances;

/// <summary>A nota da música que está no palco.</summary>
/// <param name="Unscored">Por que esta música não vale nota; nulo quando vale.</param>
/// <param name="Voices">Um por microfone avaliado, com o que já passou.</param>
/// <param name="Result">A apresentação guardada, depois que a música acaba.</param>
/// <param name="HasFailed">A conta não pôde ser feita; o detalhe está no registro.</param>
/// <param name="ShowNotes">A televisão mostra as notas da melodia com a voz por cima.</param>
/// <param name="ShowScore">A televisão mostra a nota durante a música.</param>
public sealed record ScoreState(long Take, UnscoredReason? Unscored, IReadOnlyList<LiveScore> Voices, Performance? Result, bool HasFailed, bool ShowNotes, bool ShowScore);

/// <param name="Singers">Posições, na lista de cantores, de quem canta neste microfone. Mais de um: a nota é deles juntos.</param>
/// <param name="Total">Nulo até haver voz bastante para uma nota.</param>
/// <param name="Line">A última linha da letra que terminou.</param>
public sealed record LiveScore(IReadOnlyList<int> Singers, double? Total, Criteria? Criteria, LineScore? Line, IReadOnlyList<ScoreIssue> Issues);

/// <summary>
/// Avalia quem está no palco: junta o que cada microfone mede com o ponto da música em que foi cantado,
/// refaz a nota enquanto a música anda e guarda o resultado. Corre fora das linhas do som e da análise da
/// voz: se ela se atrasar, atrasa o número na tela, nunca a música.
/// </summary>
public sealed class PerformanceJudge : BackgroundService, IPerformanceJudge
{
    private const int TickMs = 50;
    private const double ScoreEveryMs = 400;

    /// <summary>A conta nunca ocupa mais que um décimo de um núcleo, por mais lento que seja o computador.</summary>
    private const double RestPerWork = 10;

    /// <summary>Cada envio repete o final do anterior: a televisão pode perder alguns sem falhar a linha.</summary>
    private const double TraceMs = 600;

    private readonly RealtimeHub _hub;
    private readonly StageService _stage;
    private readonly MicrophoneService _microphones;
    private readonly MicrophoneBank _bank;
    private readonly SongPlayer _player;
    private readonly SongRepository _songs;
    private readonly PerformanceRepository _performances;
    private readonly SettingsStore _settings;
    private readonly IMonotonicClock _clock;
    private readonly ILogger<PerformanceJudge> _log;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Lock _following = new();
    private readonly ConcurrentQueue<Evaluation> _closing = new();
    private volatile Evaluation? _current;
    private volatile ScoreState? _state;
    private long _closedTake = -1;
    private double _scoreAt;
    private double _scoredUntilMs = double.NaN;
    private double _tracedUntilMs = double.NaN;

    public PerformanceJudge(
        RealtimeHub hub,
        StageService stage,
        MicrophoneService microphones,
        MicrophoneBank bank,
        SongPlayer player,
        SongRepository songs,
        SongPreparer preparer,
        PerformanceRepository performances,
        SettingsStore settings,
        IMonotonicClock clock,
        ILogger<PerformanceJudge> log)
    {
        _hub = hub;
        _stage = stage;
        _microphones = microphones;
        _bank = bank;
        _player = player;
        _songs = songs;
        _performances = performances;
        _settings = settings;
        _clock = clock;
        _log = log;

        var anyone = new AccessRule(DeviceRole.Guest, AllowDisplay: true);
        hub.DefineTopic(Topics.Score, anyone, () => _state);
        hub.DefineTopic(Topics.Voice, anyone, () => null);
        stage.Judge = this;

        // O serviço dos microfones ouviu primeiro: quando a música começa, já se sabe quem canta com qual.
        stage.StateChanged += Follow;
        settings.Changed += section =>
        {
            if (section == ScoringSettings.SectionName)
            {
                _scoredUntilMs = double.NaN;
                ShowCurrent();
            }
        };
        preparer.Measured += id =>
        {
            if (_current is { } evaluation && evaluation.Item.Song.Id == id)
            {
                evaluation.TuningCents = Tuning(id);
            }
        };
    }

    public ScoreState? State => _state;

    /// <summary>O que cada microfone deve cantar na música do palco; nulo se ela não vai ser avaliada.</summary>
    public (long Take, IReadOnlyList<Lane> Lanes)? Melody => _current is { Voices.Count: > 0 } evaluation ? (evaluation.Take, [.. evaluation.Voices.Select(v => v.Lane)]) : null;

    public Outcome Close(long take, double positionMs, bool hasEnded, bool wasPlayed)
    {
        lock (_following)
        {
            if (_current is not { } evaluation || evaluation.Take != take)
            {
                return Outcome.Nothing;
            }

            _current = null;
            _closedTake = take;
            var isComplete = hasEnded || positionMs >= evaluation.EndMs;
            if (!isComplete && !wasPlayed)
            {
                evaluation.Leave();
                Show(null);
                return Outcome.Nothing;
            }

            evaluation.Close(_player.History(), _clock.NowMs, isComplete);
            _closing.Enqueue(evaluation);
            Wake();
            return !isComplete || evaluation.Problem(_settings.Get<ScoringSettings>()) is not null ? Outcome.Nothing
                : evaluation.Cards.Any(c => c.Total is not null) ? Outcome.Score
                : Outcome.Explanation;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                if (_current is null && _closing.IsEmpty)
                {
                    await _wake.Reader.ReadAsync(stoppingToken);
                }
                else
                {
                    await Task.Delay(TickMs, stoppingToken);
                }

                try
                {
                    Step();
                }
                catch (Exception error)
                {
                    // A nota pode falhar; a festa, não.
                    _log.LogError(error, "Falha na avaliação");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerrando: o que já foi cantado até o fim não se perde.
            while (_closing.TryDequeue(out var evaluation))
            {
                Finish(evaluation);
            }
        }
    }

    private void Step()
    {
        // Um microfone ligado durante a chamada muda quem canta com qual sem que o palco mude.
        Follow();
        if (_current is { } evaluation)
        {
            evaluation.Update(_microphones.DelayMs);
            var rules = _settings.Get<ScoringSettings>();
            if (evaluation.Problem(rules) is null && !evaluation.HasFailed)
            {
                try
                {
                    Trace(evaluation, rules);
                    Score(evaluation, rules);
                }
                catch (Exception error)
                {
                    evaluation.HasFailed = true;
                    _log.LogError(error, "A nota de {Title} parou de ser calculada", evaluation.Item.Song.Title);
                    ShowCurrent();
                }
            }
        }

        while (_closing.TryPeek(out var ended))
        {
            ended.Update(_microphones.DelayMs);
            if (!ended.IsHeard(_clock.NowMs))
            {
                break;
            }

            _closing.TryDequeue(out _);
            Finish(ended);
        }
    }

    /// <summary>Acompanha o palco: abre a avaliação de cada apresentação e liga os microfones dela.</summary>
    private void Follow()
    {
        lock (_following)
        {
            var stage = _stage.State;
            if (stage.Take == _closedTake)
            {
                // O palco já entregou esta apresentação e está trocando de cena.
                return;
            }

            if (stage is not { Phase: StagePhase.Announcing or StagePhase.Playing or StagePhase.Paused, Item: { } item })
            {
                if (stage.Phase == StagePhase.Idle && _current is { } abandoned)
                {
                    abandoned.Leave();
                    _current = null;
                    Show(null);
                }

                return;
            }

            var before = _current;
            if (before?.Take != stage.Take)
            {
                before?.Leave();
                (_scoreAt, _scoredUntilMs, _tracedUntilMs) = (0, double.NaN, double.NaN);
                _current = Open(stage, item);
            }

            if (_microphones.OnStage is { } plan && plan.Take == stage.Take && _current!.Arrange(plan.Microphones, id => _bank[id], _player.PositionAt) || before != _current)
            {
                ShowCurrent();
            }
        }

        Wake();
    }

    private Evaluation Open(StageState stage, Core.Queue.QueueItem item)
    {
        var media = _songs.Media(item.Song.Id);
        var reference = _songs.Reference(item.Song.Id);
        var offset = media?.LyricsOffsetMs ?? 0;
        return new Evaluation(
            stage.Take,
            item,
            reference is { Problem: null } ? Core.Music.Melody.FromJson(reference.Data).Shift(offset) : null,
            _songs.LyricsData(item.Song.Id) is { } lyrics ? Lyrics.FromJson(lyrics).Shift(offset) : Lyrics.Empty,
            Tuning(item.Song.Id),
            // Quem já nasce tocando é, quase sempre, a mesma música recomeçada.
            stage.Phase == StagePhase.Announcing ? null : _clock.NowMs);
    }

    private void Score(Evaluation evaluation, ScoringSettings rules)
    {
        var until = evaluation.UntilMs;
        if (_clock.NowMs < _scoreAt || until == _scoredUntilMs || double.IsNegativeInfinity(until))
        {
            return;
        }

        var watch = Stopwatch.StartNew();
        evaluation.Cards = Scorer.Score(evaluation.Analyze(rules), until);
        _scoredUntilMs = until;
        _scoreAt = _clock.NowMs + Math.Max(ScoreEveryMs, watch.Elapsed.TotalMilliseconds * RestPerWork);
        if (_current == evaluation)
        {
            ShowCurrent();
        }
    }

    private void Trace(Evaluation evaluation, ScoringSettings rules)
    {
        if (!rules.ShowNotes || evaluation.UntilMs == _tracedUntilMs || !_hub.HasSubscribers(Topics.Voice))
        {
            return;
        }

        _tracedUntilMs = evaluation.UntilMs;
        var voices = evaluation.Analyze(rules).Voices;
        _hub.PublishLive(Topics.Voice, new
        {
            take = evaluation.Take,
            voices = voices.Select((voice, i) =>
            {
                var alignment = evaluation.Cards.ElementAtOrDefault(i)?.AlignmentMs ?? 0;
                var until = voice.Track.UntilMs - alignment;
                return PerformanceViews.Points(VoiceTrace.Draw(voice, voices.Count == 2 ? voices[1 - i].Track : null, alignment, evaluation.TuningCents, rules, until - TraceMs, until));
            }),
        });
    }

    private void Finish(Evaluation evaluation)
    {
        evaluation.Leave();
        try
        {
            evaluation.TuningCents = Tuning(evaluation.Item.Song.Id);
            var rules = _settings.Get<ScoringSettings>();
            var unscored = evaluation.Problem(rules) ?? (evaluation.IsComplete ? null : UnscoredReason.Interrupted);
            var analysis = unscored is null ? evaluation.Analyze(rules) : null;
            var cards = analysis is null ? [] : Scorer.Score(analysis);
            var performance = _performances.Add(new PerformanceDraft
            {
                SongId = evaluation.Item.Song.Id,
                Mode = evaluation.Item.Mode,
                Duet = evaluation.Item.Duet,
                Singers = [.. evaluation.Item.Singers.Select((s, i) => (s.Participant.Id, cards.Count == 0 ? null : VoiceOf(evaluation, i)))],
                Voices = cards,
                Combined = evaluation.Item.Mode == Core.Queue.SingingMode.Duet && cards.Count == 2 ? Scorer.Combine(cards) : null,
                Unscored = unscored,
                Engine = Scorer.Version,
                Analysis = analysis is null ? null : AnalysisFile.Write(analysis),
            });
            _log.LogInformation(
                "{Title}: {Result}",
                evaluation.Item.Song.Title,
                unscored is not null ? $"sem avaliação ({unscored})" : string.Join(" e ", cards.Select(c => c.Total is { } total ? $"{total:0.0}" : $"sem nota ({string.Join(", ", c.Issues)})")));
            ShowResult(new ScoreState(evaluation.Take, unscored, Live(evaluation, cards), performance, false, rules.ShowNotes, rules.ShowLiveScore));
            _hub.Notify(Topics.Score, "performance", performance);
        }
        catch (Exception error)
        {
            _log.LogError(error, "A nota de {Title} não pôde ser fechada", evaluation.Item.Song.Title);
            if (_state is { } state && state.Take == evaluation.Take)
            {
                ShowResult(state with { HasFailed = true });
            }
        }
    }

    private double Tuning(long songId) => _songs.Media(songId)?.TuningCents ?? 0;

    private void ShowCurrent()
    {
        if (_current is { } evaluation)
        {
            var rules = _settings.Get<ScoringSettings>();
            Show(new ScoreState(evaluation.Take, evaluation.Problem(rules), Live(evaluation, evaluation.Cards), null, evaluation.HasFailed, rules.ShowNotes, rules.ShowLiveScore));
        }
    }

    /// <summary>A próxima música pode já estar no palco: aí o resultado só vai para o histórico.</summary>
    private void ShowResult(ScoreState state)
    {
        lock (_following)
        {
            if (_current is null)
            {
                Show(state);
            }
        }
    }

    private void Show(ScoreState? state)
    {
        _state = state;
        _hub.Publish(Topics.Score);
    }

    private static List<LiveScore> Live(Evaluation evaluation, IReadOnlyList<ScoreCard> cards)
        => [.. evaluation.Voices.Select((voice, i) => cards.ElementAtOrDefault(i) is { } card
            ? new LiveScore(voice.Singers, card.Total, card.Total is null ? null : card.Criteria, card.Lines.Count > 0 ? card.Lines[^1] : null, card.Issues)
            : new LiveScore(voice.Singers, null, null, null, []))];

    private static int? VoiceOf(Evaluation evaluation, int singer)
    {
        for (var i = 0; i < evaluation.Voices.Count; i++)
        {
            if (evaluation.Voices[i].Singers.Contains(singer))
            {
                return i;
            }
        }

        return null;
    }

    private void Wake() => _wake.Writer.TryWrite(true);
}
