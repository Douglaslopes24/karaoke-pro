using KaraokePro.Core.Music;

namespace KaraokePro.Scoring;

/// <summary>Um ponto da linha que a voz desenha sobre a melodia.</summary>
/// <param name="Note">Altura percebida, em semitons, na oitava da melodia: quem canta uma oitava abaixo aparece no lugar certo.</param>
/// <param name="IsHit">Está na nota certa, pela mesma régua da pontuação.</param>
public readonly record struct TracePoint(double SongMs, double Note, bool IsHit);

/// <summary>O que a voz fez, para mostrar ao lado do que se esperava dela.</summary>
public static class VoiceTrace
{
    /// <summary>De cada lado do trecho pedido, para o vibrato das pontas ser ouvido inteiro.</summary>
    private const double MarginMs = 100;

    /// <param name="other">A voz do outro microfone, para não desenhar em um o que veio do outro.</param>
    /// <param name="alignmentMs">O atraso constante já encontrado nesta voz.</param>
    /// <param name="every">Quantas medidas viram um ponto.</param>
    public static IReadOnlyList<TracePoint> Draw(AnalyzedVoice voice, VoiceTrack? other, double alignmentMs, double tuningCents, ScoringSettings rules, double fromMs, double toMs, int every = 1)
    {
        var (from, to) = (fromMs + alignmentMs, toMs + alignmentMs);
        var samples = Slice(voice.Track, from, to);
        using var heard = new HeardVoice(samples, other is null ? null : Bleed.Find(samples, Slice(other, from, to)), alignmentMs, tuningCents);
        var notes = voice.Lane.Passages
            .SelectMany(p => p.Notes.Concat(p.Alternative ?? []))
            .Where(n => n.EndMs > fromMs - 5000 && n.StartMs < toMs + 5000)
            .OrderBy(n => n.StartMs)
            .ToList();
        var points = new List<TracePoint>();
        var first = 0;
        for (var i = 0; i < heard.Count; i += every)
        {
            var ms = heard.Time(i);
            if (heard.Pitch(i) <= 0 || ms < fromMs || ms > toMs)
            {
                continue;
            }

            while (first < notes.Count && notes[first].EndMs < ms - 5000)
            {
                first++;
            }

            var pitch = heard.Perceived(i);
            var note = Closest(notes, first, ms, pitch);
            points.Add(note is not { } n ? new TracePoint(ms, pitch, false)
                : new TracePoint(ms, n.Midi + HeardVoice.Fold(pitch - n.Midi), Distance(n, ms) == 0 && NoteJudge.IsHit(pitch, n, rules)));
        }

        return points;
    }

    /// <summary>A nota que está soando; entre duas, a mais próxima no tempo. Se duas partes soam juntas, a mais parecida com a voz.</summary>
    private static MelodyNote? Closest(List<MelodyNote> notes, int first, double ms, double pitch)
    {
        MelodyNote? best = null;
        var (nearest, difference) = (double.PositiveInfinity, double.PositiveInfinity);
        for (var i = first; i < notes.Count && notes[i].StartMs - ms < Math.Min(nearest, 5000) + 1; i++)
        {
            var (time, tone) = (Distance(notes[i], ms), Math.Abs(HeardVoice.Fold(pitch - notes[i].Midi)));
            if (time < nearest || (time == nearest && tone < difference))
            {
                (best, nearest, difference) = (notes[i], time, tone);
            }
        }

        return best;
    }

    private static double Distance(MelodyNote note, double ms) => Math.Max(0, Math.Max(note.StartMs - ms, ms - note.EndMs));

    private static ReadOnlySpan<VoiceSample> Slice(VoiceTrack track, double fromMs, double toMs) => track.Samples[track.IndexOf(fromMs - MarginMs)..track.IndexOf(toMs + MarginMs)];
}
