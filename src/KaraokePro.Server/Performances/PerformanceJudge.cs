using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Music;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Core.Settings;
using KaraokePro.Core.Time;
using KaraokePro.Scoring;
using KaraokePro.Server.Diagnostics;
using KaraokePro.Server.Library;
using KaraokePro.Server.Microphones;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Performances;

/// <summary>A nota da música que está no palco.</summary>
/// <param name="Unscored">Por que esta música não vale nota; nulo quando vale.</param>
/// <param name="Voices">Um por microfone avaliado, com o que já passou. No duelo um de cada vez, primeiro o de quem já cantou.</param>
/// <param name="Record">A maior nota da casa nesta música, antes desta apresentação.</param>
/// <param name="Result">A apresentação guardada, depois que a música acaba.</param>
/// <param name="HasFailed">A conta não pôde ser feita; o detalhe está no registro.</param>
/// <param name="ShowNotes">A televisão mostra as notas da melodia com a voz por cima.</param>
/// <param name="ShowScore">A televisão mostra a nota durante a música.</param>
public sealed record ScoreState(long Take, UnscoredReason? Unscored, IReadOnlyList<LiveScore> Voices, SongMark? Record, Performance? Result, bool HasFailed, bool ShowNotes, bool ShowScore);

/// <param name="Singers">Posições, na lista de cantores, de quem canta neste microfone. Mais de um: a nota é deles juntos.</param>
/// <param name="Total">Nulo até haver voz bastante para uma nota.</param>
/// <param name="Line">A última linha da letra que terminou.</param>
public sealed record LiveScore(IReadOnlyList<int> Singers, double? Total, Criteria? Criteria, LineScore? Line, IReadOnlyList<ScoreIssue> Issues);

/// <summary>
/// Avalia quem está no palco: junta o que cada microfone mede com o ponto da música em que foi cantado,
/// refaz a nota enquanto a música anda e guarda o resultado. Corre fora das linhas do som e da análise da
/// voz: se ela se atrasar, atrasa o número na tela, nunca a música.
/// </summary>
public sealed class PerformanceJudge : LastingService, IPerformanceJudge
{
    private const int TickMs = 50;
    private const double ScoreEveryMs = 400;

    /// <summary>A conta nunca ocupa mais que um décimo de um núcleo, por mais lento que seja o computador.</summary>
    private const double RestPerWork = 10;

    /// <summary>Cada envio repete o final do anterior: a televisão pode perder alguns sem falhar a linha.</summary>
    private const double TraceMs = 600;

    /// <summary>Com o banco preso ou o disco cheio, as notas esperam na memória. Mais que isto já é uma noite inteira.</summary>
    private const double SaveAgainMs = 5000;
    private const int MostUnsaved = 60;

    private readonly RealtimeHub _hub;
    private readonly StageService _stage;
    private readonly MicrophoneService _microphones;
    private readonly MicrophoneBank _bank;
    private readonly SongPlayer _player;
    private readonly SongRepository _songs;
    private readonly PerformanceRepository _performances;
    private readonly ScoreboardRepository _scoreboard;
    private readonly SettingsStore _settings;
    private readonly IMonotonicClock _clock;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Lock _following = new();
    private readonly ConcurrentQueue<Evaluation> _closing = new();
    private Evaluation? _ended;
    private volatile Evaluation? _current;
    private volatile ScoreState? _state;
    private long _closedTake = -1;
    private double _saveAt;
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
        ScoreboardRepository scoreboard,
        SettingsStore settings,
        IMonotonicClock clock,
        ILogger<PerformanceJudge> log)
        : base(log)
    {
        _hub = hub;
        _stage = stage;
        _microphones = microphones;
        _bank = bank;
        _player = player;
        _songs = songs;
        _performances = performances;
        _scoreboard = scoreboard;
        _settings = settings;
        _clock = clock;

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
    public (long Take, IReadOnlyList<Lane> Lanes)? Melody
        => _current is { Voices.Count: > 0 } evaluation ? (evaluation.Take, [.. evaluation.Turns.SelectMany(t => t.Voices).Select(v => v.Lane)]) : null;

    public bool NeedsTurns(QueueItem item) => item.Song.Parts > 0 && _settings.Get<ScoringSettings>().Enabled && _microphones.MustShare(item);

    public Outcome Close(long take, double positionMs, bool hasEnded, bool wasPlayed, bool canGoOn)
    {
        lock (_following)
        {
            if (_current is not { } evaluation || evaluation.Take != take)
            {
                return Outcome.Nothing;
            }

            _closedTake = take;
            var isComplete = evaluation.ReachesEnd(positionMs, hasEnded);
            if (!isComplete && !wasPlayed && evaluation.First is null)
            {
                _current = null;
                evaluation.Leave();
                Show(null);
                return Outcome.Nothing;
            }

            evaluation.Close(_player.History(), _clock.NowMs, isComplete);
            if (isComplete && canGoOn && evaluation.Turn == 0)
            {
                // Continua sendo a atual até o segundo ser chamado, que a leva junto.
                return Outcome.NextTurn;
            }

            _current = null;
            _closing.Enqueue(evaluation);
            Wake();
            var sung = Sung(evaluation, _settings.Get<ScoringSettings>());
            return sung.Count == 0 ? Outcome.Nothing : sung.Any(t => t.Cards.Any(c => c.Total is not null)) ? Outcome.Score : Outcome.Explanation;
        }
    }

    protected override async Task RunAsync(CancellationToken stopping)
    {
        try
        {
            while (true)
            {
                if (_current is null && _ended is null && _closing.IsEmpty)
                {
                    await _wake.Reader.ReadAsync(stopping);
                }
                else
                {
                    await Task.Delay(TickMs, stopping);
                }

                try
                {
                    Step();
                }
                catch (Exception error)
                {
                    // A nota pode falhar; a festa, não.
                    Log.LogError(error, "Falha na avaliação");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerrando: o que já foi cantado até o fim não se perde.
            if (_current is { First: not null } unfinished)
            {
                _closing.Enqueue(unfinished);
            }

            while (NextToFinish() is { } evaluation)
            {
                if (!Finish(evaluation))
                {
                    Log.LogError("A nota de {Title} se perdeu: o programa fechou sem conseguir gravar", evaluation.Item.Song.Title);
                }

                _ended = null;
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
                    Conclude(evaluation.First, rules);
                    Trace(evaluation, rules);
                    Score(evaluation, rules);
                }
                catch (Exception error)
                {
                    evaluation.HasFailed = true;
                    Log.LogError(error, "A nota de {Title} parou de ser calculada", evaluation.Item.Song.Title);
                    ShowCurrent();
                }
            }
        }

        while (_clock.NowMs >= _saveAt && NextToFinish() is { } ended)
        {
            foreach (var turn in ended.Turns)
            {
                turn.Update(_microphones.DelayMs);
            }

            if (!ended.Turns.All(t => t.IsHeard(_clock.NowMs)))
            {
                break;
            }

            if (Finish(ended) || _closing.Count >= MostUnsaved)
            {
                _ended = null;
            }
            else
            {
                _saveAt = _clock.NowMs + SaveAgainMs;
            }
        }
    }

    /// <summary>
    /// A apresentação mais antiga por gravar, que continua sendo ela até ser solta. Sai da fila em vez de ser
    /// espiada nela: uma ConcurrentQueue em que alguém espiou para de limpar as casas, e as vozes de até 32
    /// apresentações já encerradas ficariam na memória.
    /// </summary>
    private Evaluation? NextToFinish()
    {
        if (_ended is null)
        {
            _closing.TryDequeue(out _ended);
        }

        return _ended;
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
                    if (abandoned.First is not null)
                    {
                        // O segundo não vai cantar, mas o primeiro cantou a música inteira.
                        _closing.Enqueue(abandoned);
                    }
                }

                return;
            }

            var before = _current;
            if (before?.Take != stage.Take)
            {
                // A do primeiro ainda espera o fim da voz dele; recomeçar a do segundo não a perde.
                var first = stage.Turn != 1 ? null : before is { IsComplete: true } ? before : before?.First;
                if (before != first)
                {
                    before?.Leave();
                }

                (_scoreAt, _scoredUntilMs, _tracedUntilMs) = (0, double.NaN, double.NaN);
                _current = Open(stage, item, first);
            }

            _current!.Turn = stage.Turn;
            if (_microphones.OnStage is { } plan && plan.Take == stage.Take && _current.Arrange(plan.Microphones, id => _bank[id], _player.PositionAt) || before != _current)
            {
                ShowCurrent();
            }
        }

        Wake();
    }

    private Evaluation Open(StageState stage, QueueItem item, Evaluation? first)
    {
        var media = _songs.Media(item.Song.Id);
        var offset = media?.LyricsOffsetMs ?? 0;
        Core.Music.Melody? melody = null;
        var lyrics = Lyrics.Empty;
        try
        {
            lyrics = _songs.LyricsData(item.Song.Id) is { } text ? Lyrics.FromJson(text).Shift(offset) : Lyrics.Empty;
            melody = _songs.Reference(item.Song.Id) is { Problem: null } reference ? Core.Music.Melody.FromJson(reference.Data).Shift(offset) : null;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // A música toca do mesmo jeito, só que sem nota.
            Log.LogError(error, "A referência de {Title} está danificada; ler a biblioteca de novo a refaz", item.Song.Title);
        }

        return new Evaluation(
            stage.Take,
            item,
            melody,
            lyrics,
            Tuning(item.Song.Id),
            // Quem já nasce tocando é, quase sempre, a mesma música recomeçada.
            stage.Phase == StagePhase.Announcing ? null : _clock.NowMs,
            first)
        {
            Record = first?.Record ?? _scoreboard.Marks(item.Song.Id, 1).FirstOrDefault(),
        };
    }

    /// <summary>As vozes que cantaram até o fim e podem ter nota. No duelo um de cada vez, a de quem desistiu fica de fora.</summary>
    private static List<Evaluation> Sung(Evaluation evaluation, ScoringSettings rules)
        => [.. evaluation.Turns.Where(t => t.IsComplete && t.Problem(rules) is null)];

    /// <summary>Fecha a nota de quem cantou primeiro, assim que chega o fim da voz. Se a regra mudar, ela muda junto.</summary>
    private void Conclude(Evaluation? first, ScoringSettings rules)
    {
        if (first is null || first.ClosedBy == rules || first.Problem(rules) is not null)
        {
            return;
        }

        first.Update(_microphones.DelayMs);
        if (first.IsHeard(_clock.NowMs))
        {
            first.Leave();
            first.Cards = Scorer.Score(first.Analyze(rules));
            first.ClosedBy = rules;
            ShowCurrent();
        }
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
        var analysis = evaluation.Analyze(rules);
        var drawn = analysis.Voices.Select((voice, i) =>
        {
            var alignment = evaluation.Cards.ElementAtOrDefault(i)?.AlignmentMs ?? 0;
            var until = voice.Track.UntilMs - alignment;
            return PerformanceViews.Points(VoiceTrace.Draw(voice, analysis.HeardWith(i)?.Track, alignment, evaluation.TuningCents, rules, until - TraceMs, until));
        });

        // Quem já cantou mantém o lugar na lista, calado.
        _hub.PublishLive(Topics.Voice, new { take = evaluation.Take, voices = (evaluation.First?.Voices ?? []).Select(_ => Array.Empty<double>()).Concat(drawn) });
    }

    /// <returns>Falso quando não deu para gravar agora, mas vale tentar de novo.</returns>
    private bool Finish(Evaluation evaluation)
    {
        foreach (var turn in evaluation.Turns)
        {
            turn.Leave();
        }

        try
        {
            var rules = _settings.Get<ScoringSettings>();
            var sung = Sung(evaluation, rules);
            var unscored = sung.Count > 0 ? null : evaluation.Problem(rules) ?? (UnscoredReason?)UnscoredReason.Interrupted;
            var voices = sung.SelectMany(t => t.Voices).ToList();
            var analysis = sung.Count == 0 ? null : sung[0].Analyze(rules) with
            {
                Voices = [.. sung.SelectMany(t => t.Analyze(rules).Voices)],
                TuningCents = Tuning(evaluation.Item.Song.Id),
                InTurns = sung.Count > 1,
            };
            var cards = analysis is null ? [] : Scorer.Score(analysis);
            var performance = _performances.Add(new PerformanceDraft
            {
                SongId = evaluation.Item.Song.Id,
                Mode = evaluation.Item.Mode,
                Duet = evaluation.Turn is null ? evaluation.Item.Duet : DuetKind.Turns,
                Singers = [.. evaluation.Item.Singers.Select((s, i) => (s.Participant.Id, voices.FindIndex(v => v.Singers.Contains(i)) is >= 0 and var voice ? voice : (int?)null))],
                Voices = cards,
                Combined = evaluation.Item.Mode == SingingMode.Duet && cards.Count == 2 ? Scorer.Combine(cards) : null,
                Unscored = unscored,
                Engine = Scorer.Version,
                CompetitionId = evaluation.Item.Competition?.Id,
                Analysis = analysis is null ? null : AnalysisFile.Write(analysis),
            });
            Log.LogInformation(
                "{Title}: {Result}",
                evaluation.Item.Song.Title,
                unscored is not null ? $"sem avaliação ({unscored})" : string.Join(" e ", cards.Select(c => c.Total is { } total ? $"{total:0.0}" : $"sem nota ({string.Join(", ", c.Issues)})")));
            ShowResult(new ScoreState(evaluation.Take, unscored, Live(voices, cards), evaluation.Record, performance, false, rules.ShowNotes, rules.ShowLiveScore));
            _hub.Notify(Topics.Score, "performance", performance);
            return true;
        }
        catch (Exception error)
        {
            Log.LogError(error, "A nota de {Title} não pôde ser fechada", evaluation.Item.Song.Title);
            if (_state is { HasFailed: false } state && state.Take == evaluation.Take)
            {
                ShowResult(state with { HasFailed = true });
            }

            return !DatabaseTrouble.IsPassing(error);
        }
    }

    private double Tuning(long songId) => _songs.Media(songId)?.TuningCents ?? 0;

    private void ShowCurrent()
    {
        if (_current is { } evaluation)
        {
            var rules = _settings.Get<ScoringSettings>();
            Show(new ScoreState(evaluation.Take, evaluation.Problem(rules), [.. evaluation.Turns.SelectMany(t => Live(t.Voices, t.Cards))], evaluation.Record, null, evaluation.HasFailed, rules.ShowNotes, rules.ShowLiveScore));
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

    private static List<LiveScore> Live(IReadOnlyList<EvaluatedVoice> voices, IReadOnlyList<ScoreCard> cards)
        => [.. voices.Select((voice, i) => cards.ElementAtOrDefault(i) is { } card
            ? new LiveScore(voice.Singers, card.Total, card.Total is null ? null : card.Criteria, card.Lines.Count > 0 ? card.Lines[^1] : null, card.Issues)
            : new LiveScore(voice.Singers, null, null, null, []))];

    private void Wake() => _wake.Writer.TryWrite(true);
}
