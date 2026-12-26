using System.Numerics;

namespace KaraokePro.Audio.Dsp;

/// <summary>Transformada de Fourier de sinais reais, com tamanho potência de dois. Depois de criada não aloca memória.</summary>
public sealed class Fft
{
    private readonly int _half;
    private readonly int[] _order;

    // Os giros de cada etapa, um depois do outro: a que junta blocos de N começa na posição N.
    private readonly double[] _turnReal;
    private readonly double[] _turnImaginary;
    private readonly Complex[] _split;
    private readonly double[] _real;
    private readonly double[] _imaginary;

    public Fft(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 8);
        if (!BitOperations.IsPow2(size))
        {
            throw new ArgumentOutOfRangeException(nameof(size), "O tamanho precisa ser potência de dois.");
        }

        Size = size;
        _half = size / 2;
        (_real, _imaginary) = (new double[_half], new double[_half]);
        (_turnReal, _turnImaginary) = (new double[_half], new double[_half]);
        for (var middle = 4; middle < _half; middle *= 2)
        {
            for (var k = 0; k < middle; k++)
            {
                (_turnImaginary[middle + k], _turnReal[middle + k]) = Math.SinCos(-Math.PI * k / middle);
            }
        }

        _split = [.. Enumerable.Range(0, (_half / 2) + 1).Select(k => Complex.FromPolarCoordinates(1, -2 * Math.PI * k / size))];
        var bits = BitOperations.Log2((uint)_half);
        _order = [.. Enumerable.Range(0, _half).Select(i => Reverse(i, bits))];
    }

    public int Size { get; }

    /// <summary>Raias de um espectro: de zero até a metade da frequência de amostragem, inclusive.</summary>
    public int Bins => _half + 1;

    public void Forward(ReadOnlySpan<float> time, Spectrum spectrum)
    {
        // Amostras pares e ímpares viram a parte real e a imaginária de uma transformada com metade do tamanho.
        time = time[..Size];
        for (var i = 0; i < _half; i++)
        {
            var from = _order[i] * 2;
            _real[i] = time[from];
            _imaginary[i] = time[from + 1];
        }

        Transform(_real, _imaginary);
        var (real, imaginary) = (spectrum.Real, spectrum.Imaginary);
        (real[0], imaginary[0]) = (_real[0] + _imaginary[0], 0);
        (real[_half], imaginary[_half]) = (_real[0] - _imaginary[0], 0);

        // Cada raia e a sua espelhada saem da mesma conta.
        for (var k = 1; k <= _half / 2; k++)
        {
            var mirror = _half - k;
            var (evenReal, evenImaginary) = (_real[k] + _real[mirror], _imaginary[k] - _imaginary[mirror]);
            var (a, b, turn) = (_real[k] - _real[mirror], _imaginary[k] + _imaginary[mirror], _split[k]);
            var (oddReal, oddImaginary) = ((a * turn.Imaginary) + (b * turn.Real), (b * turn.Imaginary) - (a * turn.Real));
            real[k] = (evenReal + oddReal) / 2;
            imaginary[k] = (evenImaginary + oddImaginary) / 2;
            real[mirror] = (evenReal - oddReal) / 2;
            imaginary[mirror] = (oddImaginary - evenImaginary) / 2;
        }
    }

    /// <summary>Volta ao sinal; desfaz <see cref="Forward"/> sem precisar de escala.</summary>
    public void Inverse(Spectrum spectrum, Span<float> time)
    {
        var (real, imaginary) = (spectrum.Real, spectrum.Imaginary);
        (_real[0], _imaginary[0]) = (real[0] + real[_half], real[0] - real[_half]);
        for (var k = 1; k <= _half / 2; k++)
        {
            var mirror = _half - k;
            var (evenReal, evenImaginary) = (real[k] + real[mirror], imaginary[k] - imaginary[mirror]);
            var (a, b, turn) = (real[k] - real[mirror], imaginary[k] + imaginary[mirror], _split[k]);
            var (oddReal, oddImaginary) = ((a * turn.Imaginary) - (b * turn.Real), (b * turn.Imaginary) + (a * turn.Real));
            var (to, toMirror) = (_order[k], _order[mirror]);
            _real[to] = evenReal + oddReal;
            _imaginary[to] = evenImaginary + oddImaginary;
            _real[toMirror] = evenReal - oddReal;
            _imaginary[toMirror] = oddImaginary - evenImaginary;
        }

        // Com as duas partes trocadas, a mesma conta faz a volta.
        Transform(_imaginary, _real);
        time = time[..Size];
        var scale = 1.0 / Size;
        for (var i = 0; i < _half; i++)
        {
            time[i * 2] = (float)(_real[i] * scale);
            time[(i * 2) + 1] = (float)(_imaginary[i] * scale);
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

    private void Transform(double[] real, double[] imaginary)
    {
        // As duas primeiras etapas só somam e trocam de lugar: vão juntas.
        for (var i = 0; i + 3 < real.Length; i += 4)
        {
            var (a, b) = (real[i] + real[i + 1], real[i] - real[i + 1]);
            var (c, d) = (real[i + 2] + real[i + 3], real[i + 2] - real[i + 3]);
            var (e, f) = (imaginary[i] + imaginary[i + 1], imaginary[i] - imaginary[i + 1]);
            var (g, h) = (imaginary[i + 2] + imaginary[i + 3], imaginary[i + 2] - imaginary[i + 3]);
            (real[i], real[i + 1], real[i + 2], real[i + 3]) = (a + c, b + h, a - c, b - h);
            (imaginary[i], imaginary[i + 1], imaginary[i + 2], imaginary[i + 3]) = (e + g, f - d, e - g, f + d);
        }

        for (var middle = 4; middle < _half; middle *= 2)
        {
            for (var start = 0; start < _half; start += middle * 2)
            {
                Join(real, imaginary, start, middle);
            }
        }
    }

    /// <summary>Junta dois blocos vizinhos, já transformados, num só.</summary>
    private void Join(double[] real, double[] imaginary, int start, int middle)
    {
        ref var lowReal = ref real[start];
        ref var lowImaginary = ref imaginary[start];
        ref var highReal = ref real[start + middle];
        ref var highImaginary = ref imaginary[start + middle];
        ref var turnReal = ref _turnReal[middle];
        ref var turnImaginary = ref _turnImaginary[middle];
        if (middle < Vector<double>.Count)
        {
            for (var k = 0; k < middle; k++)
            {
                var (cosine, sine) = (_turnReal[middle + k], _turnImaginary[middle + k]);
                var (low, high) = (start + k, start + middle + k);
                var turned = (Real: (real[high] * cosine) - (imaginary[high] * sine), Imaginary: (real[high] * sine) + (imaginary[high] * cosine));
                (real[high], imaginary[high]) = (real[low] - turned.Real, imaginary[low] - turned.Imaginary);
                (real[low], imaginary[low]) = (real[low] + turned.Real, imaginary[low] + turned.Imaginary);
            }

            return;
        }

        for (nuint k = 0; k < (nuint)middle; k += (nuint)Vector<double>.Count)
        {
            var (cosine, sine) = (Vector.LoadUnsafe(ref turnReal, k), Vector.LoadUnsafe(ref turnImaginary, k));
            var (a, b) = (Vector.LoadUnsafe(ref highReal, k), Vector.LoadUnsafe(ref highImaginary, k));
            var (turnedReal, turnedImaginary) = ((a * cosine) - (b * sine), (a * sine) + (b * cosine));
            var (c, d) = (Vector.LoadUnsafe(ref lowReal, k), Vector.LoadUnsafe(ref lowImaginary, k));
            (c - turnedReal).StoreUnsafe(ref highReal, k);
            (d - turnedImaginary).StoreUnsafe(ref highImaginary, k);
            (c + turnedReal).StoreUnsafe(ref lowReal, k);
            (d + turnedImaginary).StoreUnsafe(ref lowImaginary, k);
        }
    }
}
