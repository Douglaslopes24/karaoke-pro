using KaraokePro.Core.Music;
using KaraokePro.Scoring;

namespace KaraokePro.Server.Performances;

/// <summary>Como as notas e a análise vão para as telas.</summary>
internal static class PerformanceViews
{
    /// <summary>Um ponto a cada 43 ms: numa tela cheia, a música inteira tem menos pontos que isso.</summary>
    private const int TraceEvery = 4;

    /// <summary>A melodia que cada microfone deve cantar.</summary>
    public static object Melody(long take, IReadOnlyList<Lane> lanes) => new
    {
        take,
        voices = lanes.Select(lane => lane.Passages
            .SelectMany(p => p.Notes.Select(n => (Note: n, IsAlternative: false)).Concat((p.Alternative ?? []).Select(n => (Note: n, IsAlternative: true))))
            .OrderBy(n => n.Note.StartMs)
            .Select(n => new { start = n.Note.StartMs, end = n.Note.EndMs, midi = n.Note.Midi, kind = n.Note.Kind, line = n.Note.Line, alternative = n.IsAlternative })),
    };

    /// <summary>A comparação completa entre a voz e a melodia.</summary>
    public static object Analysis(Analysis analysis, IReadOnlyList<ScoreCard> cards, int engine) => new
    {
        engine = new { stored = engine, current = Scorer.Version },
        pitchTolerance = analysis.Rules.PitchTolerance,
        rhythmTolerance = analysis.Rules.RhythmTolerance,
        tuningCents = analysis.TuningCents,
        voices = analysis.Voices.Zip(cards).Select((sung, i) => (Voice: sung.First, Card: sung.Second, Other: analysis.HeardWith(i)?.Track)).Select(v => new
        {
            alignmentMs = v.Card.AlignmentMs,
            isDelayMeasured = v.Voice.IsDelayMeasured,
            notes = v.Card.Notes.Select(n => new
            {
                start = n.Note.StartMs,
                end = n.Note.EndMs,
                midi = n.Note.Midi,
                kind = n.Note.Kind,
                line = n.Note.Line,
                text = n.Note.Text,
                heard = n.IsHeard,
                sung = n.Sung,
                hit = n.Hit,
                cents = n.Cents,
                onsetMs = n.OnsetMs,
            }),
            lines = v.Card.Lines.Select(l => new { line = l.Line, start = l.StartMs, end = l.EndMs, score = l.Score, text = analysis.Verses.ElementAtOrDefault(l.Line) ?? "" }),
            trace = Points(VoiceTrace.Draw(v.Voice, v.Other, v.Card.AlignmentMs, analysis.TuningCents, analysis.Rules, 0, double.PositiveInfinity, TraceEvery)),
        }),
    };

    /// <summary>Uma lista só de números, de três em três: tempo, altura e se está na nota certa.</summary>
    public static double[] Points(IReadOnlyList<TracePoint> points)
        => [.. points.SelectMany(p => new[] { Math.Round(p.SongMs), Math.Round(p.Note, 2), p.IsHit ? 1 : 0 })];
}
