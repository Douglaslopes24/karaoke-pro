using KaraokePro.Core.Music;

namespace KaraokePro.Scoring;

/// <summary>
/// Confere o tempo do que foi cantado: a voz entrando depois de uma pausa, a troca de uma nota para outra e
/// o fim das frases. O que não dá para medir, como uma nota repetida sem respirar, não conta nem a favor nem contra.
/// </summary>
internal sealed class RhythmJudge(HeardVoice voice, ScoringSettings rules, double untilMs)
{
    /// <summary>A partir daqui a pausa é de verdade, e não só o intervalo entre duas sílabas.</summary>
    private const double RestMs = 300;

    /// <summary>Quem não para de cantar numa pausa destas não está seguindo a música.</summary>
    private const double LongRestMs = 500;

    private const double EarliestMs = 500;
    private const double LatestMs = 600;

    private readonly List<Stretch> _stretches = voice.Stretches(bridgeMs: 70, shortestMs: 45);

    public double Sum { get; private set; }

    public double Weight { get; private set; }

    /// <param name="notes">As notas de uma voz, em ordem, inclusive as livres.</param>
    public void Judge(IReadOnlyList<JudgedNote> notes)
    {
        for (var i = 0; i < notes.Count; i++)
        {
            var judged = notes[i];
            if (judged.Note.Kind == NoteKind.Freestyle || !judged.IsHeard || judged.Sung < 0.2)
            {
                continue;
            }

            var previous = i > 0 ? notes[i - 1] : null;
            var next = i + 1 < notes.Count ? notes[i + 1] : null;
            var rest = previous is null ? double.PositiveInfinity : judged.Note.StartMs - previous.Note.EndMs;
            if (rest >= RestMs)
            {
                JudgeEntrance(judged, rest);
            }
            else if (previous is { IsHeard: true, Sung: >= 0.2 } && IsPitched(previous.Note) && IsPitched(judged.Note))
            {
                judged.OnsetMs = Change(previous.Note, judged.Note);
                Add(judged.OnsetMs, 1);
            }

            var pause = next is null ? double.PositiveInfinity : next.Note.StartMs - judged.Note.EndMs;
            if (pause >= RestMs && judged.Note.EndMs + Math.Min(pause, LatestMs) <= untilMs)
            {
                JudgeEnding(judged.Note, pause);
            }
        }
    }

    private void JudgeEntrance(JudgedNote judged, double rest)
    {
        var note = judged.Note;
        if (note.StartMs + LatestMs > untilMs || voice.Presence(note.StartMs - 200, note.StartMs + 200) < 0.8)
        {
            return;
        }

        var last = Math.Min(note.EndMs, note.StartMs + LatestMs);
        Stretch? entrance = null;
        foreach (var stretch in _stretches)
        {
            if (stretch.EndMs > note.StartMs && stretch.StartMs < last
                && (entrance is not { } e || Math.Abs(stretch.StartMs - note.StartMs) < Math.Abs(e.StartMs - note.StartMs)))
            {
                entrance = stretch;
            }
        }

        if (entrance is { } found && found.StartMs >= note.StartMs - EarliestMs)
        {
            judged.OnsetMs = found.StartMs - note.StartMs;
            Add(judged.OnsetMs, 1);
        }
        else if (entrance is { } held && rest >= LongRestMs && held.StartMs <= note.StartMs - rest)
        {
            Weight += 1;
        }
    }

    /// <summary>Quando a voz trocou de uma nota para a outra, em relação ao que se esperava; nulo se não passou pelas duas.</summary>
    private double? Change(MelodyNote from, MelodyNote to)
    {
        if (Math.Abs(HeardVoice.Fold(to.Midi - from.Midi)) < 1)
        {
            return null;
        }

        var first = voice.IndexOf(Math.Max(from.StartMs, to.StartMs - 250));
        var last = voice.IndexOf(Math.Min(to.EndMs, to.StartMs + 350));
        var (old, @new) = (0, 0);
        var sides = new List<(double Ms, bool IsNew)>(last - first);
        for (var i = first; i < last; i++)
        {
            if (voice.Pitch(i) <= 0)
            {
                continue;
            }

            var (toOld, toNew) = (Math.Abs(HeardVoice.Fold(voice.Pitch(i) - from.Midi)), Math.Abs(HeardVoice.Fold(voice.Pitch(i) - to.Midi)));
            if (Math.Min(toOld, toNew) <= 1.5)
            {
                sides.Add((voice.Time(i), toNew < toOld));
                _ = toNew < toOld ? @new++ : old++;
            }
        }

        if (old < 4 || @new < 4)
        {
            return null;
        }

        // O corte que melhor separa quem ainda estava na nota antiga de quem já estava na nova.
        var (agreement, best, at) = (@new, @new, 0);
        for (var i = 0; i < sides.Count; i++)
        {
            agreement += sides[i].IsNew ? -1 : 1;
            if (agreement > best)
            {
                (best, at) = (agreement, i + 1);
            }
        }

        return best >= sides.Count * 0.8 && at > 0 && at < sides.Count ? ((sides[at - 1].Ms + sides[at].Ms) / 2) - to.StartMs : null;
    }

    /// <summary>Soltar a frase cedo demais pesa mais do que segurá-la: os arquivos costumam encurtar a última nota.</summary>
    private void JudgeEnding(MelodyNote note, double pause)
    {
        if (voice.Presence(note.EndMs - 200, note.EndMs + 200) < 0.8)
        {
            return;
        }

        Stretch? ending = null;
        foreach (var stretch in _stretches)
        {
            ending = stretch.EndMs > note.StartMs && stretch.StartMs < note.EndMs + 50 ? stretch : ending;
        }

        if (ending is { } found)
        {
            var late = Math.Min(found.EndMs - note.EndMs, pause);
            var slack = rules.RhythmTolerance * (late < 0 ? 2.0 : 4.0);
            Sum += 0.5 * Scorer.Fade(Math.Abs(late), slack, slack * 3);
            Weight += 0.5;
        }
    }

    private void Add(double? errorMs, double weight)
    {
        if (errorMs is { } error)
        {
            Sum += weight * Scorer.Fade(Math.Abs(error), rules.RhythmTolerance, rules.RhythmTolerance * 3);
            Weight += weight;
        }
    }

    private static bool IsPitched(MelodyNote note) => note.Kind is NoteKind.Normal or NoteKind.Golden;
}
