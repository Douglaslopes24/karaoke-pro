namespace KaraokePro.Scoring;

[Flags]
public enum SampleFlags : byte
{
    None = 0,

    /// <summary>Alguém está cantando ou falando neste microfone.</summary>
    Voice = 1,

    /// <summary>A entrada estourou, ou a microfonia soava junto: não se ouve só a voz.</summary>
    Clipped = 2,

    /// <summary>Antes desta medida faltou áudio.</summary>
    AfterBreak = 4,

    /// <summary>O que o microfone ouvia era a música das caixas.</summary>
    Music = 8,

    /// <summary>A música saltou até aqui: o que ficou para trás não tocou.</summary>
    AfterSkip = 16,

    /// <summary>A música voltou até aqui: daqui em diante é a segunda vez.</summary>
    AfterReturn = 32,
}

/// <summary>
/// O que a voz fazia num ponto da música. Já nasce arredondada para a forma em que é gravada: refazer
/// a conta a partir do que foi guardado dá exatamente a mesma nota.
/// </summary>
public readonly record struct VoiceSample
{
    private const double LoudestDb = 0;
    private const double QuietestDb = -127.5;

    /// <param name="songMs">Ponto da música que se ouvia quando a voz foi captada.</param>
    /// <param name="note">Altura em semitons (MIDI); zero se não há nota.</param>
    /// <param name="clarity">Certeza sobre a nota, de 0 a 1.</param>
    public VoiceSample(double songMs, double levelDb, double note, double clarity, SampleFlags flags)
    {
        Tenths = (int)Math.Round(songMs * 10);
        Cents = note > 0 ? (ushort)Math.Clamp(Math.Round(note * 100), 1, 12_700) : (ushort)0;
        HalfDb = (byte)Math.Round(-2 * Math.Clamp(levelDb, QuietestDb, LoudestDb));
        Certainty = (byte)Math.Round(255 * Math.Clamp(clarity, 0, 1));
        Flags = flags;
    }

    internal VoiceSample(int tenths, ushort cents, byte halfDb, byte certainty, SampleFlags flags)
        => (Tenths, Cents, HalfDb, Certainty, Flags) = (tenths, cents, halfDb, certainty, flags);

    /// <summary>Tempo normal entre uma medida e a seguinte.</summary>
    public const double StepMs = 256 * 1000.0 / 24_000;

    public SampleFlags Flags { get; init; }

    public double SongMs => Tenths / 10.0;

    public double Note => Cents / 100.0;

    public double LevelDb => HalfDb / -2.0;

    public double Clarity => Certainty / 255.0;

    public bool HasNote => Cents > 0;

    internal int Tenths { get; }

    internal ushort Cents { get; }

    internal byte HalfDb { get; }

    internal byte Certainty { get; }
}

/// <summary>Tudo o que um microfone ouviu numa apresentação, na ordem da música.</summary>
public sealed class VoiceTrack
{
    private VoiceSample[] _samples = new VoiceSample[4096];

    public int Count { get; private set; }

    public Span<VoiceSample> Samples => _samples.AsSpan(0, Count);

    /// <summary>Até que ponto da música já se ouviu.</summary>
    public double UntilMs => Count > 0 ? _samples[Count - 1].SongMs : double.NegativeInfinity;

    /// <summary>Guarda uma medida. A que não avança na música é ignorada: para voltar atrás, use <see cref="Rewind"/>.</summary>
    public void Add(VoiceSample sample)
    {
        if (Count > 0 && sample.Tenths <= _samples[Count - 1].Tenths)
        {
            return;
        }

        if (Count == _samples.Length)
        {
            Array.Resize(ref _samples, Count * 2);
        }

        _samples[Count++] = sample;
    }

    /// <summary>A música voltou: esquece o que foi cantado deste ponto em diante.</summary>
    public void Rewind(double songMs) => Count = IndexOf(songMs);

    /// <summary>Fica igual a <paramref name="source"/>. As primeiras <paramref name="same"/> medidas já são as mesmas e não são copiadas.</summary>
    public void Follow(VoiceTrack source, int same)
    {
        if (_samples.Length < source.Count)
        {
            Array.Resize(ref _samples, source._samples.Length);
        }

        source.Samples[same..].CopyTo(_samples.AsSpan(same));
        Count = source.Count;
    }

    /// <summary>A primeira medida neste ponto da música ou depois dele.</summary>
    public int IndexOf(double songMs)
    {
        var (low, high) = (0, Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_samples[middle].SongMs < songMs)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
