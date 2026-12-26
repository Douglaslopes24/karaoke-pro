using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Dsp;

/// <summary>
/// Abaixa o microfone enquanto ninguém canta nele: ventilador, conversa e chiado não ficam saindo
/// pelas caixas. Aprende sozinho o ruído do lugar, não espera pelo som que vem depois e, com alguém
/// cantando, não toca na voz.
/// </summary>
public sealed class NoiseGate
{
    private const int Step = 16;
    private const double StepsPerSecond = AudioFormat.SampleRate / (double)Step;

    // Quanto acima do ruído já é voz, e quanto cada decibel que falta para isso abaixa.
    private const double OpenAboveDb = 9;
    private const double Slope = 4;

    // Uma voz de verdade passa disto: por mais que o ruído suba, ela nunca é confundida com ele.
    private const double LoudestNoiseDb = -42;
    private const double QuietestNoiseDb = -90;
    private const double RiseDb = 1.5 / StepsPerSecond;
    private const int HoldSteps = (int)(0.18 * StepsPerSecond);

    private static readonly double Fast = Weight(2);
    private static readonly double Slow = Weight(60);
    private static readonly double Opening = Weight(3);
    private static readonly double Closing = Weight(120);
    private static readonly double Falling = Weight(250);

    private double _depthDb;
    private double _power = 1e-9;
    private double _noiseDb = -60;
    private double _reductionDb;
    private int _hold;
    private float _gain = 1;

    /// <summary>O máximo que o ruído abaixa, em decibéis; zero desliga.</summary>
    public double DepthDb
    {
        get => Volatile.Read(ref _depthDb);
        set => Volatile.Write(ref _depthDb, value);
    }

    public double ReductionDb => Volatile.Read(ref _reductionDb);

    public void Process(Span<float> samples)
    {
        var depth = DepthDb;
        for (var start = 0; start < samples.Length; start += Step)
        {
            var part = samples[start..Math.Min(samples.Length, start + Step)];
            var sum = 0.0;
            foreach (var sample in part)
            {
                sum += sample * (double)sample;
            }

            var power = sum / part.Length;
            _power += (power - _power) * (power > _power ? Fast : Slow);
            var level = 10 * Math.Log10((2 * _power) + 1e-12);

            // O ruído é o que resta quando a voz para: desce depressa, sobe devagar.
            _noiseDb += level < _noiseDb ? (level - _noiseDb) * Falling : RiseDb;
            _noiseDb = Math.Clamp(_noiseDb, QuietestNoiseDb, LoudestNoiseDb);

            var over = level - _noiseDb - OpenAboveDb;
            _hold = over > 0 ? HoldSteps : Math.Max(0, _hold - 1);
            var wanted = _hold > 0 ? 0 : Math.Min(depth, -over * Slope);
            _reductionDb += (wanted - _reductionDb) * (wanted < _reductionDb ? Opening : Closing);
            if (depth == 0 && _reductionDb < 0.01)
            {
                (_reductionDb, _gain) = (0, 1);
                continue;
            }

            var gain = (float)Math.Pow(10, -_reductionDb / 20);
            var change = (gain - _gain) / part.Length;
            foreach (ref var sample in part)
            {
                _gain += change;
                sample *= _gain;
            }
        }
    }

    private static double Weight(double ms) => 1 - Math.Exp(-Step / (ms * AudioFormat.FramesPerMs));
}
