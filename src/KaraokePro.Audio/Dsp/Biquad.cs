using System.Numerics;

namespace KaraokePro.Audio.Dsp;

/// <summary>Coeficientes de um filtro de segunda ordem, já divididos por a0.</summary>
public readonly record struct BiquadCoefficients(double B0, double B1, double B2, double A1, double A2)
{
    public static BiquadCoefficients Identity { get; } = new(1, 0, 0, 0, 0);

    public static BiquadCoefficients HighPass(double rate, double hertz, double q = 0.7071)
    {
        var (cos, alpha) = Angle(rate, hertz, q);
        return Normalize((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public static BiquadCoefficients LowPass(double rate, double hertz, double q = 0.7071)
    {
        var (cos, alpha) = Angle(rate, hertz, q);
        return Normalize((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public static BiquadCoefficients Peak(double rate, double hertz, double gainDb, double q)
    {
        var (cos, alpha) = Angle(rate, hertz, q);
        var a = Math.Pow(10, gainDb / 40);
        return Normalize(1 + (alpha * a), -2 * cos, 1 - (alpha * a), 1 + (alpha / a), -2 * cos, 1 - (alpha / a));
    }

    public static BiquadCoefficients LowShelf(double rate, double hertz, double gainDb) => Shelf(rate, hertz, gainDb, isLow: true);

    public static BiquadCoefficients HighShelf(double rate, double hertz, double gainDb) => Shelf(rate, hertz, gainDb, isLow: false);

    /// <summary>Quanto o filtro sobe ou desce uma frequência, em decibéis.</summary>
    public double ResponseDb(double rate, double hertz)
    {
        var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * hertz / rate);
        return 20 * Math.Log10(Complex.Abs((B0 + (z * (B1 + (z * B2)))) / (1 + (z * (A1 + (z * A2))))) + 1e-12);
    }

    private static BiquadCoefficients Shelf(double rate, double hertz, double gainDb, bool isLow)
    {
        var (cos, alpha) = Angle(rate, hertz, 0.7071);
        var a = Math.Pow(10, gainDb / 40);
        var root = 2 * Math.Sqrt(a) * alpha;
        var sign = isLow ? 1 : -1;
        return Normalize(
            a * (a + 1 - (sign * (a - 1) * cos) + root),
            sign * 2 * a * (a - 1 - (sign * (a + 1) * cos)),
            a * (a + 1 - (sign * (a - 1) * cos) - root),
            a + 1 + (sign * (a - 1) * cos) + root,
            sign * -2 * (a - 1 + (sign * (a + 1) * cos)),
            a + 1 + (sign * (a - 1) * cos) - root);
    }

    private static (double Cos, double Alpha) Angle(double rate, double hertz, double q)
    {
        var w = 2 * Math.PI * Math.Clamp(hertz, 1, rate * 0.49) / rate;
        return (Math.Cos(w), Math.Sin(w) / (2 * q));
    }

    private static BiquadCoefficients Normalize(double b0, double b1, double b2, double a0, double a1, double a2) => new(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
}

/// <summary>Um filtro com a própria memória; um por canal.</summary>
public struct Biquad(BiquadCoefficients coefficients)
{
    private double _z1;
    private double _z2;

    public BiquadCoefficients Coefficients { readonly get; set; } = coefficients;

    public double Process(double x)
    {
        var c = Coefficients;
        var y = (c.B0 * x) + _z1;
        _z1 = (c.B1 * x) - (c.A1 * y) + _z2;
        _z2 = (c.B2 * x) - (c.A2 * y);
        return y;
    }

    /// <summary>Sem entrada, a saída já é silêncio.</summary>
    public readonly bool IsAtRest => Math.Abs(_z1) < 1e-7 && Math.Abs(_z2) < 1e-7;

    public void Reset() => (_z1, _z2) = (0, 0);
}
