using KaraokePro.Core.Music;

namespace KaraokePro.Scoring;

/// <summary>Uma nota da melodia comparada com a voz.</summary>
internal sealed class JudgedNote(MelodyNote note)
{
    public MelodyNote Note => note;

    /// <summary>Quanto ela pesa: a duração, sem que uma nota longa valha por dez curtas. As douradas valem em dobro.</summary>
    public double Weight { get; } = Math.Clamp(note.DurationMs, 120, 1000) / 1000 * (note.Kind == NoteKind.Golden ? 2 : 1);

    public bool IsHeard { get; set; }

    /// <summary>A música não passou por aqui: não é falha de ninguém.</summary>
    public bool IsSkipped { get; set; }

    public double Sung { get; set; }

    public double Hit { get; set; }

    /// <summary>Quanto da nota teve voz por perto dela, de 0 a 1: longe da melodia, a voz não está cantando esta música.</summary>
    public double Followed { get; set; }

    /// <summary>Quão perto do tom a voz ficou enquanto havia voz, de 0 a 1.</summary>
    public double Nearness { get; set; }

    public double? Cents { get; set; }

    /// <summary>Quanto a altura passeou em volta da média numa nota longa, em centésimos; nulo nas curtas.</summary>
    public double? Wander { get; set; }

    public double? OnsetMs { get; set; }

    /// <summary>Acertar 60% da nota já é acertá-la: consoantes e respiração ficam com o resto.</summary>
    public double Accuracy => Math.Clamp((Hit - 0.15) / 0.45, 0, 1);

    /// <summary>Quanto a nota rendeu, para avaliar uma linha ou escolher entre duas partes.</summary>
    public double Credit
    {
        get
        {
            var presence = Math.Min(1, Sung / 0.8);
            return note.Kind == NoteKind.Rap ? presence : (0.55 * Accuracy) + (0.45 * Nearness * presence);
        }
    }

    public NoteScore ToScore() => new(note, IsHeard, Math.Round(Sung, 3), Math.Round(Hit, 3), Cents is { } c ? Math.Round(c, 1) : null, OnsetMs is { } o ? Math.Round(o) : null);
}

/// <summary>Compara a voz com cada nota da melodia.</summary>
internal sealed class NoteJudge(HeardVoice voice, ScoringSettings rules)
{
    /// <summary>Nota menor que isto é enfeite do arquivo, não algo que se cante.</summary>
    public const double ShortestMs = 60;

    private const double LongMs = 500;

    // A passagem de uma nota para a outra não pertence a nenhuma das duas.
    private const double LeadMs = 60;
    private const double TailMs = 30;

    /// <summary>Perto da troca, quem ainda está na nota vizinha está afinado, só que fora de hora: isso é assunto do ritmo.</summary>
    private const double NeighborMs = 120;

    // Tudo na medida da tolerância escolhida: o que ainda é a nota certa, e não a vizinha; onde a afinação
    // já não vale nada; e até onde ainda se reconhece a melodia.
    private const double HitReach = 2.2;
    private const double PitchReach = 4;
    private const double FollowReach = 5.5;

    /// <summary>Esta altura ainda é esta nota, e não a vizinha? No trecho falado, basta ter voz.</summary>
    public static bool IsHit(double pitch, MelodyNote note, ScoringSettings rules)
        => note.Kind == NoteKind.Rap || Math.Abs(100 * HeardVoice.Fold(pitch - note.Midi)) <= rules.PitchTolerance * HitReach;

    public JudgedNote Judge(MelodyNote note, MelodyNote? previous, MelodyNote? next)
    {
        var lead = Math.Min(LeadMs, note.DurationMs * 0.25);
        var tail = Math.Min(TailMs, note.DurationMs * 0.15);
        var (startMs, endMs) = (note.StartMs + lead, note.EndMs - tail);
        var (from, to) = (voice.IndexOf(startMs), voice.IndexOf(endMs));
        var judged = new JudgedNote(note) { IsHeard = to > from && voice.Presence(startMs, endMs) >= 0.5 };
        if (!judged.IsHeard)
        {
            return judged;
        }

        var (sung, hits) = (0, 0);
        double nearness = 0, followed = 0, sum = 0;
        for (var i = from; i < to; i++)
        {
            if (voice.Pitch(i) <= 0)
            {
                continue;
            }

            sung++;
            if (note.Kind == NoteKind.Rap)
            {
                followed++;
                continue;
            }

            var cents = Cents(i, note);
            sum += cents;
            hits += IsHit(voice.Perceived(i), note, rules) ? 1 : 0;
            var nearest = Math.Abs(cents);
            if (previous is { } p && voice.Time(i) < Math.Max(p.EndMs, note.StartMs) + NeighborMs && note.StartMs - p.EndMs < NeighborMs)
            {
                nearest = Math.Min(nearest, Math.Abs(Cents(i, p)));
            }

            if (next is { } n && voice.Time(i) > Math.Min(n.StartMs, note.EndMs) - NeighborMs && n.StartMs - note.EndMs < NeighborMs)
            {
                nearest = Math.Min(nearest, Math.Abs(Cents(i, n)));
            }

            nearness += Scorer.Fade(nearest, rules.PitchTolerance, rules.PitchTolerance * PitchReach);
            followed += Scorer.Fade(nearest, rules.PitchTolerance * 2, rules.PitchTolerance * FollowReach);
        }

        judged.Sung = sung / (double)(to - from);
        judged.Followed = followed / (to - from);
        if (sung > 0 && note.Kind != NoteKind.Rap)
        {
            judged.Hit = hits / (double)(to - from);
            judged.Nearness = nearness / sung;
            judged.Cents = sum / sung;
            judged.Wander = note.DurationMs >= LongMs && judged.Sung >= 0.5 ? Wander(from, to, note) : null;
        }

        return judged;
    }

    private double Cents(int index, MelodyNote note) => 100 * HeardVoice.Fold(voice.Perceived(index) - note.Midi);

    private double Wander(int from, int to, MelodyNote note)
    {
        var all = Enumerable.Range(from, to - from).Where(i => voice.Pitch(i) > 0).Select(i => Cents(i, note)).Order().ToList();
        var middle = all[all.Count / 2];
        return all.Average(c => Math.Abs(c - middle));
    }
}
