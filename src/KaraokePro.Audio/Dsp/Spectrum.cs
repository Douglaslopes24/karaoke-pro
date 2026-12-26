using System.Numerics;
using System.Runtime.InteropServices;

namespace KaraokePro.Audio.Dsp;

/// <summary>
/// As raias de um som. A parte real e a imaginária ficam em vetores separados, com o tamanho arredondado
/// para cima: o processador faz várias raias de uma vez, sem sobras para tratar à parte.
/// </summary>
public sealed class Spectrum
{
    /// <summary>O tamanho dos vetores é múltiplo disto, que é o máximo que um processador de hoje soma de uma vez.</summary>
    private const int Rounding = 8;

    public Spectrum(int bins)
    {
        Bins = bins;
        (Real, Imaginary) = (Values(bins), Values(bins));
    }

    public int Bins { get; }

    public double[] Real { get; }

    public double[] Imaginary { get; }

    /// <summary>Um valor por raia, no mesmo tamanho arredondado.</summary>
    public static double[] Values(int bins) => new double[Round(bins)];

    public static int Round(int bins) => (bins + Rounding - 1) / Rounding * Rounding;

    public double Power(int k) => (Real[k] * Real[k]) + (Imaginary[k] * Imaginary[k]);

    public void Clear()
    {
        Array.Clear(Real);
        Array.Clear(Imaginary);
    }

    public void CopyTo(Spectrum other)
    {
        Real.CopyTo(other.Real, 0);
        Imaginary.CopyTo(other.Imaginary, 0);
    }

    public void Scale(double ratio)
    {
        Scale(Real, ratio);
        Scale(Imaginary, ratio);
    }

    /// <summary>Soma a força de cada raia ao que já está em <paramref name="sum"/>.</summary>
    public void AddPowerTo(Span<double> sum)
    {
        ref var real = ref First(Real);
        ref var imaginary = ref First(Imaginary);
        ref var total = ref MemoryMarshal.GetReference(sum[..Real.Length]);
        for (nuint k = 0; k < (nuint)Real.Length; k += (nuint)Vector<double>.Count)
        {
            var (a, b) = (Vector.LoadUnsafe(ref real, k), Vector.LoadUnsafe(ref imaginary, k));
            (Vector.LoadUnsafe(ref total, k) + (a * a) + (b * b)).StoreUnsafe(ref total, k);
        }
    }

    /// <summary>Soma o produto de dois espectros: um som passando por um filtro.</summary>
    public void AddProduct(Spectrum sound, Spectrum filter)
    {
        ref var real = ref First(Real);
        ref var imaginary = ref First(Imaginary);
        ref var soundReal = ref First(sound.Real);
        ref var soundImaginary = ref First(sound.Imaginary);
        ref var filterReal = ref First(filter.Real);
        ref var filterImaginary = ref First(filter.Imaginary);
        for (nuint k = 0; k < (nuint)Real.Length; k += (nuint)Vector<double>.Count)
        {
            var (a, b) = (Vector.LoadUnsafe(ref soundReal, k), Vector.LoadUnsafe(ref soundImaginary, k));
            var (c, d) = (Vector.LoadUnsafe(ref filterReal, k), Vector.LoadUnsafe(ref filterImaginary, k));
            (Vector.LoadUnsafe(ref real, k) + (a * c) - (b * d)).StoreUnsafe(ref real, k);
            (Vector.LoadUnsafe(ref imaginary, k) + (a * d) + (b * c)).StoreUnsafe(ref imaginary, k);
        }
    }

    /// <summary>Soma, na medida de cada raia, o que há em comum entre um som e o que sobrou dele: é o que corrige um filtro.</summary>
    public void AddMatch(double[] step, Spectrum sound, Spectrum left)
    {
        ref var real = ref First(Real);
        ref var imaginary = ref First(Imaginary);
        ref var steps = ref First(step);
        ref var soundReal = ref First(sound.Real);
        ref var soundImaginary = ref First(sound.Imaginary);
        ref var leftReal = ref First(left.Real);
        ref var leftImaginary = ref First(left.Imaginary);
        for (nuint k = 0; k < (nuint)Real.Length; k += (nuint)Vector<double>.Count)
        {
            var size = Vector.LoadUnsafe(ref steps, k);
            var (a, b) = (Vector.LoadUnsafe(ref soundReal, k), Vector.LoadUnsafe(ref soundImaginary, k));
            var (c, d) = (Vector.LoadUnsafe(ref leftReal, k), Vector.LoadUnsafe(ref leftImaginary, k));
            (Vector.LoadUnsafe(ref real, k) + (size * ((a * c) + (b * d)))).StoreUnsafe(ref real, k);
            (Vector.LoadUnsafe(ref imaginary, k) + (size * ((a * d) - (b * c)))).StoreUnsafe(ref imaginary, k);
        }
    }

    internal static void Scale(Span<double> values, double ratio)
    {
        foreach (ref var value in values)
        {
            value *= ratio;
        }
    }

    internal static ref double First(double[] values) => ref MemoryMarshal.GetArrayDataReference(values);
}
