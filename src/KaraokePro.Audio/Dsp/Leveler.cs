using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Dsp;

/// <summary>
/// Segura os gritos: acima de um certo nível, cada três decibéis a mais viram um. A voz não estoura
/// por cima da música nem obriga a proteção da saída a abaixar tudo.
/// </summary>
public sealed class Leveler
{
    private const int Step = 16;
    private const double ThresholdDb = -18;
    private const double KneeDb = 10;
    private const double Share = 1 - (1 / 3.0);

    private static readonly float Attack = Weight(4);
    private static readonly float Release = Weight(160);

    private double _reductionDb;
    private float _gain = 1;

    /// <summary>Quanto a voz está sendo segurada agora, em decibéis.</summary>
    public double ReductionDb => Volatile.Read(ref _reductionDb);

    public void Process(Span<float> samples)
    {
        for (var start = 0; start < samples.Length; start += Step)
        {
            var part = samples[start..Math.Min(samples.Length, start + Step)];
            var peak = 1e-6f;
            foreach (var sample in part)
            {
                peak = Math.Max(peak, Math.Abs(sample));
            }

            var over = (20 * Math.Log10(peak)) - ThresholdDb;
            var bent = over <= -KneeDb / 2 ? 0 : over >= KneeDb / 2 ? over : Math.Pow(over + (KneeDb / 2), 2) / (2 * KneeDb);
            var wanted = bent * Share;
            _reductionDb += (wanted - _reductionDb) * (wanted > _reductionDb ? Attack : Release);

            // O ganho anda em linha reta dentro do passo: sem degraus, sem chiado.
            var gain = (float)Math.Pow(10, -_reductionDb / 20);
            var change = (gain - _gain) / part.Length;
            foreach (ref var sample in part)
            {
                _gain += change;
                sample *= _gain;
            }
        }
    }

    private static float Weight(double ms) => (float)(1 - Math.Exp(-Step / (ms * AudioFormat.FramesPerMs)));
}
