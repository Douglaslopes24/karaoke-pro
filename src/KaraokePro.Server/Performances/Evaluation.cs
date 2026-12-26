using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Music;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Scoring;

namespace KaraokePro.Server.Performances;

/// <summary>Um microfone que está sendo avaliado.</summary>
/// <param name="Singers">Posições, na lista de cantores, de quem canta nele.</param>
internal sealed record EvaluatedVoice(string MicrophoneId, Microphone? Microphone, IReadOnlyList<int> Singers, Lane Lane, VoiceRecorder Recorder)
{
    public bool IsDelayMeasured { get; set; }
}

/// <summary>
/// Uma apresentação do anúncio ao resultado: o que cada microfone deveria ouvir e o que ouviu. No duelo um de
/// cada vez há uma para cada pessoa, e a da segunda traz a da primeira.
/// </summary>
internal sealed class Evaluation(long take, QueueItem item, Melody? melody, Lyrics lyrics, double tuningCents, double? restartedAtMs, Evaluation? first)
{
    /// <summary>Depois da última nota, o que ainda pode chegar dela com um microfone Bluetooth sem o atraso medido.</summary>
    private const double TailMs = 600;

    /// <summary>A voz sai analisada algumas dezenas de milissegundos depois de captada.</summary>
    private const double AnalysisMs = 40;

    /// <summary>Um microfone que parou de ouvir não segura o resultado dos outros.</summary>
    private const double PatienceMs = 1500;

    /// <summary>Mas o som que já foi captado e espera a análise, num computador ocupado, vale a espera.</summary>
    private const double BacklogPatienceMs = 8000;

    private readonly IReadOnlyList<string> _verses = [.. lyrics.Lines.Select(l => l.Text)];
    private IReadOnlyList<string?>? _plan;
    private double _closedAtMs;

    public long Take => take;

    public QueueItem Item => item;

    /// <summary>A posição de quem canta nesta vez; nulo quando todos cantam juntos.</summary>
    public int? Turn { get; set; }

    /// <summary>A de quem já cantou, quando se canta um de cada vez.</summary>
    public Evaluation? First => first;

    /// <summary>As que formam a apresentação, na ordem dos cantores; quase sempre só esta.</summary>
    public IReadOnlyList<Evaluation> Turns => first is null ? [this] : [first, this];

    public double TuningCents { get; set; } = tuningCents;

    public bool HasReference => melody is not null;

    public IReadOnlyList<EvaluatedVoice> Voices { get; private set; } = [];

    /// <summary>O último resultado parcial, um por voz.</summary>
    public IReadOnlyList<ScoreCard> Cards { get; set; } = [];

    /// <summary>Cantaram até a última nota.</summary>
    public bool IsComplete { get; private set; }

    /// <summary>A conta falhou no meio da música. Ela só é tentada de novo no fim.</summary>
    public bool HasFailed { get; set; }

    /// <summary>As regras com que a nota de quem cantou primeiro foi fechada.</summary>
    public ScoringSettings? ClosedBy { get; set; }

    /// <summary>A maior nota da casa nesta música, antes desta apresentação.</summary>
    public SongMark? Record { get; init; }

    /// <summary>Até que ponto da música alguém já foi ouvido.</summary>
    public double UntilMs => Voices.Count == 0 ? double.NegativeInfinity : Voices.Max(v => v.Recorder.Heard.UntilMs);

    /// <summary>Quando acaba a última nota que vale pontos.</summary>
    public double EndMs => Voices.Count == 0 ? double.PositiveInfinity : Voices.Max(v => v.Lane.EndMs);

    /// <summary>
    /// Cantaram até a última nota? Uma música que acaba bem antes dela está cortada, e ninguém perde pontos
    /// pelo que não teve como cantar.
    /// </summary>
    /// <param name="hasEnded">Tocou até o fim; se não, parou em <paramref name="positionMs"/>.</param>
    public bool ReachesEnd(double positionMs, bool hasEnded)
        => Voices.Count == 0 ? hasEnded : positionMs >= EndMs - (hasEnded ? Melody.MostBeyondMs : 0);

    /// <summary>Por que não haverá nota; nulo quando dá para avaliar.</summary>
    public UnscoredReason? Problem(ScoringSettings rules) => !rules.Enabled ? UnscoredReason.Disabled
        : melody is null ? UnscoredReason.NoReference
        : Voices.Count == 0 ? UnscoredReason.NoMicrophone
        : null;

    /// <summary>Distribui a melodia entre os microfones escolhidos e passa a ouvi-los.</summary>
    /// <param name="plan">Um microfone por cantor; nulo para quem ficou sem.</param>
    /// <returns>Se mudou alguma coisa.</returns>
    public bool Arrange(IReadOnlyList<string?> plan, Func<string, Microphone?> find, Func<double, SongPosition> positionAt)
    {
        if (_plan is not null && _plan.SequenceEqual(plan))
        {
            return false;
        }

        Leave();
        Cards = [];
        _plan = plan;
        var microphones = plan.OfType<string>().Distinct().ToList();
        var lanes = melody is null || microphones.Count == 0 ? [] : Casting.Assign(melody, lyrics, item.Mode, item.Duet, microphones.Count);
        Voices = [.. lanes.Zip(microphones, (lane, id) => new EvaluatedVoice(
            id,
            find(id),
            [.. Enumerable.Range(0, Math.Min(plan.Count, item.Singers.Count)).Where(i => plan[i] == id)],
            lane,
            new VoiceRecorder(lane, positionAt, restartedAtMs)))];
        foreach (var voice in Voices)
        {
            voice.Microphone?.FrameReady += voice.Recorder.Hear;
        }

        return true;
    }

    /// <summary>Traz o que os microfones ouviram desde a última vez.</summary>
    public void Update(Func<string, double?> delayOf)
    {
        foreach (var voice in Voices)
        {
            var delay = delayOf(voice.MicrophoneId);
            voice.IsDelayMeasured = delay is not null;
            voice.Recorder.DelayMs = delay ?? 0;
            voice.Recorder.Update();
        }
    }

    /// <summary>A música saiu do palco. O que já soou continua valendo para a voz que ainda está a caminho.</summary>
    public void Close(PositionTrack history, double nowMs, bool isComplete)
    {
        IsComplete = isComplete;
        _closedAtMs = nowMs;
        foreach (var voice in Voices)
        {
            voice.Recorder.Close(history);
        }
    }

    /// <summary>Já chegou tudo o que podia chegar das vozes?</summary>
    public bool IsHeard(double nowMs) => Voices.All(v =>
        v.Microphone is not { } microphone
        || v.Recorder.Heard.UntilMs > v.Lane.EndMs + TailMs
        || microphone.AnalyzedUntilMs > _closedAtMs + v.Recorder.DelayMs + AnalysisMs
        || nowMs > _closedAtMs + (microphone.WaitingBlocks > 0 ? BacklogPatienceMs : PatienceMs));

    /// <summary>Para de ouvir os microfones.</summary>
    public void Leave()
    {
        foreach (var voice in Voices)
        {
            voice.Microphone?.FrameReady -= voice.Recorder.Hear;
        }
    }

    public Analysis Analyze(ScoringSettings rules)
        => new([.. Voices.Select(v => new AnalyzedVoice(v.Lane, v.Recorder.Heard, v.IsDelayMeasured))], TuningCents, rules) { Verses = _verses };
}
