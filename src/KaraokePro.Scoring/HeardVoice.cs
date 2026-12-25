using System.Buffers;

namespace KaraokePro.Scoring;

/// <summary>Um trecho de voz sem interrupção.</summary>
internal readonly record struct Stretch(double StartMs, double EndMs);

/// <summary>O que um microfone mediu, pronto para comparar: no tempo da melodia e sem a voz dos outros.</summary>
internal sealed class HeardVoice : IDisposable
{
    /// <summary>Oito medidas para cada lado cobrem um ciclo de vibrato.</summary>
    private const int VibratoReach = 8;

    /// <summary>Duas alturas mais distantes que isto, em semitons, são notas diferentes, e não vibrato.</summary>
    private const double VibratoWidth = 1.25;

    // A conta é refeita várias vezes por música: os vetores grandes são reaproveitados.
    private readonly double[] _times;
    private readonly double[] _pitches;
    private readonly double[] _perceived;

    /// <param name="isOther">Medidas em que a voz era de outro microfone; nulo se não há outro.</param>
    /// <param name="alignmentMs">Quanto a voz está atrasada em relação à melodia.</param>
    public HeardVoice(ReadOnlySpan<VoiceSample> samples, bool[]? isOther, double alignmentMs, double tuningCents)
    {
        Count = samples.Length;
        _times = ArrayPool<double>.Shared.Rent(Count);
        _pitches = ArrayPool<double>.Shared.Rent(Count);
        _perceived = ArrayPool<double>.Shared.Rent(Count);
        for (var i = 0; i < Count; i++)
        {
            _times[i] = samples[i].SongMs - alignmentMs;
            _pitches[i] = samples[i].HasNote && isOther?[i] != true ? samples[i].Note - (tuningCents / 100) : 0;
        }

        for (var i = 0; i < Count; i++)
        {
            _perceived[i] = _pitches[i] > 0 ? Average(i) : 0;
        }
    }

    public int Count { get; }

    public double Time(int index) => _times[index];

    /// <summary>A altura medida, em semitons; zero sem voz.</summary>
    public double Pitch(int index) => _pitches[index];

    /// <summary>A altura que o ouvido percebe: a média de um ciclo de vibrato. Zero sem voz.</summary>
    public double Perceived(int index) => _perceived[index];

    /// <summary>A primeira medida neste instante ou depois dele.</summary>
    public int IndexOf(double ms)
    {
        var index = Array.BinarySearch(_times, 0, Count, ms);
        return index < 0 ? ~index : index;
    }

    /// <summary>Quanto deste intervalo chegou do microfone, de 0 a 1.</summary>
    public double Presence(double startMs, double endMs) => Math.Min(1, (IndexOf(endMs) - IndexOf(startMs)) * VoiceSample.StepMs / Math.Max(1, endMs - startMs));

    /// <summary>Os trechos de voz, sem contar como pausa as falhas de até <paramref name="bridgeMs"/>.</summary>
    public List<Stretch> Stretches(double bridgeMs, double shortestMs)
    {
        const double Half = VoiceSample.StepMs / 2;
        var stretches = new List<Stretch>();
        var (first, last) = (-1, -1);
        void Close()
        {
            if (first >= 0 && _times[last] - _times[first] + VoiceSample.StepMs >= shortestMs)
            {
                stretches.Add(new Stretch(_times[first] - Half, _times[last] + Half));
            }

            first = -1;
        }

        for (var i = 0; i < Count; i++)
        {
            // Onde faltou som não se sabe se a voz continuou.
            if (first >= 0 && (_times[i] - _times[i - 1] > 3 * VoiceSample.StepMs || (_pitches[i] > 0 && _times[i] - _times[last] - VoiceSample.StepMs > bridgeMs)))
            {
                Close();
            }

            if (_pitches[i] > 0)
            {
                first = first < 0 ? i : first;
                last = i;
            }
        }

        Close();
        return stretches;
    }

    /// <summary>Diferença entre duas alturas sem ligar para a oitava: homem e mulher cantam a mesma melodia.</summary>
    public static double Fold(double semitones) => semitones - (12 * Math.Round(semitones / 12));

    public void Dispose()
    {
        ArrayPool<double>.Shared.Return(_times);
        ArrayPool<double>.Shared.Return(_pitches);
        ArrayPool<double>.Shared.Return(_perceived);
    }

    private double Average(int index)
    {
        var (center, sum, count) = (_pitches[index], 0.0, 0);
        for (var i = Math.Max(0, index - VibratoReach); i <= Math.Min(Count - 1, index + VibratoReach); i++)
        {
            // Um erro de oitava do detector também não pode puxar a média.
            var difference = _pitches[i] > 0 ? Fold(_pitches[i] - center) : double.PositiveInfinity;
            if (Math.Abs(difference) <= VibratoWidth)
            {
                sum += difference;
                count++;
            }
        }

        return center + (sum / count);
    }
}
