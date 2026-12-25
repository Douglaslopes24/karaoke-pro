using KaraokePro.Audio.Voice;

namespace KaraokePro.Audio.Tests;

/// <summary>Uma nota cantada, em milissegundos e semitons (MIDI).</summary>
internal readonly record struct Sung(double StartMs, double EndMs, double Note);

/// <summary>
/// Uma voz sintética: harmônicos moldados pela vogal "a", com vibrato. O som de qualquer instante sai
/// de uma conta fechada, então um microfone simulado pode ouvi-la na frequência e no atraso que quiser.
/// </summary>
internal sealed class SungVoice(params Sung[] notes)
{
    private static readonly (double Hertz, double Width, double Gain)[] Formants = [(700, 130, 1), (1220, 150, 0.5), (2600, 220, 0.25)];

    public double Level { get; init; } = 0.25;

    public double VibratoCents { get; init; } = 30;

    public double VibratoHertz { get; init; } = 5.5;

    public IReadOnlyList<Sung> Notes => notes;

    /// <summary>Uma escala: notas seguidas com uma pausa curta entre elas.</summary>
    public static SungVoice Scale(double startMs, double noteMs, double restMs, params double[] midi)
        => new([.. midi.Select((note, i) => new Sung(startMs + (i * (noteMs + restMs)), startMs + (i * (noteMs + restMs)) + noteMs, note))]);

    public double At(double timeMs)
    {
        foreach (var note in notes)
        {
            if (timeMs >= note.StartMs && timeMs < note.EndMs)
            {
                return Level * At(note, timeMs);
            }
        }

        return 0;
    }

    /// <summary>A nota que se cantava num instante; nula em silêncio.</summary>
    public double? NoteAt(double timeMs, double marginMs = 0)
    {
        foreach (var note in notes)
        {
            if (timeMs >= note.StartMs + marginMs && timeMs < note.EndMs - marginMs)
            {
                return note.Note + (VibratoCents / 100 * Math.Sin(Math.Tau * VibratoHertz * (timeMs - note.StartMs) / 1000));
            }
        }

        return null;
    }

    private double At(Sung note, double timeMs)
    {
        var t = (timeMs - note.StartMs) / 1000;
        var hertz = Voice.Notes.ToHertz(note.Note);

        // Com vibrato pequeno, a fase é a integral da frequência: hertz × (1 + d × sen(wt)).
        var depth = VibratoCents / 1200 * Math.Log(2);
        var w = Math.Tau * VibratoHertz;
        var phase = Math.Tau * hertz * (t + (depth / w * (1 - Math.Cos(w * t))));
        var edge = Math.Min(1, Math.Min(timeMs - note.StartMs, note.EndMs - timeMs) / 25);
        var sum = 0.0;
        for (var h = 1; h * hertz < 5000; h++)
        {
            sum += Vowel(h * hertz) / Math.Sqrt(h) * Math.Sin(h * phase);
        }

        return edge * sum * 0.55;
    }

    private static double Vowel(double hertz) => 0.12 + Formants.Sum(f => f.Gain / (1 + Math.Pow((hertz - f.Hertz) / f.Width, 2)));
}
