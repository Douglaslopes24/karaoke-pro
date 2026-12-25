using KaraokePro.Core.Music;
using KaraokePro.Core.Performances;

namespace KaraokePro.Scoring;

/// <summary>
/// A pontuação. É uma função só, sem estado e sem sorteio: as mesmas medidas, a mesma melodia e as mesmas
/// regras dão sempre a mesma nota. Durante a música ela é refeita com o que já passou.
/// </summary>
public static class Scorer
{
    /// <summary>Muda junto com a conta: uma nota só pode ser conferida pela conta que a deu.</summary>
    public const int Version = 1;

    /// <summary>Quem segue pelo menos isto da melodia não perde nota pelo que deixou passar.</summary>
    private const double EnoughCoverage = 0.8;

    /// <param name="untilMs">Até que ponto da música avaliar. Sem limite, vale a música inteira.</param>
    /// <returns>Um resultado por voz, na mesma ordem.</returns>
    public static IReadOnlyList<ScoreCard> Score(Analysis analysis, double untilMs = double.PositiveInfinity)
        => [.. analysis.Voices.Select((voice, i) => Score(analysis, voice, analysis.Voices.Count == 2 ? analysis.Voices[1 - i] : null, untilMs))];

    /// <summary>A nota de um dueto: a média das duas, na proporção da melodia que coube a cada uma.</summary>
    public static double? Combine(IReadOnlyList<ScoreCard> cards)
        => cards.Count > 0 && cards.All(c => c.Total is not null) ? Math.Round(cards.Sum(c => c.Total!.Value * c.Weight) / cards.Sum(c => c.Weight), 1) : null;

    /// <summary>1 até <paramref name="full"/>, caindo por igual até 0 em <paramref name="zero"/>.</summary>
    internal static double Fade(double value, double full, double zero) => Math.Clamp((zero - value) / (zero - full), 0, 1);

    private static ScoreCard Score(Analysis analysis, AnalyzedVoice voice, AnalyzedVoice? other, double untilMs)
    {
        var samples = voice.Track.Samples;
        var isOther = other is null ? null : Bleed.Find(samples, other.Track.Samples);
        var alignment = Alignment.Find(voice.Lane, samples, isOther, analysis.TuningCents, voice.IsDelayMeasured);
        using var heard = new HeardVoice(samples, isOther, alignment, analysis.TuningCents);
        var limit = untilMs - alignment;
        var judge = new NoteJudge(heard, analysis.Rules);
        var all = voice.Lane.Passages.SelectMany(p => Choose(p, judge, limit)).ToList();
        MarkSkipped(all, samples, alignment);

        var rhythm = new RhythmJudge(heard, analysis.Rules, limit);
        rhythm.Judge(all);

        var scored = all.Where(n => n.Note.Kind != NoteKind.Freestyle).ToList();
        var notes = scored.Where(n => n.IsHeard).ToList();
        var pitched = notes.Where(n => n.Note.Kind != NoteKind.Rap).ToList();
        var coverage = Mean(notes, n => n.Weight, n => Math.Min(1, n.Followed / 0.85));
        var criteria = new Criteria(
            100 * Mean(pitched, n => n.Weight * n.Sung, n => n.Nearness),
            100 * Mean(pitched, n => n.Weight, n => n.Accuracy),
            rhythm.Weight >= 4 ? 100 * rhythm.Sum / rhythm.Weight : null,
            100 * Continuity(heard, notes));
        var (issues, confidence) = Examine(scored, samples);
        return new ScoreCard
        {
            Total = confidence == Confidence.Unreliable ? null : Math.Round(Math.Min(1, coverage / EnoughCoverage) * Weigh(criteria, analysis.Rules), 1),
            Criteria = new Criteria(Math.Round(criteria.Pitch, 1), Math.Round(criteria.Accuracy, 1), criteria.Rhythm is { } r ? Math.Round(r, 1) : null, Math.Round(criteria.Continuity, 1)),
            Coverage = Math.Round(coverage, 3),
            Confidence = confidence,
            Issues = issues,
            Notes = [.. scored.Select(n => n.ToScore())],
            Lines = Lines(scored),
            AlignmentMs = alignment,
            Weight = Math.Round(notes.Sum(n => n.Weight), 3),
        };
    }

    /// <summary>As notas de um trecho; havendo duas partes possíveis, as da que foi melhor cantada.</summary>
    private static List<JudgedNote> Choose(Passage passage, NoteJudge judge, double limitMs)
    {
        var first = Judge(passage.Notes, judge, limitMs);
        var second = Judge(passage.Alternative ?? [], judge, limitMs);
        return Merit(second) > Merit(first) ? second : first;

        static double Merit(List<JudgedNote> notes) => Mean(notes.Where(n => n.IsHeard && n.Note.Kind != NoteKind.Freestyle), n => n.Weight, n => n.Credit);
    }

    private static List<JudgedNote> Judge(IReadOnlyList<MelodyNote> notes, NoteJudge judge, double limitMs)
    {
        var judged = new List<JudgedNote>(notes.Count);
        for (var i = 0; i < notes.Count && notes[i].EndMs <= limitMs; i++)
        {
            if (notes[i].DurationMs >= NoteJudge.ShortestMs)
            {
                judged.Add(judge.Judge(notes[i], Neighbor(notes, i - 1), Neighbor(notes, i + 1)));
            }
        }

        return judged;
    }

    private static MelodyNote? Neighbor(IReadOnlyList<MelodyNote> notes, int index)
        => index >= 0 && index < notes.Count && notes[index].Kind is NoteKind.Normal or NoteKind.Golden ? notes[index] : null;

    private static double Continuity(HeardVoice voice, List<JudgedNote> notes)
    {
        // Uma consoante ou uma respiração rápida não quebra a frase.
        var stretches = voice.Stretches(bridgeMs: 160, shortestMs: 45);
        var next = 0;
        double Covered(MelodyNote note)
        {
            while (next < stretches.Count && stretches[next].EndMs <= note.StartMs)
            {
                next++;
            }

            var covered = 0.0;
            for (var i = next; i < stretches.Count && stretches[i].StartMs < note.EndMs; i++)
            {
                covered += Math.Min(stretches[i].EndMs, note.EndMs) - Math.Max(stretches[i].StartMs, note.StartMs);
            }

            return covered / note.DurationMs;
        }

        var phrases = Math.Min(1, Mean(notes, n => n.Weight, n => Covered(n.Note)) / 0.92);
        var held = notes.Where(n => n.Wander is not null).ToList();
        return held.Count < 2 ? phrases : (0.7 * phrases) + (0.3 * Mean(held, n => n.Weight, n => Fade(n.Wander!.Value, 20, 90)));
    }

    private static double Weigh(Criteria criteria, ScoringSettings rules)
    {
        var rhythm = criteria.Rhythm is null ? 0 : rules.RhythmWeight;
        var weights = rules.PitchWeight + rules.AccuracyWeight + rhythm + rules.ContinuityWeight;
        return weights == 0 ? 0 : ((criteria.Pitch * rules.PitchWeight) + (criteria.Accuracy * rules.AccuracyWeight)
            + ((criteria.Rhythm ?? 0) * rhythm) + (criteria.Continuity * rules.ContinuityWeight)) / weights;
    }

    private static List<LineScore> Lines(List<JudgedNote> notes)
        => [.. notes.GroupBy(n => n.Note.Line).Where(g => g.Any(n => n.IsHeard)).Select(g => new LineScore(
            g.Key,
            g.Min(n => n.Note.StartMs),
            g.Max(n => n.Note.EndMs),
            Math.Round(100 * Mean(g.Where(n => n.IsHeard), n => n.Weight, n => n.Credit), 1)))];

    /// <summary>Separa o que a música pulou do que o microfone deixou de mandar.</summary>
    private static void MarkSkipped(List<JudgedNote> notes, ReadOnlySpan<VoiceSample> samples, double alignmentMs)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            if ((samples[i].Flags & SampleFlags.AfterSkip) != 0)
            {
                var (from, to) = ((i > 0 ? samples[i - 1].SongMs : double.NegativeInfinity) - alignmentMs, samples[i].SongMs - alignmentMs);
                foreach (var note in notes.Where(n => !n.IsHeard && n.Note.EndMs > from && n.Note.StartMs < to))
                {
                    note.IsSkipped = true;
                }
            }
        }
    }

    /// <summary>A captura permite uma nota honesta?</summary>
    private static (IReadOnlyList<ScoreIssue> Issues, Confidence Confidence) Examine(List<JudgedNote> notes, ReadOnlySpan<VoiceSample> samples)
    {
        var issues = new List<ScoreIssue>();
        var confidence = Confidence.Reliable;
        void Check(ScoreIssue issue, double share, double remark, double refuse)
        {
            if (share > remark)
            {
                issues.Add(issue);
                confidence = (Confidence)Math.Max((int)confidence, (int)(share > refuse ? Confidence.Unreliable : Confidence.Flagged));
            }
        }

        var weight = Math.Max(1e-9, notes.Sum(n => n.Weight));
        Check(ScoreIssue.MissingSound, notes.Where(n => !n.IsHeard && !n.IsSkipped).Sum(n => n.Weight) / weight, 0.02, 0.1);
        Check(ScoreIssue.SongSkipped, notes.Where(n => n.IsSkipped).Sum(n => n.Weight) / weight, 0, 0.1);

        var (voiced, clipped, returns) = (0, 0, 0);
        foreach (var sample in samples)
        {
            voiced += sample.HasNote ? 1 : 0;
            clipped += sample.HasNote && (sample.Flags & SampleFlags.Clipped) != 0 ? 1 : 0;
            returns += (sample.Flags & SampleFlags.AfterReturn) != 0 ? 1 : 0;
        }

        Check(ScoreIssue.SongRepeated, returns, 0, double.PositiveInfinity);
        Check(ScoreIssue.Distorted, clipped / (double)Math.Max(1, voiced), 0.1, 0.3);

        // Sem isto, três notas certas dariam uma nota alta, e uma tosse daria alguma.
        var sung = notes.Where(n => n.Sung >= 0.3).ToList();
        if (sung.Count < Math.Min(8, notes.Count(n => n.IsHeard) / 2.0) || sung.Sum(n => n.Note.DurationMs * n.Sung) < 2500)
        {
            issues.Insert(0, ScoreIssue.TooLittleVoice);
            confidence = Confidence.Unreliable;
        }

        return (issues, confidence);
    }

    private static double Mean(IEnumerable<JudgedNote> notes, Func<JudgedNote, double> weight, Func<JudgedNote, double> value)
    {
        var (sum, total) = (0.0, 0.0);
        foreach (var note in notes)
        {
            var w = weight(note);
            sum += w * value(note);
            total += w;
        }

        return total > 0 ? sum / total : 0;
    }
}
