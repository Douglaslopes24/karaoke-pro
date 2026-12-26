using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Tests;

namespace KaraokePro.Audio.Tests;

/// <summary>Microfonia, numa sala em que a caixa volta de verdade ao microfone.</summary>
public sealed class HowlTests : IDisposable
{
    private const double Start = 50_000;

    private static readonly (double Hertz, int Ms)[] FluteNotes = [.. new Random(5).GetItems(Enumerable.Range(0, 36).ToArray(), 60).Select((n, i) => (400 * Math.Pow(2, n / 12.0), 450 + (i * 137 % 400)))];

    private readonly Room _room = new();

    [Theory]
    [InlineData(1, 8, 1240)]
    [InlineData(5, 8, 250)]
    [InlineData(6, 8, 430, 1240, 2900)]
    [InlineData(3, 90, 430, 1240, 2900)]
    [InlineData(6, 220, 430, 1240, 2900)]
    [InlineData(12, 8, 430, 1240, 2900)]
    public void Sala_que_apita_e_cortada_antes_de_o_apito_tomar_conta(double excessDb, double roomMs, params int[] hertz)
    {
        // De uma caixa ao lado a uma sem fio, que atrasa um quarto de segundo.
        var howl = Open(excessDb, roomMs, hertz);
        _room.Advance(6000);
        Assert.InRange(LoudestDb(6000), -100, -24);
        Assert.InRange(LoudestDb(500), -100, -50);
        Assert.Equal((hertz.Length, 0), (howl.State.Cuts, howl.State.LoweredDb));
        Assert.Contains(hertz, h => Math.Abs(h - howl.State.Hertz) < h * 0.03);
        Assert.False(howl.IsHowling);
    }

    [Fact]
    public void Sem_a_protecao_a_mesma_sala_apita_sem_parar()
    {
        Open(6, 8, [430, 1240, 2900], isOn: false);
        _room.Advance(4000);
        Assert.InRange(LoudestDb(500), -20, 0);
    }

    [Fact]
    public void Apito_que_ja_tomou_conta_abaixa_a_voz_e_ela_volta_aos_poucos_ja_com_os_cortes()
    {
        var howl = Open(6, 8, [430, 1240, 2900], isOn: false);
        _room.Advance(2000);
        _room.Voices.Set(new Ambience());
        _room.Advance(2000);
        Assert.InRange(howl.State.LoweredDb, 6, 12);
        Assert.InRange(LoudestDb(500), -100, -40);

        // Subindo devagar, cada frequência se mostra baixinho e é cortada: a voz recupera a altura toda.
        _room.Advance(40_000);
        Assert.Equal(0, howl.State.LoweredDb);
        Assert.InRange(LoudestDb(30_000), -100, -24);
        Assert.InRange(howl.State.Cuts, 1, 4);
    }

    [Fact]
    public void Passado_o_motivo_o_corte_se_desfaz_e_se_o_apito_volta_dura_mais()
    {
        var (guard, room, random) = (new HowlGuard(), new Biquad(BiquadCoefficients.Peak(AudioFormat.SampleRate, 1240, 14, 6)), new Random(2));
        var (heard, block, frame) = (new float[AudioFormat.SampleRate], new float[96], 0);
        Live(seconds: 4, excessDb: 5);
        Assert.Equal((1, 1), (guard.State.Cuts, guard.State.Times));
        Live(seconds: 50, excessDb: -20);
        Assert.Equal((0, 1), (guard.State.Cuts, guard.State.Times));
        Live(seconds: 4, excessDb: 5);
        Assert.Equal((1, 2), (guard.State.Cuts, guard.State.Times));
        Live(seconds: 60, excessDb: -20);
        Assert.Equal((1, 2), (guard.State.Cuts, guard.State.Times));
        Live(seconds: 60, excessDb: -20);
        Assert.Equal((0, 2), (guard.State.Cuts, guard.State.Times));

        // O som sai da caixa e volta ao microfone vinte milésimos depois.
        void Live(int seconds, double excessDb)
        {
            var gain = Math.Pow(10, (excessDb - 14) / 20);
            for (var end = frame + (seconds * AudioFormat.SampleRate); frame < end; frame += block.Length)
            {
                for (var i = 0; i < block.Length; i++)
                {
                    block[i] = (float)((gain * room.Process(heard[(frame + i + heard.Length - 960) % heard.Length])) + (0.0008 * (random.NextDouble() - 0.5)));
                }

                guard.Process(block, frame / AudioFormat.FramesPerMs);
                block.CopyTo(heard, frame % heard.Length);
            }
        }
    }

    [Fact]
    public void Mexer_no_volume_devolve_a_altura_da_voz()
    {
        var howl = Open(6, 8, [430, 1240, 2900], isOn: false);
        _room.Advance(2000);
        _room.Voices.Set(new Ambience());
        _room.Advance(2000);
        Assert.NotEqual(0, howl.State.LoweredDb);
        _room.Bank["m1"]!.Monitor.Sound = new VoiceSound(0.1f);
        _room.Advance(100);
        Assert.Equal(0, howl.State.LoweredDb);
    }

    [Fact]
    public void Enquanto_apita_a_analise_sabe_que_nao_ouve_so_a_voz()
    {
        Open(6, 8, [430, 1240, 2900]);
        _room.Advance(5000);
        var frames = _room.Frames("m1");
        Assert.Contains(frames, f => (f.Flags & VoiceFlags.Clipped) != 0);
        Assert.DoesNotContain(frames.Where(f => f.TimeMs > Start + 2500), f => (f.Flags & VoiceFlags.Clipped) != 0);
    }

    [Theory]
    [InlineData(45, 30)]
    [InlineData(57, 0)]
    [InlineData(69, 30)]
    [InlineData(81, 12)]
    public void Quem_canta_nunca_e_cortado(int note, double vibrato)
    {
        // Notas curtas, notas longas e uma de quatro segundos, com e sem vibrato.
        var voice = new SungVoice([
            new(Start + 300, Start + 700, note), new(Start + 750, Start + 1100, note + 2), new(Start + 1150, Start + 1600, note + 4),
            new(Start + 1800, Start + 3000, note + 5), new(Start + 3200, Start + 7200, note + 7)]) { VibratoCents = vibrato, Level = 0.5 };
        AssertInnocent(voice.At, hushes: 0);
    }

    [Fact]
    public void Harmonico_solto_de_uma_voz_com_vibrato_nao_e_microfonia()
    {
        // O sétimo harmônico do fá sustenido cai bem onde a vogal brilha, e o dobro e a metade dele não
        // existem: parece um tom puro. Com o vibrato, ele some e volta igual, como um apito dando voltas.
        double[] down = [71, 69, 67, 66, 64];
        var voice = SungVoice.Scale(300, 274.7, 37.8, [.. Enumerable.Repeat(down, 25).SelectMany(n => n)]);
        Assert.False(Asks(new HowlGuard(), 40_000, voice.At));
    }

    [Fact]
    public void Vogal_que_cresce_nao_e_microfonia()
    {
        // O quinto harmônico é o mais forte, e sozinho cresceria igual a um apito: quem o entrega são os outros.
        double[] vowel = [0.4, 0.3, 0.3, 0.5, 1, 0.4, 0.2];
        var random = new Random(9);
        Assert.False(Asks(new HowlGuard(), 20_000, ms => (0.0003 * (random.NextDouble() - 0.5)) + Vowel(ms)));

        double Vowel(double ms)
        {
            var (at, hertz) = (ms % 2000, 150 * Math.Pow(2, Math.Floor(ms / 2000) / 6));
            return at > 1500 ? 0 : 0.004 * Math.Pow(10, at / 60 / 20) * Math.Min(1, (1500 - at) / 20) * vowel.Select((gain, h) => gain * Math.Sin(Math.Tau * hertz * (h + 1) * ms / 1000)).Sum();
        }
    }

    [Fact]
    public void Voz_que_encorpa_a_nota_aos_poucos_nao_e_microfonia()
    {
        // Voz macia e grave, quase sem harmônicos: entra já firme e cresce por mais de um segundo.
        var random = new Random(4);
        Assert.False(Asks(new HowlGuard(), 24_000, ms => (0.0003 * (random.NextDouble() - 0.5)) + Swell(ms)));

        static double Swell(double ms)
        {
            var (at, hertz) = (ms % 1500, 180 + (15 * Math.Floor(ms / 1500)));
            return at > 1200 ? 0 : 0.04 * Math.Pow(10, at / 100 / 20) * Math.Min(1, Math.Min(at / 20, (1200 - at) / 20)) * Math.Sin(Math.Tau * hertz * ms / 1000);
        }
    }

    [Fact]
    public void Mesma_nota_repetida_nao_e_microfonia()
    {
        // Entre uma e outra, só o resto da anterior morrendo na sala: a mesma frequência, muito mais fraca.
        var random = new Random(6);
        Assert.False(Asks(new HowlGuard(), 60_000, ms => (0.00002 * (random.NextDouble() - 0.5)) + Whistled(ms)));

        static double Whistled(double ms)
        {
            var (at, hertz) = (ms % 370, 400 * Math.Pow(2, Math.Floor(ms / 1480) % 24 / 12));
            return 0.08 * Math.Pow(10, -0.6 * Math.Max(0, at - 200) / 20) * Math.Min(1, at / 5) * Math.Sin(Math.Tau * hertz * ms / 1000);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Musica_que_vaza_no_microfone_so_engana_quem_nao_sabe_o_que_as_caixas_tocam(bool knows)
    {
        // A caixa atrasa dez milésimos sem ninguém saber, e o som leva outros tantos até o microfone.
        var (music, random) = (new EchoReference(), new Random(5));
        Assert.Equal(!knows, Asks(new HowlGuard(knows ? music : null), 55_000, ms => (0.1 * Flute(ms - 25)) + (0.0005 * (random.NextDouble() - 0.5)), music));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nota_longa_da_musica_so_cala_a_voz_de_quem_nao_sabe_o_que_as_caixas_tocam(bool knows)
    {
        var music = new EchoReference();
        Assert.Equal(!knows, Asks(new HowlGuard(knows ? music : null), 5000, ms => 0.4 * Organ(ms - 25), music, Organ));

        static double Organ(double ms) => ms < 500 ? 0 : 0.5 * Math.Sin(Math.Tau * 0.88 * ms);
    }

    [Fact]
    public async Task Musica_vazando_na_sala_nao_corta_a_voz_de_ninguem()
    {
        await _room.Player.LoadAsync(new PlainSound([.. Enumerable.Range(0, 14 * VoiceAnalyzer.SampleRate).Select(i => (float)Flute(i * 1000.0 / VoiceAnalyzer.SampleRate))]));
        var howl = Open(-12, 8, [430, 1240, 2900]);
        _room.Player.Play();
        var isHowling = false;
        for (var ms = 0; ms < 13_000; ms += 20)
        {
            _room.Backend.Advance(20);
            isHowling |= howl.IsHowling;
        }

        Assert.Equal((false, new HowlState()), (isHowling, howl.State));
    }

    [Theory]
    [InlineData(6, 8)]
    [InlineData(4, 120)]
    public async Task Com_musica_tocando_o_apito_de_verdade_continua_sendo_cortado(double excessDb, double roomMs)
    {
        await _room.Player.LoadAsync(new PlainSound(VoiceDspTests.Music(new Random(3), 12 * VoiceAnalyzer.SampleRate)));
        _room.Player.Play();
        var howl = Open(excessDb, roomMs, [430, 1240, 2900]);
        _room.Advance(6000);
        Assert.InRange(howl.State.Cuts, 2, 4);

        // Parada a música, não sobra nada soando.
        _room.Player.Pause();
        _room.Advance(1500);
        Assert.InRange(LoudestDb(500), -100, -45);
    }

    [Fact]
    public void Assobio_nao_e_cortado() => AssertInnocent(Whistle([(1047, 400), (1175, 400), (1319, 500), (1047, 400), (1568, 800), (1397, 300), (1319, 400), (1175, 700), (1047, 900)]), hushes: 0);

    [Fact]
    public void Assobio_longo_so_perde_um_instante_nas_caixas() => AssertInnocent(Whistle([(1319, 7000)]), hushes: 1);

    [Fact]
    public void Tom_firme_de_um_teclado_so_perde_um_instante_nas_caixas()
        => AssertInnocent(ms => ms < Start + 500 ? 0 : 0.3 * Math.Sin(ms * Math.Tau * 0.88), hushes: 1);

    public void Dispose() => _room.Dispose();

    /// <summary>A proteção chega a desconfiar de um som que não é microfonia?</summary>
    private static bool Asks(HowlGuard guard, int lengthMs, Func<double, double> heard, EchoReference? music = null, Func<double, double>? playing = null)
    {
        var (stereo, block, asks) = (new float[960], new float[480], false);
        for (var ms = 0; ms < lengthMs; ms += 10)
        {
            for (var i = 0; i < block.Length; i++)
            {
                var at = ms + (i / AudioFormat.FramesPerMs);
                block[i] = (float)heard(at);
                stereo[i * 2] = stereo[(i * 2) + 1] = music is null ? 0 : (float)(playing ?? Flute)(at);
            }

            music?.Mix(stereo, ms + 10);
            guard.Process(block, ms);
            asks |= guard.IsHowling;
        }

        return asks;
    }

    /// <summary>Uma melodia de flauta: notas que crescem devagar e sem harmônicos, iguais a um apito que começa.</summary>
    private static double Flute(double ms)
    {
        var (hertz, length) = FluteNotes[Math.Max(0, (int)(ms / 900)) % FluteNotes.Length];
        var at = ms % 900;
        return ms < 0 || at > length ? 0 : 0.5 * Math.Pow(10, Math.Min(0, (at / 20) - 30) / 20) * Math.Min(1, (length - at) / 5) * Math.Sin(Math.Tau * hertz * ms / 1000);
    }

    /// <summary>Toca o som direto no microfone, numa sala que não apita, e confere que ele sai inteiro nas caixas.</summary>
    private void AssertInnocent(Func<double, double> sound, int hushes)
    {
        var howl = Open(-12, 8, [430, 1240, 2900], sound);
        var (seen, was) = (0, false);
        for (var ms = 0; ms < 7600; ms += 20)
        {
            _room.Backend.Advance(20);
            seen += howl.IsHowling && !was ? 1 : 0;
            was = howl.IsHowling;
        }

        Assert.Equal((hushes, new HowlState()), (seen, howl.State));
    }

    /// <summary>
    /// Uma sala com ressonâncias: na pior delas, o som que volta da caixa chega ao microfone
    /// <paramref name="excessDb"/> acima do ponto em que ele se sustenta sozinho.
    /// </summary>
    private HowlGuard Open(double excessDb, double roomMs, int[] hertz, Func<double, double>? voice = null, bool isOn = true)
    {
        const double PeakDb = 14;
        Biquad[] path =
        [
            .. hertz.Select(h => new Biquad(BiquadCoefficients.Peak(AudioFormat.SampleRate, h, PeakDb, 6))),
            new Biquad(BiquadCoefficients.HighPass(AudioFormat.SampleRate, 140)),
            new Biquad(BiquadCoefficients.LowPass(AudioFormat.SampleRate, 9000)),
        ];
        var gain = Math.Pow(10, (excessDb - PeakDb) / 20);
        var random = new Random(3);
        _room.Backend.AddMicrophone("usb", new VirtualSound((ms, _) =>
        {
            var back = _room.Backend.Outputs[0].HeardAt(ms - roomMs);
            foreach (ref var filter in path.AsSpan())
            {
                back = filter.Process(back);
            }

            return (gain * back) + (0.0008 * (random.NextDouble() - 0.5)) + (voice?.Invoke(ms) ?? 0);
        }));
        _room.Voices.Set(new Ambience(), isOn);
        _room.Use(new MicrophoneSetup("m1", "usb", "usb", Speakers: new VoiceSound(1)));
        _room.UntilListening("m1");
        return _room.Bank["m1"]!.Monitor.Howl;
    }

    private double LoudestDb(int lastMs) => 20 * Math.Log10(_room.Backend.Outputs[0].Recording[^(lastMs * 96)..].Max(Math.Abs) + 1e-6);

    /// <summary>Uma melodia assobiada: quase um tom puro, que começa macio e treme um nada.</summary>
    private static Func<double, double> Whistle((double Hertz, double Ms)[] notes) => ms =>
    {
        var at = ms - Start - 300;
        foreach (var (hertz, length) in notes)
        {
            if (at < 0)
            {
                return 0;
            }

            if (at < length)
            {
                var (seconds, edge) = (at / 1000, Math.Min(1, Math.Min(at / 80, (length - at) / 50)));
                var phase = Math.Tau * hertz * (seconds + (0.0025 / 39 * Math.Sin(39 * seconds)) + (0.0015 / 17 * Math.Sin(17 * seconds)));
                return 0.35 * Math.Pow(edge, 1.5) * (Math.Sin(phase) + (0.02 * Math.Sin(2 * phase)));
            }

            at -= length + 40;
        }

        return 0;
    };
}
