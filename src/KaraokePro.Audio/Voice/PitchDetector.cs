using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Voice;

/// <param name="Hertz">Frequência fundamental; zero se o trecho não se repete.</param>
/// <param name="Clarity">Quanto o trecho se repete de fato, de 0 a 1.</param>
public readonly record struct PitchEstimate(double Hertz, double Clarity)
{
    /// <summary>Altura em semitons, na numeração MIDI: 69 é o Lá de 440 Hz.</summary>
    public double Note => Notes.FromHertz(Hertz);
}

/// <summary>
/// Encontra a nota de um trecho de voz pelo método YIN (de Cheveigné e Kawahara, 2002): procura o
/// menor intervalo em que o som se repete. A conta longa é feita por FFT.
/// </summary>
public sealed class PitchDetector
{
    /// <summary>Amostras de um trecho.</summary>
    public const int Frame = Window + MaxLag;

    /// <summary>O instante que a nota representa: o meio da janela mais meio período de uma voz comum.</summary>
    public const int Center = 580;

    private const int Window = 1024;
    private const int MaxLag = 384;
    private const int MinLag = 18;

    // Entre períodos quase tão bons quanto o melhor, vale o mais curto: os outros são múltiplos dele.
    private const double Tolerance = 0.07;

    private static readonly double[] Whole = [.. Spectrum.Values(1025).Select(_ => 1.0)];

    private readonly double _rate;
    private readonly Fft _fft = new(2048);
    private readonly float[] _time = new float[2048];
    private readonly Spectrum _head = new(1025);
    private readonly Spectrum _all = new(1025);
    private readonly Spectrum _match = new(1025);
    private readonly double[] _difference = new double[MaxLag + 1];
    private readonly double[] _normalized = new double[MaxLag + 1];

    public PitchDetector(double sampleRate) => _rate = sampleRate;

    public PitchEstimate Detect(ReadOnlySpan<float> samples)
    {
        Correlate(samples);
        var energy = 0.0;
        for (var i = 0; i < Window; i++)
        {
            energy += samples[i] * (double)samples[i];
        }

        if (energy < 1e-9)
        {
            return default;
        }

        // Diferença entre o trecho e ele mesmo deslocado; perto de zero, o som se repetiu.
        var (shifted, sum) = (energy, 0.0);
        _normalized[0] = 1;
        for (var lag = 1; lag <= MaxLag; lag++)
        {
            shifted += (samples[lag + Window - 1] * (double)samples[lag + Window - 1]) - (samples[lag - 1] * (double)samples[lag - 1]);
            _difference[lag] = Math.Max(0, energy + shifted - (2 * _time[lag]));
            sum += _difference[lag];
            _normalized[lag] = sum > 0 ? _difference[lag] * lag / sum : 1;
        }

        var period = Choose();
        return period == 0 ? default : new PitchEstimate(_rate / Refine(period), Math.Clamp(1 - _normalized[period], 0, 1));
    }

    private void Correlate(ReadOnlySpan<float> samples)
    {
        _time.AsSpan(Frame).Clear();
        samples[..Frame].CopyTo(_time);
        _fft.Forward(_time, _all);
        _time.AsSpan(Window).Clear();
        _fft.Forward(_time, _head);
        _match.Clear();
        _match.AddMatch(Whole, _head, _all);
        _fft.Inverse(_match, _time);
    }

    private int Choose()
    {
        var best = 0;
        for (var lag = MinLag; lag < MaxLag; lag++)
        {
            if (IsValley(lag) && (best == 0 || _normalized[lag] < _normalized[best]))
            {
                best = lag;
            }
        }

        if (best == 0)
        {
            return 0;
        }

        for (var lag = MinLag; lag < best; lag++)
        {
            if (IsValley(lag) && _normalized[lag] <= _normalized[best] + Tolerance)
            {
                return lag;
            }
        }

        return best;
    }

    private bool IsValley(int lag) => _normalized[lag] < _normalized[lag - 1] && _normalized[lag] <= _normalized[lag + 1];

    /// <summary>O período raramente é um número inteiro de amostras: ajusta uma parábola ao redor do vale.</summary>
    private double Refine(int lag)
    {
        var (left, middle, right) = (_difference[lag - 1], _difference[lag], _difference[lag + 1]);
        var curve = left - (2 * middle) + right;
        return curve <= 0 ? lag : lag + Math.Clamp((left - right) / (2 * curve), -1, 1);
    }
}
