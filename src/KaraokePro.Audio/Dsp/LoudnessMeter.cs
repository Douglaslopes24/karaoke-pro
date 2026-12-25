namespace KaraokePro.Audio.Dsp;

/// <summary>Volume percebido de uma música inteira, pela norma ITU-R BS.1770 (LUFS), em estéreo a 48 kHz.</summary>
public sealed class LoudnessMeter
{
    private const int Hop = Devices.AudioFormat.SampleRate / 10;

    // Filtro K da norma: realce de agudos e corte de graves.
    private static readonly BiquadCoefficients Shelf = new(1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585);
    private static readonly BiquadCoefficients HighPass = new(1.0, -2.0, 1.0, -1.99004745483398, 0.99007225036621);

    private readonly Biquad[] _filters = [new(Shelf), new(HighPass), new(Shelf), new(HighPass)];
    private readonly List<double> _hops = [];
    private double _energy;
    private int _inHop;

    /// <summary>O maior valor absoluto que apareceu.</summary>
    public float Peak { get; private set; }

    public long Frames { get; private set; }

    /// <summary>Volume integrado, ou nulo para silêncio e trechos menores que 400 ms.</summary>
    public double? Integrated
    {
        get
        {
            // Janelas de 400 ms a cada 100 ms.
            var blocks = new List<double>();
            for (var i = 3; i < _hops.Count; i++)
            {
                blocks.Add((_hops[i] + _hops[i - 1] + _hops[i - 2] + _hops[i - 3]) / 4);
            }

            var audible = blocks.Where(b => ToLufs(b) > -70).ToList();
            if (audible.Count == 0)
            {
                return null;
            }

            // Pausas e trechos muito baixos não puxam a média.
            var threshold = ToLufs(audible.Average()) - 10;
            return ToLufs(audible.Where(b => ToLufs(b) > threshold).Average());
        }
    }

    public void Add(ReadOnlySpan<float> stereo)
    {
        for (var i = 0; i + 1 < stereo.Length; i += 2)
        {
            Peak = Math.Max(Peak, Math.Max(Math.Abs(stereo[i]), Math.Abs(stereo[i + 1])));
            var left = _filters[1].Process(_filters[0].Process(stereo[i]));
            var right = _filters[3].Process(_filters[2].Process(stereo[i + 1]));
            _energy += (left * left) + (right * right);
            Frames++;
            if (++_inHop == Hop)
            {
                _hops.Add(_energy / Hop);
                (_energy, _inHop) = (0, 0);
            }
        }
    }

    private static double ToLufs(double energy) => energy <= 0 ? double.NegativeInfinity : -0.691 + (10 * Math.Log10(energy));
}
