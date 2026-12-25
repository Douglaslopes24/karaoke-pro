using System.Numerics;
using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Voice;

/// <summary>
/// Abaixa o ruído constante e o resto de música, raia por raia. A redução é moderada e só muda a
/// força de cada frequência, nunca a posição: a afinação passa intacta.
/// </summary>
public sealed class NoiseReducer
{
    public const int Hop = 256;

    /// <summary>A saída sai atrasada: cada amostra depende das três janelas seguintes.</summary>
    public const int Delay = Window - Hop;

    private const int Window = 1024;
    private const double NoiseFloor = 0.25;
    private const double MusicFloor = 0.06;
    private const double Falling = 0.85;

    // Ruído de sala a uns 45 dB abaixo do máximo. O que passar disso logo de cara pode ser alguém já
    // cantando: só vira ruído se continuar.
    private const double QuickToBelieve = 0.016;

    // Um microfone no mudo manda zeros. Nenhum é tão silencioso: a conta precisa de onde recomeçar.
    private const double Quietest = 5e-7;

    private readonly Fft _fft = new(Window);
    private readonly float[] _shape = [.. Enumerable.Range(0, Window).Select(i => (float)Math.Sin(Math.PI * (i + 0.5) / Window))];
    private readonly float[] _input = new float[Window];
    private readonly float[] _time = new float[Window];
    private readonly float[] _output = new float[Window];
    private readonly Complex[] _spectrum = new Complex[(Window / 2) + 1];
    private readonly double[] _smooth = new double[(Window / 2) + 1];
    private readonly double[] _noise = new double[(Window / 2) + 1];
    private readonly double[] _clean = new double[(Window / 2) + 1];
    private readonly int _from;
    private readonly int _to;
    private int _warmUp;

    public NoiseReducer(double sampleRate)
    {
        // A faixa em que a voz se destaca do resto.
        _from = (int)Math.Ceiling(90 * Window / sampleRate);
        _to = Math.Min(Window / 2, (int)(4000 * Window / sampleRate));
        Reset();
    }

    /// <summary>Quanto a voz está acima do ruído e da música que sobrou, em decibéis, na última janela.</summary>
    public double SignalToNoiseDb { get; private set; }

    /// <summary>Nível do ruído de fundo na faixa da voz, em decibéis abaixo do máximo.</summary>
    public double NoiseDb { get; private set; }

    public void Reset()
    {
        Restart();
        Array.Clear(_smooth);
        Array.Clear(_noise);
        _warmUp = 12;
        NoiseDb = -100;
    }

    /// <summary>Faltou áudio: o som anterior não se emenda com o que vem agora, mas o ruído da sala é o mesmo.</summary>
    public void Restart()
    {
        Array.Clear(_input);
        Array.Clear(_output);
        Array.Clear(_clean);
        SignalToNoiseDb = 0;
    }

    /// <summary>A entrada passou a chegar mais forte ou mais fraca, e o ruído junto com ela.</summary>
    public void Rescale(float ratio)
    {
        for (var i = 0; i < Window; i++)
        {
            _input[i] *= ratio;
            _output[i] *= ratio;
        }

        var power = (double)ratio * ratio;
        for (var k = 0; k < _spectrum.Length; k++)
        {
            _smooth[k] *= power;
            _clean[k] *= power;
            _noise[k] = Math.Max(Quietest, _noise[k] * power);
        }
    }

    /// <param name="samples">Um passo de <see cref="Hop"/> amostras.</param>
    /// <param name="music">Energia da música que pode ter sobrado, da mais grave à mais aguda, na mesma faixa.</param>
    /// <param name="isVoice">A janela anterior tinha voz: o ruído quase não é reaprendido.</param>
    public void Process(ReadOnlySpan<float> samples, ReadOnlySpan<double> music, bool isVoice, Span<float> output)
    {
        _input.AsSpan(Hop).CopyTo(_input);
        samples.CopyTo(_input.AsSpan(Window - Hop));
        for (var i = 0; i < Window; i++)
        {
            _time[i] = _input[i] * _shape[i];
        }

        _fft.Forward(_time, _spectrum);
        var rise = isVoice ? 1.003 : 1.03;
        double wanted = 0, unwanted = 1e-12, steady = 1e-12;
        for (var k = 0; k < _spectrum.Length; k++)
        {
            var power = (_spectrum[k].Real * _spectrum[k].Real) + (_spectrum[k].Imaginary * _spectrum[k].Imaginary);
            Follow(k, power, rise);
            var rest = Music(music, k);
            var hum = _noise[k] + rest + 1e-12;

            // Decisão apoiada na janela anterior: evita o borbulhar de raias que ligam e desligam.
            var before = 0.92 * _clean[k] / hum;
            var now = 0.08 * Math.Max(0, (power / hum) - 1);
            var ratio = before + now;
            var floor = ((NoiseFloor * _noise[k]) + (MusicFloor * rest) + (NoiseFloor * 1e-12)) / hum;
            var gain = Math.Max(floor, ratio / (1 + ratio));
            _clean[k] = gain * gain * power;
            _spectrum[k] *= gain;
            if (k >= _from && k <= _to)
            {
                wanted += Math.Max(0, power - (1.5 * hum));
                unwanted += hum;
                steady += _noise[k];
            }
        }

        SignalToNoiseDb = 10 * Math.Log10((wanted + 1e-12) / unwanted);
        // É quanto soma, com esta janela, um seno na amplitude máxima.
        NoiseDb = 10 * Math.Log10(steady / (Window * Window / 8.0));

        _fft.Inverse(_spectrum, _time);
        for (var i = 0; i < Window; i++)
        {
            _output[i] += _time[i] * _shape[i] / 2;
        }

        _output.AsSpan(0, Hop).CopyTo(output);
        _output.AsSpan(Hop).CopyTo(_output);
        _output.AsSpan(Window - Hop).Clear();
    }

    /// <summary>O ruído é o que fica quando a voz para: desce depressa e sobe devagar.</summary>
    private void Follow(int k, double power, double rise)
    {
        if (_warmUp > 0)
        {
            _warmUp -= k == _spectrum.Length - 1 ? 1 : 0;
            _smooth[k] = _smooth[k] == 0 ? power : (0.8 * _smooth[k]) + (0.2 * power);
            _noise[k] = Math.Clamp(_smooth[k], Quietest, QuickToBelieve);
            return;
        }

        _smooth[k] = (0.8 * _smooth[k]) + (0.2 * power);
        _noise[k] = _smooth[k] < _noise[k]
            ? (Falling * _noise[k]) + ((1 - Falling) * _smooth[k])
            : Math.Min(_noise[k] * rise, _smooth[k]);
        _noise[k] = Math.Max(Quietest, _noise[k]);
    }

    /// <summary>A música restante vem com metade das raias e blocos quatro vezes menores, sem janela.</summary>
    private static double Music(ReadOnlySpan<double> music, int k)
    {
        if (music.IsEmpty)
        {
            return 0;
        }

        var half = k / 2;
        var value = k % 2 == 0 ? music[half] : (music[half] + music[Math.Min(half + 1, music.Length - 1)]) / 2;
        return value * Window / 2 / Hop;
    }
}
