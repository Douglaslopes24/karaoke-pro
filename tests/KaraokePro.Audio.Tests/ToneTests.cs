using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;
using KaraokePro.Tests;

namespace KaraokePro.Audio.Tests;

/// <summary>O que muda o tom: graves, agudos, equalizador, nivelador e redução de ruído.</summary>
public sealed class ToneTests
{
    private const int Rate = AudioFormat.SampleRate;

    [Theory]
    [InlineData(0, 0, 0, 0, 0, 0, 6)]
    [InlineData(6, 6, 6, 6, 6, 6, 6)]
    [InlineData(-12, -12, -12, -12, -12, -12, -12)]
    [InlineData(8, 4, -2, -5, -2, 4, 8)]
    [InlineData(12, -12, 12, -12, 12, -12, 12)]
    public void Equalizador_passa_pelo_que_foi_pedido(params int[] wanted)
    {
        var equalizer = new GraphicEqualizer();
        equalizer.Set([.. wanted.Select(db => (double)db)]);
        foreach (var (hertz, db) in GraphicEqualizer.Hertz.Zip(wanted))
        {
            Assert.Equal(db, ChangeDb(hertz, equalizer.Process), 0.3);
        }
    }

    [Fact]
    public void Graves_e_agudos_mexem_so_nas_pontas()
    {
        var tone = new MusicTone();
        tone.Set(bassDb: 9, trebleDb: -9, new double[7]);
        void Process(Span<float> stereo) => tone.Mix(stereo, 0);
        Assert.Equal(9, ChangeDb(40, Process), 0.6);
        Assert.Equal(0, ChangeDb(800, Process), 0.5);
        Assert.Equal(-9, ChangeDb(14_000, Process), 0.6);
    }

    [Fact]
    public void Com_tudo_em_zero_a_musica_passa_intacta()
    {
        var tone = new MusicTone();
        var music = Noise(0.4, 0.5);
        var heard = music.ToArray();
        tone.Mix(heard, 0);
        Assert.Equal(music, heard);

        // Depois de mexer e voltar também: nada fica para trás.
        tone.Set(6, 6, [3, 3, 3, 3, 3, 3, 3]);
        tone.Mix(Noise(0.4, 0.5), 0);
        tone.Set(0, 0, new double[7]);
        tone.Mix(Noise(0.4, 0.5), 0);
        tone.Mix(new float[Rate], 0);
        heard = [.. music];
        tone.Mix(heard, 0);
        Assert.Equal(music, heard);
    }

    [Fact]
    public void Mexer_no_tom_com_a_musica_tocando_nao_estala()
    {
        var tone = new MusicTone();
        var music = Signal.Sine(220, 0.3, 2);
        for (var block = 0; block * 960 < music.Length; block++)
        {
            var sign = (block / 10) % 2 == 0 ? 12 : -12;
            tone.Set(sign, -sign, [sign, -sign, sign, -sign, sign, -sign, sign]);
            tone.Mix(music.AsSpan(block * 960, 960), 0);
        }

        // De um extremo ao outro dez vezes por segundo, em todas as faixas: de uma vez só, passaria de 0,1.
        Assert.InRange(Signal.Clicks(Signal.Left(music)).Max(), 0, 0.005);
    }

    [Fact]
    public async Task Um_trecho_invalido_do_arquivo_nao_cala_o_resto_da_musica()
    {
        using var room = new Room();
        room.Tone.Set(6, 0, new double[7]);
        await room.Player.LoadAsync(new BrokenSound());
        room.Player.Play();
        room.Advance(3000);

        var output = room.Backend.Outputs[0];
        var now = room.Clock.NowMs;
        Assert.All(output.Recording, s => Assert.True(float.IsFinite(s)));
        Assert.InRange(Enumerable.Range(0, 480).Max(i => Math.Abs(output.HeardAt(now - 500 + (i / 48.0)))), 0.2, 0.5);
    }

    [Theory]
    [InlineData(0.01, 0)]
    [InlineData(0.05, 0)]
    [InlineData(0.5, 8)]
    [InlineData(1, 12)]
    public void Nivelador_segura_so_o_grito(double level, double heldDb)
    {
        var voice = Signal.Left(Signal.Sine(300, level, 1.5));
        new Leveler().Process(voice);
        Assert.Equal((20 * Math.Log10(level)) - heldDb, 20 * Math.Log10(voice[Rate..].Max(Math.Abs)), 0.7);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(24)]
    public void Ruido_do_lugar_abaixa_quando_ninguem_canta(double depth)
    {
        var gate = new NoiseGate { DepthDb = depth };
        var noise = Signal.Left(Noise(0.003, 6));
        var before = Signal.Rms(noise.AsSpan(4 * Rate));
        gate.Process(noise);
        Assert.Equal(-depth, 20 * Math.Log10(Signal.Rms(noise.AsSpan(4 * Rate)) / before), 1.5);
    }

    [Fact]
    public void Reducao_de_ruido_nao_toca_em_quem_canta()
    {
        // Uma escala, uma pausa e uma nota de doze segundos, com o ruído do lugar por trás.
        var voice = new SungVoice([new(2000, 2800, 57), new(2900, 3600, 60), new(5000, 17_000, 62)]) { Level = 0.12 };
        var gate = new NoiseGate { DepthDb = 24 };
        var random = new Random(5);
        var heard = Enumerable.Range(0, 17 * Rate).Select(i => (float)(voice.At(i / 48.0) + (0.004 * (random.NextDouble() - 0.5)))).ToArray();
        var original = heard.ToArray();
        gate.Process(heard);

        foreach (var (from, to) in new[] { (2050, 2780), (2950, 3580), (5050, 7000), (12_000, 16_900) })
        {
            var (a, b) = (Signal.Rms(original.AsSpan(from * 48, (to - from) * 48)), Signal.Rms(heard.AsSpan(from * 48, (to - from) * 48)));
            Assert.InRange(20 * Math.Log10(b / a), -0.3, 0.01);
        }

        // O começo da nota também chega inteiro: a porta abre em poucos milésimos.
        Assert.InRange(Signal.Rms(heard.AsSpan(5000 * 48, 30 * 48)) / Signal.Rms(original.AsSpan(5000 * 48, 30 * 48)), 0.8, 1.001);
        Assert.InRange(Signal.Rms(heard.AsSpan(4500 * 48, 400 * 48)), 0, 0.0002);
    }

    [Fact]
    public void Sem_reducao_de_ruido_a_voz_passa_intacta()
    {
        var voice = Signal.Left(Noise(0.01, 1));
        var heard = voice.ToArray();
        new NoiseGate().Process(heard);
        Assert.Equal(voice, heard);
    }

    /// <summary>Quanto um tom muda, em decibéis, depois de o tratamento se acomodar.</summary>
    private static double ChangeDb(double hertz, Action<Span<float>> process)
    {
        var sound = Signal.Sine(hertz, 0.1, 1);
        foreach (var block in sound.Chunk(960))
        {
            process(block);
        }

        var heard = Signal.Sine(hertz, 0.1, 1);
        process(heard);
        return 20 * Math.Log10(Signal.Rms(heard.AsSpan(Rate)) / (0.1 / Math.Sqrt(2)));
    }

    private static float[] Noise(double level, double seconds)
    {
        var random = new Random(3);
        return [.. Enumerable.Range(0, (int)(seconds * Rate) * 2).Select(_ => (float)(level * 2 * (random.NextDouble() - 0.5)))];
    }

    /// <summary>Um tom com um pedaço em que o decodificador mandou lixo.</summary>
    private sealed class BrokenSound : ISongSound
    {
        public IAudioSource Open(double startMs) => new Source();

        private sealed class Source : IAudioSource
        {
            private int _frame;

            public int Read(Span<float> stereo)
            {
                for (var i = 0; i < stereo.Length; i += 2, _frame++)
                {
                    var sample = _frame is > 24_000 and < 24_100 ? _frame % 2 == 0 ? float.NaN : float.MaxValue : (float)(0.3 * Math.Sin(_frame * 0.06));
                    stereo[i] = stereo[i + 1] = sample;
                }

                return _frame > 10 * Rate ? 0 : stereo.Length / 2;
            }

            public void Dispose()
            {
            }
        }
    }
}
