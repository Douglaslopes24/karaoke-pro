using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Dsp;

/// <summary>Sete faixas do grave ao agudo, em estéreo.</summary>
public sealed class GraphicEqualizer
{
    private const double Q = 1.1;
    private const int Rounds = 24;

    private readonly ToneBand[] _bands = [.. Hertz.Select(hertz => ToneBand.Peak(hertz, Q, channels: 2))];

    /// <summary>O centro de cada faixa.</summary>
    public static IReadOnlyList<double> Hertz { get; } = [63, 160, 400, 1000, 2500, 6300, 16_000];

    /// <summary>Quanto cada faixa deve subir ou descer, em decibéis, na ordem de <see cref="Hertz"/>.</summary>
    public void Set(IReadOnlyList<double> wantedDb)
    {
        var gains = Solve(wantedDb);
        for (var i = 0; i < _bands.Length; i++)
        {
            _bands[i].GainDb = gains[i];
        }
    }

    public void Process(Span<float> stereo)
    {
        foreach (var band in _bands)
        {
            band.Process(stereo);
        }
    }

    /// <summary>
    /// Faixas vizinhas se somam: seis decibéis em todas dariam quase dez. Acha o ganho de cada filtro
    /// para que, juntos, eles passem pelo que foi pedido.
    /// </summary>
    internal static double[] Solve(IReadOnlyList<double> wantedDb)
    {
        double[] gains = [.. wantedDb];
        for (var round = 0; round < Rounds && wantedDb.Any(db => db != 0); round++)
        {
            for (var i = 0; i < gains.Length; i++)
            {
                gains[i] += wantedDb[i] - ResponseDb(gains, Hertz[i]);
            }
        }

        return gains;
    }

    private static double ResponseDb(double[] gains, double hertz)
        => gains.Select((db, i) => BiquadCoefficients.Peak(AudioFormat.SampleRate, Hertz[i], db, Q).ResponseDb(AudioFormat.SampleRate, hertz)).Sum();
}
