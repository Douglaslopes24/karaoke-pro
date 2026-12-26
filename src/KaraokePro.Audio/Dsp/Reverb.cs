using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Dsp;

/// <summary>
/// O som de um lugar: dezesseis caminhos de comprimentos diferentes que se realimentam, como as
/// paredes de uma sala. O tamanho do lugar decide quanto o som demora a sumir, a que distância estão
/// as paredes e quanto do agudo elas comem.
/// </summary>
public sealed class Reverb
{
    public const double ShortestSeconds = 0.3;
    public const double LongestSeconds = 5;

    private const int Rate = AudioFormat.SampleRate;
    private const int Lines = 16;
    private const float Glide = 0.0008f;
    private const float Inaudible = 1e-5f;
    private const int FadeFrames = Rate * 15 / 1000;

    // Primos: os caminhos não têm divisores em comum, e nenhum tom fica soando mais que os outros.
    private static readonly int[] Lengths = [997, 1103, 1213, 1327, 1451, 1583, 1733, 1889, 2063, 2251, 2459, 2687, 2927, 3187, 3469, 3779];
    private static readonly (int Length, float Gain)[] Diffusers = [(229, 0.7f), (173, 0.7f), (613, 0.6f), (449, 0.6f)];

    private readonly float[][] _lines = [.. Enumerable.Range(0, Lines).Select(_ => new float[1 << 13])];
    private readonly float[][] _diffusers = [.. Diffusers.Select(d => new float[d.Length])];
    private readonly int[] _diffuserAt = new int[Diffusers.Length];
    private readonly float[] _before = new float[1 << 12];
    private readonly float[] _heard = new float[Lines];
    private readonly float[] _dull = new float[Lines];
    private Biquad _lowCut = new(BiquadCoefficients.HighPass(Rate, 160));
    private Biquad _highCut = new(BiquadCoefficients.LowPass(Rate, 9000));
    private Place _wanted = Place.Of(1.2);
    private Place _place;
    private int _write;
    private int _fade = FadeFrames;
    private bool _isRunning;
    private float _level;
    private float _wantedLevel;

    public Reverb() => _place = _wanted;

    /// <param name="seconds">Quanto o som demora para sumir.</param>
    /// <param name="level">Linear: em 1, o ambiente soa tão forte quanto a voz.</param>
    public void Set(double seconds, float level)
    {
        seconds = Math.Clamp(seconds, ShortestSeconds, LongestSeconds);
        if (seconds != Volatile.Read(ref _wanted).Seconds)
        {
            Volatile.Write(ref _wanted, Place.Of(seconds));
        }

        Volatile.Write(ref _wantedLevel, level);
    }

    /// <summary>Linha do áudio: soma o ambiente de <paramref name="input"/> à saída. Com nível zero não custa nada.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> stereo)
    {
        var wanted = Volatile.Read(ref _wanted);
        var level = Volatile.Read(ref _wantedLevel);
        if (level == 0 && _level < Inaudible)
        {
            if (_isRunning)
            {
                Clear();
                (_isRunning, _level) = (false, 0);
            }

            return;
        }

        _isRunning = true;
        for (var i = 0; i < input.Length; i++)
        {
            if (!ReferenceEquals(wanted, _place))
            {
                // As paredes só mudam de lugar depois que o som do lugar antigo se apaga.
                if (--_fade <= 0)
                {
                    (_place, _fade) = (wanted, 0);
                    Clear();
                }
            }
            else if (_fade < FadeFrames)
            {
                _fade++;
            }

            // Na troca, a voz também entra aos poucos: cortada ao meio, ela estalaria nas paredes novas.
            _level += (level - _level) * Glide;
            var open = _fade / (float)FadeFrames;
            var (left, right) = Next(input[i] * open, _place);
            var gain = _level * _place.Even * open;
            stereo[i * 2] += left * gain;
            stereo[(i * 2) + 1] += right * gain;
        }
    }

    private (float Left, float Right) Next(float input, Place place)
    {
        const int Mask = (1 << 13) - 1;
        const int BeforeMask = (1 << 12) - 1;

        _before[_write & BeforeMask] = (float)_highCut.Process(_lowCut.Process(input));
        var sound = _before[(_write - place.Before) & BeforeMask];
        for (var d = 0; d < Diffusers.Length; d++)
        {
            // Espalha cada estalo da voz em muitos, para as primeiras reflexões não soarem uma a uma.
            var line = _diffusers[d];
            ref var at = ref _diffuserAt[d];
            var delayed = line[at];
            var entering = sound - (Diffusers[d].Gain * delayed);
            line[at] = entering;
            sound = delayed + (Diffusers[d].Gain * entering);
            at = at + 1 == line.Length ? 0 : at + 1;
        }

        float left = 0, right = 0;
        for (var n = 0; n < Lines; n++)
        {
            var heard = _lines[n][(_write - place.Lengths[n]) & Mask] * place.Gains[n];
            _dull[n] = heard + ((_dull[n] - heard) * place.Dulls[n]);
            _heard[n] = _dull[n];
            left += (n & 1) == 0 ? _dull[n] : -_dull[n];
            right += (n & 2) == 0 ? _dull[n] : -_dull[n];
        }

        Scatter(_heard);
        for (var n = 0; n < Lines; n++)
        {
            _lines[n][_write & Mask] = _heard[n] + sound;
        }

        _write++;
        return (left, right);
    }

    /// <summary>Cada caminho entrega um pouco do som a todos os outros, sem ganhar nem perder força (matriz de Hadamard).</summary>
    private static void Scatter(float[] x)
    {
        for (var step = 1; step < Lines; step *= 2)
        {
            for (var i = 0; i < Lines; i += step * 2)
            {
                for (var j = i; j < i + step; j++)
                {
                    (x[j], x[j + step]) = (x[j] + x[j + step], x[j] - x[j + step]);
                }
            }
        }

        for (var i = 0; i < Lines; i++)
        {
            x[i] *= 0.25f;
        }
    }

    private void Clear()
    {
        foreach (var line in _lines)
        {
            Array.Clear(line);
        }

        foreach (var line in _diffusers)
        {
            Array.Clear(line);
        }

        Array.Clear(_before);
        Array.Clear(_dull);
        _lowCut.Reset();
        _highCut.Reset();
    }

    /// <summary>As medidas de um lugar.</summary>
    /// <param name="Before">Tempo até a primeira reflexão, em amostras.</param>
    /// <param name="Gains">Quanto sobra do som a cada volta em cada caminho.</param>
    /// <param name="Dulls">Quanto do agudo se perde a cada volta.</param>
    /// <param name="Even">Deixa lugares de tamanhos diferentes com a mesma força.</param>
    private sealed record Place(double Seconds, int Before, int[] Lengths, float[] Gains, float[] Dulls, float Even)
    {
        /// <summary>Os agudos somem bem antes dos graves: é a parte do tempo que sobra para os mais altos de todos.</summary>
        private const double TrebleShare = 0.2;

        /// <summary>Compensa o que os filtros tiram de uma voz: em nível 1, o lugar soa tão forte quanto ela.</summary>
        private const double MakeUp = 1.4;

        public static Place Of(double seconds)
        {
            var size = 0.75 * Math.Sqrt(seconds);
            int[] lengths = [.. Reverb.Lengths.Select(length => Math.Min((1 << 13) - 1, (int)(length * size) | 1))];
            double Left(int length, double time) => Math.Pow(10, -3.0 * length / (Rate * time));
            float[] dulls = [.. lengths.Select(length =>
            {
                var ratio = Left(length, seconds * TrebleShare) / Left(length, seconds);
                return (float)((1 - ratio) / (1 + ratio));
            })];
            var perTurn = Math.Pow(Left((int)lengths.Average(), seconds), 2);
            return new Place(
                seconds,
                (int)Math.Min((1 << 12) - 1, 12 * AudioFormat.FramesPerMs * seconds),
                lengths,
                [.. lengths.Select(length => (float)Left(length, seconds))],
                dulls,
                (float)(MakeUp * Math.Sqrt((1 - perTurn) / Lines)));
        }
    }
}
