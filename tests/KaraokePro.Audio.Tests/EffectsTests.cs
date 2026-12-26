using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;
using KaraokePro.Tests;

namespace KaraokePro.Audio.Tests;

/// <summary>Eco e reverb: quem canta parece estar em outro lugar.</summary>
public sealed class EffectsTests
{
    private const int Rate = AudioFormat.SampleRate;

    [Fact]
    public void Eco_volta_no_tempo_pedido_e_cada_vez_mais_fraco()
    {
        var echo = new Echo();
        echo.Set(250, level: 0.5f, repeats: 0.5f);
        var heard = new float[2 * Rate];
        echo.Process(new float[Rate], new float[Rate]);
        echo.Process(Clap(2 * Rate), heard);

        // A energia de cada repetição, e nada entre uma e outra.
        double Around(double ms) => Signal.Rms(heard.AsSpan((int)(ms * 48) - 480, 1920));
        var repeats = new[] { 250, 500, 750, 1000 }.Select(ms => Around(ms)).ToArray();
        Assert.All(repeats.Zip(repeats.Skip(1)), p => Assert.InRange(p.Second / p.First, 0.35, 0.55));
        Assert.InRange(Around(125) / repeats[0], 0, 0.001);
        Assert.InRange(Around(380) / repeats[0], 0, 0.01);
        Assert.InRange(FirstSound(heard) / 48.0, 249, 251);
    }

    [Fact]
    public void Mudar_o_tempo_do_eco_nao_estala_nem_desafina()
    {
        var echo = new Echo();
        var (voice, heard) = (Signal.Left(Signal.Sine(440, 0.3, 4)), new float[4 * Rate]);
        for (var at = 0; at < heard.Length; at += 480)
        {
            echo.Set(at < 2 * Rate ? 200 : 330, 0.5f, 0.4f);
            echo.Process(voice.AsSpan(at, 480), heard.AsSpan(at, 480));
        }

        Assert.InRange(Signal.Clicks(heard)[Rate..].Max(), 0, 0.0001);
        for (var at = Rate; at + 4800 <= heard.Length; at += 4800)
        {
            Assert.Equal(440, Signal.Frequency(heard.AsSpan(at, 4800)), 3.0);
        }
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.2)]
    [InlineData(2)]
    [InlineData(4)]
    public void Reverb_demora_a_sumir_o_quanto_foi_pedido(double seconds)
    {
        var heard = Place(seconds, Clap((int)((seconds * 1.5) + 1) * Rate));

        // Pela energia que falta soar, como se mede numa sala de verdade: de -5 a -35 dB, vezes dois.
        var middle = (Low: new Biquad(BiquadCoefficients.LowPass(Rate, 1400)), High: new Biquad(BiquadCoefficients.HighPass(Rate, 350)));
        var energy = Signal.Left(heard).Select(s => Math.Pow(middle.High.Process(middle.Low.Process(s)), 2)).ToArray();
        for (var i = energy.Length - 2; i >= 0; i--)
        {
            energy[i] += energy[i + 1];
        }

        var (from, to) = (Array.FindIndex(energy, e => e < energy[0] * Math.Pow(10, -0.5)), Array.FindIndex(energy, e => e < energy[0] * Math.Pow(10, -3.5)));
        Assert.Equal(seconds, 2.0 * (to - from) / Rate, seconds * 0.15);
    }

    [Fact]
    public void Trocar_de_lugar_nao_muda_o_volume()
    {
        // Uma escala: numa nota só, o que se mediria é se o lugar gosta dela.
        var scale = SungVoice.Scale(0, 240, 10, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 57, 59, 61, 63, 65);
        float[] voice = [.. Enumerable.Range(0, (int)(4.5 * Rate)).Select(i => (float)scale.At(i / 48.0))];
        var levels = new[] { 0.4, 1, 1.8, 3 }.Select(seconds => 20 * Math.Log10(Signal.Rms(Place(seconds, voice).AsSpan(2 * Rate)) / Signal.Rms(voice.AsSpan(Rate)))).ToArray();
        Assert.All(levels, db => Assert.InRange(db, -3, 3));
        Assert.InRange(levels.Max() - levels.Min(), 0, 3.5);
    }

    [Fact]
    public void O_maior_lugar_nunca_cresce_sozinho()
    {
        var reverb = new Reverb();
        reverb.Set(Reverb.LongestSeconds, 1);
        var heard = new float[Rate * 2];
        reverb.Process(Voice(Rate), heard);
        var last = Signal.Rms(heard);
        for (var second = 0; second < 12; second++)
        {
            Array.Clear(heard);
            reverb.Process(new float[Rate], heard);
            var now = Signal.Rms(heard);
            Assert.True(now < last * 1.05, $"{second} s: {now} depois de {last}");
            last = now;
        }

        Assert.InRange(last, 0, 1e-5);
    }

    [Fact]
    public void Trocar_de_lugar_no_meio_da_voz_nao_estala()
    {
        var reverb = new Reverb();
        var (voice, heard) = (Signal.Left(Signal.Sine(440, 0.3, 4)), new float[8 * Rate]);
        for (var at = 0; at < voice.Length; at += 480)
        {
            reverb.Set(at < 2 * Rate ? 1 : 3, 0.5f);
            reverb.Process(voice.AsSpan(at, 480), heard.AsSpan(at * 2, 960));
        }

        Assert.InRange(Signal.Clicks(Signal.Left(heard))[Rate..].Max(), 0, 0.0005);
    }

    [Fact]
    public void Efeitos_nao_atrasam_nem_mudam_a_voz_que_sai_na_hora()
    {
        var (dry, wet) = (Speak(new Ambience()), Speak(new Ambience(0.5f, 200, 0.5f, 0.5f, 1)));
        // Até a primeira reflexão chegar, as duas saídas são iguais, amostra por amostra.
        var start = FirstSound(dry);
        Assert.InRange(start, 1, 4800);
        Assert.Equal(dry[..(start + 200)], wet[..(start + 200)]);
        Assert.InRange(Signal.Rms(wet.AsSpan(Rate)) / Signal.Rms(dry.AsSpan(Rate)), 1.05, 2);

        static float[] Speak(Ambience ambience)
        {
            var (bus, monitor) = (new VoiceBus(), new VoiceMonitor { Sound = new VoiceSound(1) });
            bus.Set(ambience);
            bus.Add(monitor);
            var (voice, heard) = (Voice(2 * Rate), new float[4 * Rate]);
            for (var at = 0; at < voice.Length; at += 480)
            {
                monitor.Push(voice.AsSpan(at, 480), at / 48.0, 480);
                bus.Mix(heard.AsSpan(at * 2, 960), 0);
            }

            return Signal.Left(heard);
        }
    }

    [Fact]
    public void Cada_voz_decide_quanto_vai_para_os_efeitos()
    {
        // Mesma voz, mesmo lugar: só a que não manda nada para os efeitos some junto com quem canta.
        Assert.InRange(TailOf(effects: 1), 0.002, 1);
        Assert.InRange(TailOf(effects: 0), 0, 1e-5);

        static double TailOf(float effects)
        {
            var (bus, monitor) = (new VoiceBus(), new VoiceMonitor { Sound = new VoiceSound(1, Effects: effects) });
            bus.Set(new Ambience(0.3f, 200, 0.5f, 0.3f, 2));
            bus.Add(monitor);
            var heard = new float[2 * Rate];
            var voice = Voice(Rate);
            Array.Clear(voice, Rate / 2, Rate / 2);
            for (var at = 0; at < voice.Length; at += 480)
            {
                monitor.Push(voice.AsSpan(at, 480), at / 48.0, 480);
                bus.Mix(heard.AsSpan(at * 2, 960), 0);
            }

            return Signal.Rms(heard.AsSpan((int)(1.4 * Rate), Rate / 4));
        }
    }

    private static float[] Place(double seconds, float[] voice)
    {
        var reverb = new Reverb();
        reverb.Set(seconds, 1);

        // Tempo de o lugar novo entrar e o nível chegar ao pedido.
        reverb.Process(new float[Rate], new float[2 * Rate]);
        var heard = new float[voice.Length * 2];
        reverb.Process(voice, heard);
        return heard;
    }

    private static int FirstSound(float[] samples) => Array.FindIndex(samples, s => Math.Abs(s) > 1e-4);

    private static float[] Clap(int length)
    {
        var clap = new float[length];
        clap[0] = 1;
        return clap;
    }

    private static float[] Voice(int length)
    {
        var voice = new SungVoice(new Sung(0, length / 48.0, 57));
        return [.. Enumerable.Range(0, length).Select(i => (float)voice.At(i / 48.0))];
    }
}
