namespace KaraokePro.Audio.Devices;

/// <summary>
/// Dá a cada bloco de áudio o instante em que ele soa. As medidas do driver tremem alguns
/// milissegundos; a linha de tempo segue o passo da própria placa e se corrige aos poucos.
/// </summary>
public sealed class StreamTimeline(int sampleRate, double jumpMs = 25)
{
    private const double Correction = 0.03;

    private double _next = double.NaN;

    /// <summary>Instante do primeiro quadro de um bloco, dada a medida do driver para ele.</summary>
    public double Next(double measuredMs, int frames)
    {
        _next = double.IsNaN(_next) || Math.Abs(measuredMs - _next) > jumpMs
            ? measuredMs
            : _next + ((measuredMs - _next) * Correction);
        var start = _next;
        _next += frames * 1000.0 / sampleRate;
        return start;
    }

    public void Reset() => _next = double.NaN;
}
