namespace KaraokePro.Audio.Dsp;

/// <summary>
/// Muda a frequência de amostragem de um canal, em qualquer proporção. O passo pode variar um pouco
/// durante o uso, para acompanhar dois dispositivos cujos relógios não andam exatamente juntos.
/// </summary>
public sealed class Resampler
{
    private const int Phases = 512;
    private const double KaiserBeta = 8.6;

    private readonly int _taps;
    private readonly float[] _table;
    private readonly float[] _buffer;
    private int _filled;
    private double _position;

    /// <param name="sideLobes">Voltas do filtro para cada lado: mais é mais nítido, e mais lento.</param>
    public Resampler(double inputRate, double outputRate, int sideLobes = 16)
    {
        Step = inputRate / outputRate;
        // Corta um pouco antes da metade da menor das duas frequências: nada volta dobrado.
        var cutoff = 0.93 * Math.Min(1, outputRate / inputRate);
        var reach = (int)Math.Ceiling(sideLobes / cutoff);
        _taps = reach * 2;
        _table = new float[(Phases + 1) * _taps];
        for (var phase = 0; phase <= Phases; phase++)
        {
            for (var tap = 0; tap < _taps; tap++)
            {
                var distance = tap - (reach - 1) - (phase / (double)Phases);
                _table[(phase * _taps) + tap] = (float)(cutoff * Sinc(cutoff * distance) * Kaiser(distance / reach));
            }
        }

        _buffer = new float[_taps + 4096];
        Reset();
    }

    /// <summary>Amostras que entram para cada uma que sai.</summary>
    public double Step { get; set; }

    /// <summary>Quantas amostras podem sair, no máximo, para uma quantidade que entra.</summary>
    public int MaxOutput(int input) => (int)(input / Step) + 2;

    /// <summary>
    /// Consome toda a entrada. A primeira amostra que sai corresponde a <paramref name="firstAt"/>,
    /// contado em amostras de entrada a partir da primeira deste bloco; é negativo porque o filtro
    /// precisa de um pouco do que vem depois.
    /// </summary>
    /// <returns>Quantas amostras saíram.</returns>
    public int Process(ReadOnlySpan<float> input, Span<float> output, out double firstAt)
    {
        firstAt = _position + (_taps / 2) - 1 - _filled;
        var produced = 0;
        while (input.Length > 0)
        {
            var count = Math.Min(input.Length, _buffer.Length - _filled);
            input[..count].CopyTo(_buffer.AsSpan(_filled));
            _filled += count;
            input = input[count..];
            for (; _position + _taps < _filled; _position += Step)
            {
                output[produced++] = At(_position);
            }

            // O que o filtro ainda vai usar vai para o começo.
            var spent = Math.Min((int)_position, _filled);
            _buffer.AsSpan(spent, _filled - spent).CopyTo(_buffer);
            _filled -= spent;
            _position -= spent;
        }

        return produced;
    }

    public void Reset()
    {
        // Começa com silêncio suficiente para a primeira amostra da entrada já ter saída.
        Array.Clear(_buffer);
        _filled = (_taps / 2) - 1;
        _position = 0;
    }

    private float At(double position)
    {
        var start = (int)position;
        var phase = (position - start) * Phases;
        var row = (int)phase;
        var blend = (float)(phase - row);
        var samples = _buffer.AsSpan(start, _taps);
        var near = _table.AsSpan(row * _taps, _taps);
        var far = _table.AsSpan((row + 1) * _taps, _taps);
        float a = 0, b = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            a += samples[i] * near[i];
            b += samples[i] * far[i];
        }

        return a + ((b - a) * blend);
    }

    private static double Sinc(double x) => Math.Abs(x) < 1e-9 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);

    private static double Kaiser(double x) => Math.Abs(x) >= 1 ? 0 : Bessel(KaiserBeta * Math.Sqrt(1 - (x * x))) / Bessel(KaiserBeta);

    private static double Bessel(double x)
    {
        double sum = 1, term = 1;
        for (var k = 1; term > sum * 1e-12; k++)
        {
            term *= x * x / (4.0 * k * k);
            sum += term;
        }

        return sum;
    }
}
