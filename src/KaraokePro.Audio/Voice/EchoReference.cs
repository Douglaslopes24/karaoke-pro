using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;

namespace KaraokePro.Audio.Voice;

/// <summary>
/// Guarda os últimos segundos do que saiu nas caixas, para a análise da voz saber o que descontar.
/// Entra na saída logo depois da música e antes das vozes: ninguém é descontado de si mesmo.
/// </summary>
public sealed class EchoReference : IMixerInput
{
    // Metade dele, quase onze segundos, é o que se pode ler: mais do que a análise pode ficar para trás.
    private const int Size = 1 << 19;
    private const double SamplesPerMs = VoiceAnalyzer.SampleRate / 1000.0;

    // O mesmo pedaço de tempo em que a microfonia é procurada: 43 ms.
    private const int Window = 1024;
    private const double SilenceDb = -120;

    private static readonly float[] Shape = [.. Enumerable.Range(0, Window).Select(i => (float)((1 - Math.Cos(Math.Tau * i / Window)) * 2 / Window))];

    private readonly float[] _samples = new float[Size];
    private readonly Resampler _halve = new(AudioFormat.SampleRate, VoiceAnalyzer.SampleRate);
    private readonly float[] _mono = new float[4096];
    private readonly float[] _halved = new float[2050];
    private long _written;

    // Instante em que soaria a amostra número zero, se a saída nunca tivesse parado.
    private double _originMs;

    public void Mix(Span<float> stereo, double playsAtMs)
    {
        for (var done = 0; done < stereo.Length / 2;)
        {
            var count = Math.Min(_mono.Length, (stereo.Length / 2) - done);
            for (var i = 0; i < count; i++)
            {
                _mono[i] = (stereo[(done + i) * 2] + stereo[((done + i) * 2) + 1]) / 2;
            }

            var produced = _halve.Process(_mono.AsSpan(0, count), _halved, out var firstAt);
            for (var i = 0; i < produced; i++)
            {
                _samples[(_written + i) & (Size - 1)] = _halved[i];
            }

            var startsAtMs = playsAtMs + ((done + firstAt) / AudioFormat.FramesPerMs);
            Volatile.Write(ref _originMs, startsAtMs - (_written / SamplesPerMs));
            Volatile.Write(ref _written, _written + produced);
            done += count;
        }
    }

    /// <summary>
    /// Quão forte a música esteve numa frequência entre dois instantes, em decibéis: um seno na amplitude
    /// máxima vale zero. Do que é agudo demais para estar guardado, nada se sabe.
    /// </summary>
    public double LoudestDb(double hertz, double fromMs, double toMs)
    {
        if (hertz >= VoiceAnalyzer.SampleRate / 2)
        {
            return SilenceDb;
        }

        var (origin, written) = (Volatile.Read(ref _originMs), Volatile.Read(ref _written));
        var first = Math.Max(Math.Max(0, written - (Size / 2)), (long)((fromMs - origin) * SamplesPerMs));
        var last = Math.Min(written, (long)((toMs - origin) * SamplesPerMs)) - Window;
        var turn = 2 * Math.Cos(Math.Tau * hertz / VoiceAnalyzer.SampleRate);
        var loudest = Math.Pow(10, SilenceDb / 10);
        for (; first <= last; first += Window / 2)
        {
            var (a, b) = (0.0, 0.0);
            for (var i = 0; i < Window; i++)
            {
                (a, b) = ((_samples[(first + i) & (Size - 1)] * Shape[i]) + (turn * a) - b, a);
            }

            loudest = Math.Max(loudest, (a * a) + (b * b) - (turn * a * b));
        }

        return 10 * Math.Log10(loudest);
    }

    /// <summary>
    /// Um leitor por microfone. Anda no passo do microfone e só se corrige aos poucos: se
    /// tremesse junto com os relógios, o cancelamento nunca acertaria.
    /// </summary>
    public sealed class Reader(EchoReference music)
    {
        private const double Correction = 0.01;
        private const double JumpSamples = 3 * SamplesPerMs;

        private double _next = double.NaN;

        /// <summary>O que soava a partir deste instante. Silêncio se nada tocava.</summary>
        public void Read(double startsAtMs, Span<float> output)
        {
            var wanted = (startsAtMs - Volatile.Read(ref music._originMs)) * SamplesPerMs;
            var gap = wanted - _next;
            _next = double.IsNaN(_next) || Math.Abs(gap) > JumpSamples ? wanted : _next + (gap * Correction);
            var written = Volatile.Read(ref music._written);
            if (_next - 1 < Math.Max(0, written - (Size / 2)) || _next + output.Length + 2 >= written)
            {
                output.Clear();
            }
            else
            {
                Interpolate(output);
            }

            _next += output.Length;
        }

        private void Interpolate(Span<float> output)
        {
            var first = (long)Math.Floor(_next);
            var t = (float)(_next - first);
            for (var i = 0; i < output.Length; i++)
            {
                var (a, b, c, d) = (At(first + i - 1), At(first + i), At(first + i + 1), At(first + i + 2));
                output[i] = b + (0.5f * t * (c - a + (t * ((2 * a) - (5 * b) + (4 * c) - d + (t * ((3 * (b - c)) + d - a))))));
            }
        }

        private float At(long index) => music._samples[index & (Size - 1)];
    }
}
