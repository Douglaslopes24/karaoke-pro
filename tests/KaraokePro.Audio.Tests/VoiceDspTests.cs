using System.Numerics;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Voice;
using KaraokePro.Tests;

namespace KaraokePro.Audio.Tests;

public sealed class VoiceDspTests
{
    private const int Rate = VoiceAnalyzer.SampleRate;

    [Fact]
    public void Transformada_acha_a_frequencia_e_volta_ao_som_original()
    {
        var fft = new Fft(1024);
        var samples = Enumerable.Range(0, 1024).Select(i => (float)(0.5 * Math.Sin(Math.Tau * 100 * i / 1024))).ToArray();
        var spectrum = new Spectrum(fft.Bins);
        fft.Forward(samples, spectrum);

        Assert.Equal(100, Enumerable.Range(0, fft.Bins).MaxBy(spectrum.Power));
        Assert.Equal(0.5 * 1024 / 2, Math.Sqrt(spectrum.Power(100)), 2);

        var back = new float[1024];
        fft.Inverse(spectrum, back);
        Assert.All(back.Zip(samples), p => Assert.Equal(p.Second, p.First, 5));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(64)]
    [InlineData(512)]
    public void Transformada_da_o_mesmo_que_a_definicao(int size)
    {
        var random = new Random(size);
        var samples = Enumerable.Range(0, size).Select(_ => (float)(random.NextDouble() - 0.5)).ToArray();
        var fft = new Fft(size);
        var spectrum = new Spectrum(fft.Bins);
        fft.Forward(samples, spectrum);
        for (var k = 0; k < fft.Bins; k++)
        {
            var expected = samples.Select((s, i) => s * Complex.FromPolarCoordinates(1, -Math.Tau * i * k / size)).Aggregate((a, b) => a + b);
            Assert.Equal(expected.Real, spectrum.Real[k], 1e-9);
            Assert.Equal(expected.Imaginary, spectrum.Imaginary[k], 1e-9);
        }

        var back = new float[size];
        fft.Inverse(spectrum, back);
        Assert.All(back.Zip(samples), p => Assert.Equal(p.Second, p.First, 1e-6f));
    }

    [Theory]
    [InlineData(44_100, 48_000)]
    [InlineData(16_000, 48_000)]
    [InlineData(8_000, 48_000)]
    [InlineData(96_000, 48_000)]
    [InlineData(48_000, 24_000)]
    [InlineData(48_000, 44_100)]
    public void Troca_de_frequencia_mantem_o_tom_a_forca_e_a_hora_certa(int from, int to)
    {
        const double Hertz = 440;
        var resampler = new Resampler(from, to);
        var output = new float[resampler.MaxOutput(from / 100)];
        var checkedSamples = 0;
        for (var block = 0; block < 100; block++)
        {
            var start = block * (from / 100);
            var input = Enumerable.Range(start, from / 100).Select(i => (float)Math.Sin(Math.Tau * Hertz * i / from)).ToArray();
            var count = resampler.Process(input, output, out var firstAt);
            for (var i = 0; block > 5 && i < count; i++)
            {
                // Cada amostra de saída é o valor que a onda tinha exatamente no instante que ela diz ter.
                var seconds = ((start + firstAt) / from) + (i / (double)to);
                Assert.Equal(Math.Sin(Math.Tau * Hertz * seconds), output[i], 0.004);
                checkedSamples++;
            }
        }

        Assert.InRange(checkedSamples, to * 0.93, to * 0.95);
    }

    [Theory]
    [InlineData(82.41)]
    [InlineData(110)]
    [InlineData(196)]
    [InlineData(261.63)]
    [InlineData(440)]
    [InlineData(659.26)]
    [InlineData(987.77)]
    public void Altura_sai_certa_do_baixo_ao_soprano(double hertz)
    {
        var voice = new SungVoice(new Sung(0, 1000, Notes.FromHertz(hertz))) { VibratoCents = 0 };
        var samples = Enumerable.Range(0, PitchDetector.Frame).Select(i => (float)voice.At(300 + (i * 1000.0 / Rate))).ToArray();

        var pitch = new PitchDetector(Rate).Detect(samples);

        Assert.InRange(pitch.Clarity, 0.9, 1);
        Assert.InRange(100 * Math.Abs(pitch.Note - Notes.FromHertz(hertz)), 0, 3);
    }

    [Fact]
    public void Ruido_nao_vira_nota()
    {
        var random = new Random(3);
        var detector = new PitchDetector(Rate);
        for (var n = 0; n < 50; n++)
        {
            var noise = Enumerable.Range(0, PitchDetector.Frame).Select(_ => (float)(random.NextDouble() - 0.5)).ToArray();
            Assert.InRange(detector.Detect(noise).Clarity, 0, 0.6);
        }
    }

    [Theory]
    [InlineData(0, "Dó -1")]
    [InlineData(60, "Dó 4")]
    [InlineData(69, "Lá 4")]
    [InlineData(70.4, "Lá# 4")]
    public void Notas_tem_nome_em_portugues(double note, string name) => Assert.Equal(name, Notes.Name(note));

    [Fact]
    public void Reducao_de_ruido_abaixa_o_chiado_e_nao_mexe_na_afinacao()
    {
        var random = new Random(9);
        var voice = new SungVoice(new Sung(1000, 4000, 57.3)) { VibratoCents = 0, Level = 0.2 };
        var reducer = new NoiseReducer(Rate);
        var (noiseIn, noiseOut, cents) = (0.0, 0.0, new List<double>());
        var detector = new PitchDetector(Rate);
        var recent = new float[PitchDetector.Frame];
        var output = new float[NoiseReducer.Hop];
        for (var block = 0; block < 4 * Rate / NoiseReducer.Hop; block++)
        {
            var startMs = block * NoiseReducer.Hop * 1000.0 / Rate;
            var input = Enumerable.Range(0, NoiseReducer.Hop)
                .Select(i => (float)(voice.At(startMs + (i * 1000.0 / Rate)) + (0.01 * (random.NextDouble() - 0.5))))
                .ToArray();
            reducer.Process(input, [], isVoice: startMs > 1000, output);
            if (startMs is > 500 and < 950)
            {
                noiseIn += input.Sum(s => s * (double)s);
                noiseOut += output.Sum(s => s * (double)s);
            }

            recent.AsSpan(output.Length).CopyTo(recent);
            output.CopyTo(recent.AsSpan(recent.Length - output.Length));
            if (startMs is > 1300 and < 3900)
            {
                cents.Add(100 * Math.Abs(detector.Detect(recent).Note - 57.3));
            }
        }

        Assert.InRange(10 * Math.Log10(noiseIn / noiseOut), 9, 13);
        Assert.InRange(cents.Max(), 0, 3);
    }

    [Fact]
    public void Musica_das_caixas_e_descontada_e_a_voz_fica()
    {
        var random = new Random(5);
        var music = Music(random, 12 * Rate);

        // A sala: som direto 20 ms depois, dois reflexos e uma cauda que se apaga.
        var path = new double[4096];
        path[480] = 0.5;
        path[700] = -0.25;
        path[1100] = 0.18;
        for (var i = 1200; i < path.Length; i++)
        {
            path[i] = 0.02 * (random.NextDouble() - 0.5) * Math.Exp(-(i - 1200) / 900.0);
        }

        var leak = Convolve(music, path);
        var voice = new SungVoice(new Sung(8000, 11000, 62)) { Level = 0.15 };
        var canceller = new EchoCanceller();
        double before = 0, after = 0, lost = 0, sung = 0;
        var output = new float[EchoCanceller.Block];
        for (var at = 0; at + EchoCanceller.Block <= music.Length; at += EchoCanceller.Block)
        {
            var ms = at * 1000.0 / Rate;
            var clean = Enumerable.Range(0, EchoCanceller.Block).Select(i => voice.At(ms + (i * 1000.0 / Rate))).ToArray();
            var heard = clean.Select((v, i) => (float)(v + leak[at + i])).ToArray();
            canceller.Process(heard, music.AsSpan(at, EchoCanceller.Block), output);
            for (var i = 0; i < output.Length; i++)
            {
                var error = output[i] - clean[i];
                if (ms is > 4000 and < 8000)
                {
                    before += heard[i] * (double)heard[i];
                    after += error * error;
                }
                else if (ms is >= 8000 and < 11000)
                {
                    lost += error * error;
                    sung += clean[i] * clean[i];
                }
            }
        }

        // O resto sai na redução de ruído, que sabe quanto de música pode ter sobrado.
        Assert.InRange(10 * Math.Log10(before / after), 12, 80);
        Assert.InRange(10 * Math.Log10(sung / lost), 12, 80);
    }

    [Fact]
    public void Sem_musica_a_voz_passa_intacta_pelo_cancelador()
    {
        var voice = new SungVoice(new Sung(0, 1000, 60));
        var canceller = new EchoCanceller();
        var output = new float[EchoCanceller.Block];
        for (var at = 0; at < Rate / 2; at += EchoCanceller.Block)
        {
            var input = Enumerable.Range(at, EchoCanceller.Block).Select(i => (float)voice.At(i * 1000.0 / Rate)).ToArray();
            canceller.Process(input, new float[EchoCanceller.Block], output);
            Assert.Equal(input, output);
        }
    }

    /// <summary>Um acompanhamento qualquer: acordes de cordas dedilhadas, bumbo e caixa.</summary>
    internal static float[] Music(Random random, int length)
    {
        const int Beat = Rate / 2;
        var music = new float[length];
        for (var beat = 0; beat * Beat < length; beat++)
        {
            double[] chord = [45 + random.Next(12), 52 + random.Next(12), 57 + random.Next(12), 64 + random.Next(12)];
            for (var i = 0; i < Beat * 2 && (beat * Beat) + i < length; i++)
            {
                var t = i / (double)Rate;
                var strings = 0.0;
                foreach (var note in chord)
                {
                    var hertz = Notes.ToHertz(note);
                    for (var h = 1; h * hertz < 6000; h++)
                    {
                        strings += Math.Sin(Math.Tau * h * hertz * t) / h * Math.Exp(-(2 + (0.6 * h)) * t);
                    }
                }

                var drum = beat % 2 == 0
                    ? 0.5 * Math.Sin(Math.Tau * 60 * t * (1 + Math.Exp(-40 * t))) * Math.Exp(-12 * t)
                    : 0.5 * (random.NextDouble() - 0.5) * Math.Exp(-14 * t);
                music[(beat * Beat) + i] += (float)(Math.Min(1, t * 400) * Math.Min(1, ((2 * Beat) - i) / 200.0) * ((0.05 * strings) + (0.5 * drum)));
            }
        }

        return music;
    }

    internal static double[] Convolve(float[] signal, double[] path)
    {
        var size = (int)BitOperations.RoundUpToPowerOf2((uint)(signal.Length + path.Length));
        var fft = new Fft(size);
        var (time, a, b, product) = (new float[size], new Spectrum(fft.Bins), new Spectrum(fft.Bins), new Spectrum(fft.Bins));
        signal.CopyTo(time, 0);
        fft.Forward(time, a);
        Array.Clear(time);
        for (var i = 0; i < path.Length; i++)
        {
            time[i] = (float)path[i];
        }

        fft.Forward(time, b);
        product.AddProduct(a, b);
        fft.Inverse(product, time);
        return [.. time.Take(signal.Length).Select(v => (double)v)];
    }
}
