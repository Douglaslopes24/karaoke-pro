using System.Numerics;

namespace KaraokePro.Audio.Dsp;

/// <summary>Transformada de Fourier de sinais reais, com tamanho potência de dois. Depois de criada não aloca memória.</summary>
public sealed class Fft
{
    private readonly int _half;
    private readonly int[] _order;
    private readonly Complex[] _turns;
    private readonly Complex[] _split;
    private readonly Complex[] _work;

    public Fft(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 4);
        if (!BitOperations.IsPow2(size))
        {
            throw new ArgumentOutOfRangeException(nameof(size), "O tamanho precisa ser potência de dois.");
        }

        Size = size;
        _half = size / 2;
        _work = new Complex[_half];
        _turns = [.. Enumerable.Range(0, _half / 2).Select(k => Complex.FromPolarCoordinates(1, -2 * Math.PI * k / _half))];
        _split = [.. Enumerable.Range(0, _half + 1).Select(k => Complex.FromPolarCoordinates(1, -2 * Math.PI * k / size))];
        var bits = BitOperations.Log2((uint)_half);
        _order = [.. Enumerable.Range(0, _half).Select(i => Reverse(i, bits))];
    }

    public int Size { get; }

    /// <summary>Raias de um espectro: de zero até a metade da frequência de amostragem, inclusive.</summary>
    public int Bins => _half + 1;

    public void Forward(ReadOnlySpan<float> time, Span<Complex> spectrum)
    {
        // Amostras pares e ímpares viram a parte real e a imaginária de uma transformada com metade do tamanho.
        for (var i = 0; i < _half; i++)
        {
            var from = _order[i] * 2;
            _work[i] = new Complex(time[from], time[from + 1]);
        }

        Transform(isInverse: false);
        for (var k = 0; k <= _half; k++)
        {
            var a = _work[k % _half];
            var b = Complex.Conjugate(_work[(_half - k) % _half]);
            var odd = (a - b) * _split[k];
            spectrum[k] = new Complex((a.Real + b.Real + odd.Imaginary) / 2, (a.Imaginary + b.Imaginary - odd.Real) / 2);
        }
    }

    /// <summary>Volta ao sinal; desfaz <see cref="Forward"/> sem precisar de escala.</summary>
    public void Inverse(ReadOnlySpan<Complex> spectrum, Span<float> time)
    {
        for (var i = 0; i < _half; i++)
        {
            var k = _order[i];
            var a = spectrum[k];
            var b = Complex.Conjugate(spectrum[_half - k]);
            var odd = (a - b) * Complex.Conjugate(_split[k]);
            _work[i] = new Complex(a.Real + b.Real - odd.Imaginary, a.Imaginary + b.Imaginary + odd.Real);
        }

        Transform(isInverse: true);
        var scale = 1.0 / Size;
        for (var i = 0; i < _half; i++)
        {
            time[i * 2] = (float)(_work[i].Real * scale);
            time[(i * 2) + 1] = (float)(_work[i].Imaginary * scale);
        }
    }

    private static int Reverse(int value, int bits)
    {
        var reversed = 0;
        for (var i = 0; i < bits; i++)
        {
            reversed = (reversed << 1) | ((value >> i) & 1);
        }

        return reversed;
    }

    private void Transform(bool isInverse)
    {
        for (var length = 2; length <= _half; length *= 2)
        {
            var middle = length / 2;
            var stride = _half / length;
            for (var start = 0; start < _half; start += length)
            {
                for (var k = 0; k < middle; k++)
                {
                    var turn = _turns[k * stride];
                    ref var low = ref _work[start + k];
                    ref var high = ref _work[start + k + middle];
                    var sine = isInverse ? -turn.Imaginary : turn.Imaginary;
                    var real = (high.Real * turn.Real) - (high.Imaginary * sine);
                    var imaginary = (high.Real * sine) + (high.Imaginary * turn.Real);
                    high = new Complex(low.Real - real, low.Imaginary - imaginary);
                    low = new Complex(low.Real + real, low.Imaginary + imaginary);
                }
            }
        }
    }
}
