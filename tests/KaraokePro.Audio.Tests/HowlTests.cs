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
    public void Assobio_nao_e_cortado() => AssertInnocent(Whistle([(1047, 400), (1175, 400), (1319, 500), (1047, 400), (1568, 800), (1397, 300), (1319, 400), (1175, 700), (1047, 900)]), hushes: 0);

    [Fact]
    public void Assobio_longo_so_perde_um_instante_nas_caixas() => AssertInnocent(Whistle([(1319, 7000)]), hushes: 1);

    [Fact]
    public void Tom_firme_de_um_teclado_so_perde_um_instante_nas_caixas()
        => AssertInnocent(ms => ms < Start + 500 ? 0 : 0.3 * Math.Sin(ms * Math.Tau * 0.88), hushes: 1);

    public void Dispose() => _room.Dispose();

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
