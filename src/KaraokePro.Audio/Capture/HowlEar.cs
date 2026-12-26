using System.Numerics;
using System.Runtime.InteropServices;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Capture;

/// <summary>
/// O som do microfone visto em frequências, com a memória dos últimos dois terços de segundo. Reconhece o
/// que volta das caixas cada vez mais forte: a volta de agora tem o mesmo desenho da anterior, só que mais
/// alta. Vale para o apito parado numa nota e para o que sobe em degraus, com a frequência balançando,
/// quando a caixa ou a televisão atrasam o som. Quem canta, assobia ou toca não se repete assim.
/// </summary>
internal sealed class HowlEar
{
    public const double HopMs = Hop / AudioFormat.FramesPerMs;

    private const int Window = 2048;
    private const int Hop = 512;
    private const int Bins = (Window / 2) + 1;
    private const double BinHertz = AudioFormat.SampleRate / (double)Window;
    private const int LowestBin = 4;
    private const int HighestBin = (int)(14_000 / BinHertz);
    private const int MostPeaks = 8;
    private const int Memory = 64;

    // Uma volta, em janelas: de 64 a 320 ms, que é o que demora uma caixa sem fio. As mais curtas também
    // aparecem, porque várias seguidas são uma volta comprida.
    private const int ShortestLap = 6;
    private const int LongestLap = 30;
    private const int FewestFrames = 8;
    private const double LapGainDb = 0.7;
    private const double LapSpread = 0.25;
    private const double MostSpreadDb = 4;
    private const double SlowestDbPerSecond = 2;
    private const double PureShare = 0.6;
    private const int MostPartials = 8;

    /// <summary>Com ele, um seno na amplitude máxima vale 1.</summary>
    private const double FullScale = 16.0 / Window / Window;

    private static readonly int Row = Spectrum.Round(Bins);

    private readonly Fft _fft = new(Window);
    private readonly float[] _shape = [.. Enumerable.Range(0, Window).Select(i => (float)(0.5 - (0.5 * Math.Cos(Math.Tau * i / Window))))];
    private readonly float[] _recent = new float[Window];
    private readonly float[] _time = new float[Window];
    private readonly Spectrum[] _spectra = [.. Enumerable.Range(0, Memory).Select(_ => new Spectrum(Bins))];

    // A força de cada raia em cada janela, tudo em seguida na memória: acompanhar um tom é pular de janela
    // em janela, e assim o processador adianta a leitura.
    private readonly double[] _powers = new double[Memory * Row];
    private readonly int[] _peaks = new int[MostPeaks];
    private readonly double _faintest;
    private int _peakCount;
    private int _newest;
    private int _filled;

    /// <param name="faintestDb">Tons mais fracos que isto não interessam.</param>
    public HowlEar(double faintestDb) => _faintest = Math.Pow(10, faintestDb / 10);

    /// <summary>Quantas amostras faltam para a próxima janela.</summary>
    public int Missing => Hop - _filled;

    /// <summary>Os tons mais fortes da última janela, do maior para o menor.</summary>
    public ReadOnlySpan<int> Peaks => _peaks.AsSpan(0, _peakCount);

    /// <summary>Recebe até <see cref="Missing"/> amostras; verdadeiro quando completa mais uma janela.</summary>
    public bool Hear(ReadOnlySpan<float> samples)
    {
        samples.CopyTo(_recent.AsSpan(Window - Hop + _filled));
        _filled += samples.Length;
        if (_filled < Hop)
        {
            return false;
        }

        for (var i = 0; i < Window; i++)
        {
            _time[i] = _recent[i] * _shape[i];
        }

        _newest = (_newest + 1) % Memory;
        _fft.Forward(_time, _spectra[_newest]);
        var powers = _powers.AsSpan(_newest * Row, Row);
        powers.Clear();
        _spectra[_newest].AddPowerTo(powers);
        Spectrum.Scale(powers, FullScale);
        FindPeaks();
        _recent.AsSpan(Hop).CopyTo(_recent);
        _filled = 0;
        return true;
    }

    public double LevelDb(int k) => 10 * Math.Log10(Powers()[k] + 1e-12);

    /// <summary>O tom mais forte numa faixa, em decibéis.</summary>
    public double LevelAround(double hertz, double width)
    {
        var last = Math.Min(Bins - 1, (int)Math.Ceiling((hertz + (width / 2)) / BinHertz));
        var most = 1e-12;
        var powers = Powers();
        for (var k = Math.Max(1, (int)Math.Floor((hertz - (width / 2)) / BinHertz)); k <= last; k++)
        {
            most = Math.Max(most, powers[k]);
        }

        return 10 * Math.Log10(most);
    }

    /// <summary>A frequência exata, pelo quanto a onda girou desde a janela anterior.</summary>
    /// <param name="ago">Há quantas janelas.</param>
    public double Hertz(int k, int ago = 0)
    {
        var (now, before) = (At(ago), At(ago + 1));
        var along = (now.Real[k] * before.Real[k]) + (now.Imaginary[k] * before.Imaginary[k]);
        var across = (now.Imaginary[k] * before.Real[k]) - (now.Real[k] * before.Imaginary[k]);
        var turned = Math.Atan2(across, along) - (Math.Tau * k * Hop / Window);
        turned -= Math.Tau * Math.Round(turned / Math.Tau);
        return (k + (turned * Window / (Math.Tau * Hop))) * BinHertz;
    }

    /// <summary>
    /// Um tom só: destaca-se do que há em volta, não tem harmônicos nem é harmônico de outro. Não basta haver
    /// som no lugar do harmônico, que pode ser de quem canta por cima do apito: precisa ser a frequência exata.
    /// </summary>
    public bool IsPure(int k, int ago = 0)
    {
        var around = 0.0;
        var powers = Powers(ago);
        for (var distance = 4; distance <= 9; distance++)
        {
            around += powers[Math.Max(0, k - distance)] + powers[Math.Min(Bins - 1, k + distance)];
        }

        if (powers[k] <= 8 * around / 12)
        {
            return false;
        }

        var hertz = Hertz(k, ago);
        return !HasPartner(k, hertz * 2, ago) && !HasPartner(k, hertz * 3, ago) && !HasPartner(k, hertz / 2, ago)
            && !HasPartner(k, hertz * 1.5, ago) && !HasPartner(k, hertz / 1.5, ago) && !HasFamily(k, hertz, ago);
    }

    /// <summary>É o quinto ou o sétimo harmônico de alguém, longe dos outros: precisa de dois parentes da mesma nota.</summary>
    private bool HasFamily(int k, double hertz, int ago)
    {
        for (var own = 3; own <= MostPartials; own++)
        {
            var found = 0;
            for (var other = 1; other <= MostPartials + 1; other++)
            {
                found += other != own && HasPartner(k, hertz * other / own, ago) ? 1 : 0;
                if (found == 2)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>O tom vem voltando mais forte a cada volta? Nulo se não é o caso.</summary>
    /// <param name="frames">Quantas janelas valem; as anteriores já foram julgadas.</param>
    public Growth? GrowthOf(int k, int frames)
    {
        frames = Math.Min(frames, Memory - 1);
        if (frames <= ShortestLap + FewestFrames)
        {
            return null;
        }

        // Voltas vizinhas crescem juntas e se misturam: o que se acompanha é uma faixa estreita, inteira.
        var half = Math.Max(2, (int)Math.Round(k * 0.02));
        var (first, last) = (Math.Max(2, k - half), Math.Min(Bins - 3, k + half));
        Span<double> levels = stackalloc double[Memory];
        Span<double> centers = stackalloc double[Memory];
        for (var ago = 0; ago < frames; ago++)
        {
            var (power, moment) = (1e-12, 1e-12 * k);
            var powers = Powers(ago);
            for (var at = first; at <= last; at++)
            {
                var here = powers[at];
                (power, moment) = (power + here, moment + (here * at));
            }

            (levels[ago], centers[ago]) = (power, moment / power * BinHertz);
        }

        ToDecibels(levels);

        // A volta quase nunca dura um número inteiro de janelas.
        for (var lap = (double)ShortestLap; lap <= LongestLap; lap += 0.5)
        {
            var seen = Math.Max(FewestFrames, (int)lap);
            if (seen + lap + 1 > frames)
            {
                break;
            }

            var gain = GainOf(levels, centers, lap, seen, Math.Max(4, k * BinHertz * 0.004));
            if (gain > 0 && WasPure(first, last, seen + (int)lap))
            {
                return new Growth(gain / (lap * HopMs / 1000), lap * HopMs, ShareOf(first, last, seen + (int)lap));
            }
        }

        return null;
    }

    /// <summary>
    /// Vários de uma vez. O logaritmo da biblioteca do sistema, chamado no meio das contas em vetores, chega
    /// a demorar trinta vezes mais: o processador guarda e devolve os registradores a cada chamada.
    /// </summary>
    private static void ToDecibels(Span<double> powers)
    {
        const double PerOctave = 3.0102999566398120;
        foreach (ref var some in MemoryMarshal.Cast<double, Vector<double>>(powers))
        {
            some = Vector.Log2(some) * PerOctave;
        }
    }

    /// <summary>Quanto a volta de agora é mais alta que a anterior; zero se não é a mesma, só que mais alta.</summary>
    private static double GainOf(ReadOnlySpan<double> levels, ReadOnlySpan<double> centers, double lap, int seen, double sway)
    {
        var (whole, part) = ((int)lap, lap - (int)lap);
        var now = levels[..seen];
        var before = levels.Slice(whole, seen);
        var earlier = levels.Slice(whole + 1, seen);
        var sum = 0.0;
        for (var i = 0; i < now.Length; i++)
        {
            sum += now[i] - ((1 - part) * before[i]) - (part * earlier[i]);
        }

        // Quase sempre para aqui: a maioria dos sons não está crescendo.
        var mean = sum / seen;
        if (mean < Math.Max(LapGainDb, lap * HopMs / 1000 * SlowestDbPerSecond))
        {
            return 0;
        }

        var (squares, moved) = (0.0, 0.0);
        for (var i = 0; i < now.Length; i++)
        {
            var gain = now[i] - ((1 - part) * before[i]) - (part * earlier[i]);
            var move = centers[i] - ((1 - part) * centers[i + whole]) - (part * centers[i + whole + 1]);
            (squares, moved) = (squares + (gain * gain), moved + (move * move));
        }

        var spread = Math.Min(MostSpreadDb, LapSpread * mean);
        return (squares / seen) - (mean * mean) < spread * spread && moved / seen < sway * sway ? mean : 0;
    }

    /// <summary>Quanto de tudo o que se ouviu nas últimas janelas estava nesta faixa.</summary>
    private double ShareOf(int first, int last, int frames)
    {
        var (here, all) = (0.0, 1e-12);
        for (var ago = 0; ago < frames; ago++)
        {
            var powers = Powers(ago);
            for (var k = 1; k < Bins; k++)
            {
                var power = powers[k];
                all += power;
                here += k >= first && k <= last ? power : 0;
            }
        }

        return here / all;
    }

    private bool WasPure(int first, int last, int frames)
    {
        var pure = 0;
        for (var ago = 0; ago < frames; ago++)
        {
            var strongest = first;
            var powers = Powers(ago);
            for (var k = first + 1; k <= last; k++)
            {
                strongest = powers[k] > powers[strongest] ? k : strongest;
            }

            pure += IsPure(strongest, ago) ? 1 : 0;
        }

        return pure >= frames * PureShare;
    }

    private bool HasPartner(int k, double hertz, int ago)
    {
        var at = (int)Math.Round(hertz / BinHertz);
        if (at < 2 || at >= Bins - 2)
        {
            return false;
        }

        var powers = Powers(ago);
        at = powers[at - 1] > powers[at] ? at - 1 : powers[at + 1] > powers[at] ? at + 1 : at;
        return powers[at] > powers[k] * 0.02 && Math.Abs(Hertz(at, ago) - hertz) < Math.Max(2.5, hertz * 0.004);
    }

    private Spectrum At(int ago) => _spectra[(_newest - ago + Memory) % Memory];

    private ReadOnlySpan<double> Powers(int ago = 0) => _powers.AsSpan((_newest - ago + Memory) % Memory * Row, Row);

    private void FindPeaks()
    {
        _peakCount = 0;
        var powers = Powers();
        for (var k = LowestBin; k <= HighestBin; k++)
        {
            var power = powers[k];
            if (power < _faintest || power <= powers[k - 1] || power < powers[k + 1])
            {
                continue;
            }

            var at = _peakCount;
            while (at > 0 && powers[_peaks[at - 1]] < power)
            {
                at--;
            }

            if (at < MostPeaks)
            {
                _peakCount = Math.Min(MostPeaks, _peakCount + 1);
                _peaks.AsSpan(at, _peakCount - at - 1).CopyTo(_peaks.AsSpan(at + 1));
                _peaks[at] = k;
            }
        }
    }

    /// <summary>Um tom que cresce a cada volta.</summary>
    /// <param name="Share">Quanto do que se ouvia era ele: perto de 1, soava sozinho.</param>
    public readonly record struct Growth(double DbPerSecond, double LapMs, double Share);
}
