using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Media;

namespace KaraokePro.Audio.Tests;

/// <summary>Uma música inventada cujo valor diz em que ponto ela está.</summary>
internal sealed class CountingSound(double seconds) : ISongSound
{
    private readonly long _frames = (long)(seconds * AudioFormat.SampleRate);

    /// <summary>Quando preenchido, a leitura espera: um disco lento.</summary>
    public ManualResetEventSlim? Gate { get; init; }

    /// <summary>Falha depois desta quantidade de quadros.</summary>
    public long FailAfter { get; init; } = long.MaxValue;

    /// <summary>Quantas leituras falham antes de o disco voltar.</summary>
    public int Failures { get; set; } = int.MaxValue;

    public int Opened { get; private set; }

    /// <summary>O valor da amostra num ponto da música: sobe de 0,1 a 0,6 a cada segundo.</summary>
    public static float ValueAt(double ms) => (float)(0.1 + (0.5 * (ms % 1000) / 1000));

    public IAudioSource Open(double startMs)
    {
        Opened++;
        return new Source(this, (long)Math.Round(startMs * AudioFormat.FramesPerMs));
    }

    private sealed class Source(CountingSound owner, long frame) : IAudioSource
    {
        private long _frame = frame;

        public int Read(Span<float> stereo)
        {
            owner.Gate?.Wait();
            if (_frame >= owner.FailAfter && owner.Failures > 0)
            {
                owner.Failures--;
                throw new SongSoundException("Acabou a energia do disco.");
            }

            var count = (int)Math.Clamp(owner._frames - _frame, 0, stereo.Length / 2);
            for (var i = 0; i < count; i++)
            {
                stereo[i * 2] = stereo[(i * 2) + 1] = ValueAt((_frame + i) / AudioFormat.FramesPerMs);
            }

            _frame += count;
            return count;
        }

        public void Dispose()
        {
        }
    }
}

/// <summary>Uma música feita de amostras prontas, a 24 kHz.</summary>
internal sealed class PlainSound(float[] mono) : ISongSound
{
    public IAudioSource Open(double startMs) => new Source(mono, (int)(startMs * AudioFormat.FramesPerMs));

    private sealed class Source(float[] mono, int frame) : IAudioSource
    {
        private int _frame = frame;

        public int Read(Span<float> stereo)
        {
            var count = Math.Clamp((mono.Length * 2) - 2 - _frame, 0, stereo.Length / 2);
            for (var i = 0; i < count; i++)
            {
                var at = _frame + i;
                stereo[i * 2] = stereo[(i * 2) + 1] = at % 2 == 0 ? mono[at / 2] : (mono[at / 2] + mono[(at / 2) + 1]) / 2;
            }

            _frame += count;
            return count;
        }

        public void Dispose()
        {
        }
    }
}

internal static class Signal
{
    public static MediaTools Tools { get; } = MediaTools.Locate();

    /// <summary>Lê a fonte inteira.</summary>
    public static float[] ReadAll(IAudioSource source)
    {
        using (source)
        {
            var all = new List<float>();
            var block = new float[4800];
            int frames;
            while ((frames = source.Read(block)) > 0)
            {
                all.AddRange(block.AsSpan(0, frames * 2));
            }

            return [.. all];
        }
    }

    public static float[] Left(ReadOnlySpan<float> stereo)
    {
        var left = new float[stereo.Length / 2];
        for (var i = 0; i < left.Length; i++)
        {
            left[i] = stereo[i * 2];
        }

        return left;
    }

    public static double Rms(ReadOnlySpan<float> samples)
    {
        var sum = 0.0;
        foreach (var sample in samples)
        {
            sum += sample * sample;
        }

        return Math.Sqrt(sum / Math.Max(1, samples.Length));
    }

    /// <summary>O que há acima de 6 kHz. Um estalo é som em todas as frequências; um tom grave limpo não põe nada aí.</summary>
    public static float[] Clicks(ReadOnlySpan<float> samples)
    {
        var (first, second) = (new Biquad(BiquadCoefficients.HighPass(AudioFormat.SampleRate, 6000)), new Biquad(BiquadCoefficients.HighPass(AudioFormat.SampleRate, 6000)));
        var clicks = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            clicks[i] = (float)Math.Abs(second.Process(first.Process(samples[i])));
        }

        return clicks;
    }

    /// <summary>Frequência de um tom puro, pela contagem de voltas pelo zero.</summary>
    public static double Frequency(ReadOnlySpan<float> samples)
    {
        double first = -1, last = -1;
        var cycles = 0;
        for (var i = 1; i < samples.Length; i++)
        {
            if (samples[i - 1] < 0 && samples[i] >= 0)
            {
                last = i - 1 + (-samples[i - 1] / (samples[i] - samples[i - 1]));
                if (first < 0)
                {
                    first = last;
                }
                else
                {
                    cycles++;
                }
            }
        }

        return cycles == 0 ? 0 : cycles * AudioFormat.SampleRate / (last - first);
    }

    public static float[] Sine(double hertz, double amplitude, double seconds)
    {
        var stereo = new float[(int)(seconds * AudioFormat.SampleRate) * 2];
        for (var i = 0; i < stereo.Length / 2; i++)
        {
            stereo[i * 2] = stereo[(i * 2) + 1] = (float)(amplitude * Math.Sin(2 * Math.PI * hertz * i / AudioFormat.SampleRate));
        }

        return stereo;
    }
}
