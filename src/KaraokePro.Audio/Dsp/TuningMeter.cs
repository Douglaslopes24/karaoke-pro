using System.Numerics;
using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Dsp;

/// <summary>
/// Quanto uma gravação está acima ou abaixo do lá 440 Hz, em estéreo a 48 kHz. Muitas foram feitas com
/// instrumentos afinados fora do diapasão ou numa fita que corria um pouco mais depressa, e quem canta
/// acompanha a gravação.
/// </summary>
public sealed class TuningMeter
{
    private const int Size = 8192;
    private const double HzPerBin = (double)AudioFormat.SampleRate / Size;

    // Mais abaixo, meio-tom é menos que uma raia; mais acima só há harmônicos, que não caem no meio-tom.
    private const double LowestHz = 200;
    private const double HighestHz = 2000;

    /// <summary>Um pico mais fraco que isto, perto do mais forte do momento, é ruído.</summary>
    private const double WeakestPeak = 0.03;

    /// <summary>
    /// Quanto os sons precisam concordar entre si, de 0 a 1, para haver uma afinação. Percussão, fala e
    /// ruído ficam perto de zero.
    /// </summary>
    private const double LeastAgreement = 0.2;

    private const int FewestPeaks = 40;

    private readonly Fft _fft = new(Size);
    private readonly float[] _window = [.. Enumerable.Range(0, Size).Select(i => (float)(0.5 - (0.5 * Math.Cos(Math.Tau * i / Size))))];
    private readonly float[] _mono = new float[Size];
    private readonly Complex[] _spectrum = new Complex[(Size / 2) + 1];
    private readonly double[] _levels = new double[(Size / 2) + 1];
    private Complex _sum;
    private double _weight;
    private int _peaks;
    private int _filled;

    /// <summary>De -50 a 50 centésimos de semitom; nulo quando os sons não concordam entre si.</summary>
    public double? Cents => _peaks >= FewestPeaks && _sum.Magnitude / _weight >= LeastAgreement ? Math.Round(_sum.Phase / Math.Tau * 100, 1) : null;

    public void Add(ReadOnlySpan<float> stereo)
    {
        for (var i = 0; i + 1 < stereo.Length; i += 2)
        {
            _mono[_filled] = (stereo[i] + stereo[i + 1]) * _window[_filled];
            if (++_filled == Size)
            {
                _filled = 0;
                Listen();
            }
        }
    }

    private void Listen()
    {
        _fft.Forward(_mono, _spectrum);
        var (first, last) = ((int)(LowestHz / HzPerBin), (int)(HighestHz / HzPerBin));
        var loudest = 0.0;
        for (var k = first - 1; k <= last + 1; k++)
        {
            _levels[k] = _spectrum[k].Magnitude;
            loudest = Math.Max(loudest, _levels[k]);
        }

        // Silêncio: nem o ruído de um arquivo de 16 bits chega aqui.
        if (loudest < 0.01)
        {
            return;
        }

        for (var k = first; k <= last; k++)
        {
            var level = _levels[k];
            if (level < loudest * WeakestPeak || level <= _levels[k - 1] || level < _levels[k + 1])
            {
                continue;
            }

            // O topo da parábola que passa pelas três raias, em decibéis, diz a frequência entre elas.
            var (left, middle, right) = (Math.Log(_levels[k - 1] + 1e-12), Math.Log(level), Math.Log(_levels[k + 1] + 1e-12));
            var offset = 0.5 * (left - right) / (left - (2 * middle) + right);
            var semitones = 12 * Math.Log2((k + offset) * HzPerBin / 440);
            var weight = Math.Sqrt(level);
            _sum += Complex.FromPolarCoordinates(weight, Math.Tau * (semitones - Math.Round(semitones)));
            _weight += weight;
            _peaks++;
        }
    }
}
