using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;

namespace KaraokePro.Audio.Capture;

/// <summary>
/// A voz do microfone nas caixas, com o menor atraso que os dispositivos permitem. Microfone e caixa
/// têm relógios próprios: a voz é esticada ou encolhida imperceptivelmente para nunca faltar nem acumular.
/// </summary>
public sealed class VoiceMonitor : IMixerInput
{
    private const double MostStretch = 0.004;
    private const int Slack = AudioFormat.SampleRate / 200;
    private const int TooMuch = AudioFormat.SampleRate / 20;

    private readonly SampleRing _ring = new(AudioFormat.SampleRate / 2);
    private readonly Resampler _stretch = new(AudioFormat.SampleRate, AudioFormat.SampleRate, sideLobes: 6);
    private readonly float[] _stretched;
    private readonly float[] _block = new float[1024];
    private Biquad _lowCut = new(BiquadCoefficients.HighPass(AudioFormat.SampleRate, 80));
    private volatile float _gain;
    private float _applied;
    private bool _isFlowing;
    private int _largestIn = AudioFormat.SampleRate / 100;
    private double _fill = double.NaN;

    public VoiceMonitor() => _stretched = new float[_stretch.MaxOutput(BlockQueue.BlockSize) + 4];

    /// <summary>Volume linear; zero cala.</summary>
    public float Gain
    {
        get => _gain;
        set => _gain = Math.Clamp(value, 0, 4);
    }

    /// <summary>Quanto a voz espera entre a captura e a saída, sem contar os dispositivos.</summary>
    public double WaitMs => double.IsNaN(Volatile.Read(ref _fill)) ? 0 : _fill / AudioFormat.FramesPerMs;

    /// <summary>Linha da captura: um pedaço de até <see cref="BlockQueue.BlockSize"/> amostras.</summary>
    /// <param name="deviceBlock">Tamanho do bloco do dispositivo, de que este pedaço faz parte.</param>
    public void Push(ReadOnlySpan<float> samples, int deviceBlock)
    {
        _largestIn = Math.Max(deviceBlock, _largestIn - 1);
        Span<float> clean = stackalloc float[samples.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            clean[i] = (float)_lowCut.Process(samples[i]);
        }

        var fill = Volatile.Read(ref _fill);
        _stretch.Step = double.IsNaN(fill) ? 1 : 1 + Math.Clamp((fill - Target(0)) / AudioFormat.SampleRate, -MostStretch, MostStretch);
        var count = _stretch.Process(clean, _stretched, out _);
        _ring.Write(_stretched.AsSpan(0, count));
    }

    /// <summary>Linha da saída.</summary>
    public void Mix(Span<float> stereo, double playsAtMs)
    {
        var frames = stereo.Length / 2;
        if (!_isFlowing)
        {
            // Espera juntar o bastante: começar antes seria falhar em seguida.
            if (_ring.Available < Target(frames))
            {
                return;
            }

            (_isFlowing, _applied) = (true, 0);
            Skip(_ring.Available - Target(frames));
            Volatile.Write(ref _fill, double.NaN);
        }

        for (var done = 0; done < frames;)
        {
            var got = _ring.Read(_block.AsSpan(0, Math.Min(_block.Length, frames - done)));
            if (got == 0)
            {
                // O microfone parou de mandar: silêncio até ele voltar com folga.
                _isFlowing = false;
                return;
            }

            for (var i = 0; i < got; i++)
            {
                _applied += (_gain - _applied) * 0.002f;
                var sample = _block[i] * _applied;
                stereo[(done + i) * 2] += sample;
                stereo[((done + i) * 2) + 1] += sample;
            }

            done += got;
        }

        var left = _ring.Available;
        if (left > Target(0) + TooMuch)
        {
            Skip(left - Target(0));
            left = Target(0);
        }

        Volatile.Write(ref _fill, double.IsNaN(_fill) ? left : _fill + ((left - _fill) * 0.05));
    }

    /// <summary>Amostras guardadas para nunca faltar: um bloco inteiro do microfone, mais uma folga.</summary>
    private int Target(int renderFrames) => Volatile.Read(ref _largestIn) + Slack + renderFrames;

    private void Skip(int samples)
    {
        while (samples > 0 && _ring.Read(_block.AsSpan(0, Math.Min(_block.Length, samples))) is > 0 and var got)
        {
            samples -= got;
        }
    }
}
