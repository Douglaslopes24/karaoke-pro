namespace KaraokePro.Audio.Voice;

/// <param name="Note">Altura média, em semitons (MIDI).</param>
/// <param name="WobbleCents">Quanto a altura passeou, em centésimos de semitom. O vibrato, que é regular, não conta.</param>
public readonly record struct SungNote(double StartMs, double EndMs, double Note, double WobbleCents);

/// <summary>Junta os quadros da voz em notas: quando começaram, quando acabaram, em que altura e com que firmeza.</summary>
public sealed class NoteTracker
{
    // Uma nota nova precisa durar isto para não ser um enfeite; uma pausa, para não ser uma consoante.
    private const int MinimumFrames = 5;
    private const int LongestGap = 8;
    private const int DepartureFrames = 7;
    private const double SameNote = 0.8;

    // Um ciclo de vibrato: a média sobre ele cancela a oscilação e deixa só o passeio.
    private const int VibratoFrames = 17;
    private const int CenterFrames = 47;

    private readonly List<VoiceFrame> _note = [];
    private readonly List<VoiceFrame> _departing = [];
    private int _silent;

    /// <summary>A nota em curso; nula entre uma e outra.</summary>
    public SungNote? Current => _note.Count >= MinimumFrames ? Describe() : null;

    /// <returns>A nota que acabou com este quadro, se alguma acabou.</returns>
    public SungNote? Add(VoiceFrame frame)
    {
        if (!frame.HasNote)
        {
            return ++_silent > LongestGap || (frame.Flags & VoiceFlags.AfterBreak) != 0 ? Finish() : null;
        }

        _silent = 0;
        if (_note.Count == 0 || Math.Abs(frame.Note - Center()) <= SameNote)
        {
            _departing.Clear();
            _note.Add(frame);
            return null;
        }

        // Fora da nota: pode ser o começo de outra ou só um erro de um instante.
        if (_departing.Count > 0 && Math.Abs(frame.Note - _departing[^1].Note) > SameNote)
        {
            _departing.Clear();
        }

        _departing.Add(frame);
        if (_departing.Count < DepartureFrames)
        {
            return null;
        }

        var next = _departing.ToArray();
        var finished = Finish();
        _note.AddRange(next);
        return finished;
    }

    public SungNote? Finish()
    {
        var finished = Current;
        _note.Clear();
        _departing.Clear();
        return finished;
    }

    private double Center()
    {
        var recent = Math.Min(CenterFrames, _note.Count);
        var sum = 0.0;
        for (var i = _note.Count - recent; i < _note.Count; i++)
        {
            sum += _note[i].Note;
        }

        return sum / recent;
    }

    private SungNote Describe()
    {
        var note = _note.Average(f => f.Note);
        return new SungNote(_note[0].TimeMs, _note[^1].TimeMs + VoiceFrame.StepMs, note, Wobble());
    }

    private double Wobble()
    {
        var spans = _note.Count - VibratoFrames + 1;
        if (spans < 2)
        {
            return 0;
        }

        double window = _note.Take(VibratoFrames).Sum(f => f.Note), sum = 0, squares = 0;
        for (var i = 0; i < spans; i++)
        {
            var mean = window / VibratoFrames;
            (sum, squares) = (sum + mean, squares + (mean * mean));
            if (i + 1 < spans)
            {
                window += _note[i + VibratoFrames].Note - _note[i].Note;
            }
        }

        return 100 * Math.Sqrt(Math.Max(0, (squares / spans) - (sum / spans * (sum / spans))));
    }
}
