using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Dsp;

/// <summary>
/// Um botão de tom. O ganho pedido chega em passos curtos, então mexer nele com o som tocando não
/// estala. Em zero o som passa intacto, amostra por amostra, e não custa nada.
/// </summary>
/// <param name="shape">O filtro para cada ganho, em decibéis.</param>
public sealed class ToneBand(Func<double, BiquadCoefficients> shape, int channels)
{
    private const int StepFrames = 8;
    private const double MostDbPerStep = 0.06;

    private readonly Biquad[] _filters = [.. Enumerable.Repeat(new Biquad(BiquadCoefficients.Identity), channels)];
    private double _wantedDb;
    private double _appliedDb;

    public double GainDb
    {
        get => Volatile.Read(ref _wantedDb);
        set => Volatile.Write(ref _wantedDb, value);
    }

    public static ToneBand LowShelf(double hertz, int channels) => new(db => BiquadCoefficients.LowShelf(AudioFormat.SampleRate, hertz, db), channels);

    public static ToneBand HighShelf(double hertz, int channels) => new(db => BiquadCoefficients.HighShelf(AudioFormat.SampleRate, hertz, db), channels);

    public static ToneBand Peak(double hertz, double q, int channels) => new(db => BiquadCoefficients.Peak(AudioFormat.SampleRate, hertz, db, q), channels);

    /// <summary>Linha do áudio: trata os canais, intercalados, no lugar.</summary>
    public void Process(Span<float> interleaved)
    {
        // Em silêncio também não há o que tratar, e o processador faz devagar as contas com restos minúsculos.
        var wanted = GainDb;
        if (((wanted == 0 && _appliedDb == 0) || !interleaved.ContainsAnyExcept(0f)) && IsAtRest())
        {
            return;
        }

        for (var start = 0; start < interleaved.Length; start += StepFrames * channels)
        {
            if (_appliedDb != wanted)
            {
                _appliedDb += Math.Clamp(wanted - _appliedDb, -MostDbPerStep, MostDbPerStep);
                var coefficients = shape(_appliedDb);
                foreach (ref var filter in _filters.AsSpan())
                {
                    filter.Coefficients = coefficients;
                }
            }

            var part = interleaved[start..Math.Min(interleaved.Length, start + (StepFrames * channels))];
            for (var i = 0; i < part.Length; i++)
            {
                part[i] = (float)_filters[i % channels].Process(part[i]);
            }
        }
    }

    /// <summary>De volta ao zero, o que restou no filtro ainda termina de soar antes de ele sair do caminho.</summary>
    private bool IsAtRest()
    {
        foreach (ref readonly var filter in _filters.AsSpan())
        {
            if (!filter.IsAtRest)
            {
                return false;
            }
        }

        return true;
    }
}
