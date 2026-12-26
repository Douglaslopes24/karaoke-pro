using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Voice;
using KaraokePro.Tests;

namespace KaraokePro.Audio.Tests;

public sealed class VoiceTests
{
    [Fact]
    public void Cada_nota_da_escala_sai_na_altura_e_na_hora_certas()
    {
        var voice = SungVoice.Scale(500, 400, 100, 48, 52, 55, 60, 64, 67, 72);
        var frames = Analyze(voice.At, 4300);

        var sung = frames.Where(f => voice.NoteAt(f.TimeMs, 60) is not null).ToList();
        Assert.InRange(sung.Count(f => f.HasNote) / (double)sung.Count, 0.97, 1);
        var errors = sung.Where(f => f.HasNote).Select(f => 100 * Math.Abs(f.Note - voice.NoteAt(f.TimeMs)!.Value)).Order().ToList();
        Assert.InRange(errors[errors.Count / 2], 0, 4);
        Assert.InRange(errors[(int)(errors.Count * 0.98)], 0, 20);

        // Nas pausas de 100 ms a voz some e volta: o começo de cada nota aparece perto do instante cantado.
        foreach (var note in voice.Notes)
        {
            var first = frames.First(f => f.TimeMs > note.StartMs - 40 && f.HasNote && Math.Abs(f.Note - note.Note) < 0.6);
            Assert.InRange(first.TimeMs - note.StartMs, -25, 45);
        }

        Assert.DoesNotContain(frames, f => f.TimeMs < 440 && f.IsVoice);
    }

    [Fact]
    public void Quadros_saem_em_intervalos_iguais_e_no_relogio_do_microfone()
    {
        var voice = new SungVoice(new Sung(0, 5000, 57));
        var frames = Analyze(voice.At, 3000, startMs: 1_000_000);

        Assert.All(frames.Zip(frames.Skip(1)), p => Assert.Equal(VoiceFrame.StepMs, p.Second.TimeMs - p.First.TimeMs, 6));
        Assert.InRange(frames[0].TimeMs, 1_000_000, 1_000_100);
        Assert.InRange(frames[^1].TimeMs, 1_002_900, 1_003_000);
    }

    [Fact]
    public void Silencio_chiado_e_batida_nao_viram_voz()
    {
        var random = new Random(4);
        Assert.DoesNotContain(Analyze(_ => 0, 2000), f => f.IsVoice);
        Assert.DoesNotContain(Analyze(_ => 0.05 * (random.NextDouble() - 0.5), 3000), f => f.IsVoice);

        // Palmas: ruído forte e curto, duas vezes por segundo.
        Assert.DoesNotContain(Analyze(ms => 0.8 * (random.NextDouble() - 0.5) * Math.Exp(-(ms % 500) / 15), 3000), f => f.HasNote);
    }

    [Fact]
    public void A_musica_guardada_diz_quao_forte_foi_cada_frequencia()
    {
        var reference = new EchoReference();
        var tone = Signal.Sine(1000, 0.25, 1);
        reference.Mix(new float[2 * AudioFormat.SampleRate], 0);
        reference.Mix(tone, 1000);
        reference.Mix(new float[2 * AudioFormat.SampleRate], 2000);
        Assert.InRange(reference.LoudestDb(1000, 1200, 1900), -12.2, -11.9);
        Assert.InRange(reference.LoudestDb(1000, 500, 1100), -13, -11.9);
        Assert.InRange(reference.LoudestDb(1400, 1200, 1900), -121, -80);
        Assert.InRange(reference.LoudestDb(1000, 200, 900), -121, -100);
        Assert.InRange(reference.LoudestDb(1000, 2100, 2800), -121, -100);

        // Do que ainda não tocou, do que já foi esquecido e do que é agudo demais, nada se sabe.
        Assert.Equal((-120.0, -120.0, -120.0), (reference.LoudestDb(1000, 9000, 9700), reference.LoudestDb(1000, -900, -100), reference.LoudestDb(13_000, 1200, 1900)));
    }

    [Fact]
    public void Musica_alta_vazando_no_microfone_nao_e_voz_e_nao_atrapalha_quem_canta()
    {
        const int Rate = VoiceAnalyzer.SampleRate;
        var music = VoiceDspTests.Music(new Random(8), 14 * Rate);
        var reference = new EchoReference();
        var voice = SungVoice.Scale(8000, 500, 60, 57, 60, 64, 62, 59, 57, 60, 64);

        // As caixas tocam a música; o microfone a ouve 35 ms depois, com um reflexo, quase tão alta quanto a voz.
        double Playing(double ms)
        {
            var at = ms * Rate / 1000;
            var i = (int)at;
            return i >= 0 && i + 1 < music.Length ? music[i] + ((at - i) * (music[i + 1] - music[i])) : 0;
        }

        double Heard(double ms) => voice.At(ms) + (0.9 * Playing(ms - 35)) + (0.4 * Playing(ms - 52));

        var frames = Analyze(Heard, 12_800, reference, Playing);

        // Dois segundos bastam para aprender a sala.
        var only = frames.Where(f => f.TimeMs is > 2000 and < 7900).ToList();
        Assert.InRange(only.Count(f => f.IsVoice) / (double)only.Count, 0, 0.01);
        Assert.InRange(only.Count(f => (f.Flags & VoiceFlags.Music) != 0) / (double)only.Count, 0.8, 1);
        var sung = frames.Where(f => voice.NoteAt(f.TimeMs, 60) is not null).ToList();
        Assert.InRange(sung.Count(f => f.HasNote && Math.Abs(f.Note - voice.NoteAt(f.TimeMs)!.Value) < 0.5) / (double)sung.Count, 0.9, 1);
    }

    [Theory]
    [InlineData(0, 0.9)]
    [InlineData(0.1, 0.9)]
    [InlineData(0.3, 0.3)]
    public void Quem_comeca_junto_com_a_musica_e_ouvido_desde_as_primeiras_notas(double leak, double atFirst)
    {
        // Bastam uns 300 ms de música para saber quanto dela vaza. Se é muito, a voz ainda espera um
        // segundo, até se aprender a descontar.
        var playing = Song(6);
        var voice = SungVoice.Scale(500, 440, 60, 57, 60, 64, 62, 59, 57, 60, 64);

        var frames = Analyze(ms => voice.At(ms) + (leak * playing(ms - 35)), 4600, new EchoReference(), playing);

        Assert.InRange(Heard(frames, voice, 500, 1500), atFirst, 1);
        Assert.InRange(Heard(frames, voice, 1500, 4500), 0.97, 1);
    }

    [Fact]
    public void Nota_nova_da_musica_nao_passa_por_voz()
    {
        // Um acorde parado é descontado num instante, mas não diz nada das notas que vêm depois. É um órgão
        // com timbre de voz, sozinho, a 10 dB de quem canta: se a sala for mal medida, ele parece gente.
        var organ = new[] { 45.0, 52, 57 }.Select(n => new SungVoice(new Sung(0, 1500, n)) { VibratoCents = 0 })
            .Append(SungVoice.Scale(1500, 480, 20, 62, 50, 59, 66, 55, 64, 47, 61, 52, 57, 65, 48)).ToList();
        double Playing(double ms) => organ.Sum(o => o.At(ms)) / 2;

        var frames = Analyze(ms => (0.25 * Playing(ms - 35)) + (0.1 * Playing(ms - 41)), 7400, new EchoReference(), Playing);

        Assert.InRange(frames.Count(f => f.IsVoice) / (double)frames.Count, 0, 0.06);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.0003)]
    public void Microfone_ligado_no_meio_da_musica_aprende_a_sala_de_novo(double hiss)
    {
        var random = new Random(3);
        var playing = Song(12);
        var voice = SungVoice.Scale(8000, 440, 60, 57, 60, 64, 62, 59, 57, 60);
        double Heard(double ms) => voice.At(ms) + (0.5 * playing(ms - 35)) + (0.2 * playing(ms - 52));

        var frames = Analyze(ms => (2 * hiss * (random.NextDouble() - 0.5)) + (ms < 4000 ? 0 : Heard(ms)), 11_600, new EchoReference(), playing);

        var only = frames.Where(f => f.TimeMs is > 5300 and < 7900).ToList();
        Assert.InRange(only.Count(f => f.IsVoice) / (double)only.Count, 0, 0.01);
        Assert.InRange(VoiceTests.Heard(frames, voice, 8000, 11_600), 0.9, 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.1)]
    public void Cantar_a_melodia_que_a_musica_toca_nao_e_tomado_por_vazamento(double leak)
    {
        // O instrumento toca as mesmas notas, cravadas. Quem canta erra uns centésimos, como todo mundo.
        double[] melody = [57, 60, 64, 62, 59, 57, 60, 64, 62, 57];
        var guide = SungVoice.Scale(500, 940, 60, melody);
        var solo = new SungVoice([.. guide.Notes]) { VibratoCents = 0 };
        var voice = new SungVoice([.. guide.Notes]) { VibratoCents = 15 };
        var band = Song(11);
        double Playing(double ms) => (1.2 * solo.At(ms)) + (0.2 * band(ms));

        var frames = Analyze(ms => voice.At(ms, 8) + (leak * Playing(ms - 35)), 10_600, new EchoReference(), Playing);

        Assert.InRange(Heard(frames, voice, 500, 10_500), 0.96, 1);
    }

    [Theory]
    [InlineData(0.125)]
    [InlineData(4)]
    public void Mexer_no_ganho_no_meio_da_musica_nao_atrapalha_a_analise(double after)
    {
        const int Rate = VoiceAnalyzer.SampleRate;
        var music = VoiceDspTests.Music(new Random(8), 12 * Rate);
        var voice = SungVoice.Scale(5000, 460, 60, 57, 60, 64, 62, 59, 57, 60, 64, 62);
        double Playing(double ms) => (int)(ms * Rate / 1000) is >= 0 and var i && i < music.Length ? music[i] : 0;
        double Gain(double ms) => ms < 6000 ? 1 : after;

        var frames = Analyze(ms => Gain(ms) * (voice.At(ms) + (0.5 * Playing(ms - 35))), 11_600, new EchoReference(), Playing, gain: Gain);

        var sung = frames.Where(f => f.TimeMs > 6100 && voice.NoteAt(f.TimeMs, 60) is not null).ToList();
        Assert.InRange(sung.Count(f => f.HasNote && Math.Abs(f.Note - voice.NoteAt(f.TimeMs)!.Value) < 0.5) / (double)sung.Count, 0.95, 1);
        var rest = frames.Where(f => f.TimeMs > 9800).ToList();
        Assert.InRange(rest.Count(f => f.IsVoice) / (double)rest.Count, 0, 0.01);
    }

    [Fact]
    public void Entrada_estourada_e_falha_de_audio_marcam_os_quadros()
    {
        var frames = new List<VoiceFrame>();
        var analyzer = new VoiceAnalyzer(frames.Add);
        var voice = new SungVoice(new Sung(0, 9000, 57));
        for (var ms = 0; ms < 3000; ms += 10)
        {
            // Faltam 300 ms no meio; antes disso, um trecho estoura.
            if (ms is < 1500 or >= 1800)
            {
                analyzer.Process(Block(voice.At, ms), ms, afterBreak: ms == 1800, isClipped: ms is >= 800 and < 900);
            }
        }

        var clipped = frames.Where(f => (f.Flags & VoiceFlags.Clipped) != 0).ToList();
        Assert.InRange(clipped[0].TimeMs, 740, 810);
        Assert.InRange(clipped[^1].TimeMs, 890, 960);
        var resumed = Assert.Single(frames, f => (f.Flags & VoiceFlags.AfterBreak) != 0);
        Assert.InRange(resumed.TimeMs, 1800, 1900);
        Assert.DoesNotContain(frames, f => f.TimeMs is > 1500 and < 1800);
        Assert.All(frames.Where(f => f.TimeMs > 1950), f => Assert.Equal(voice.NoteAt(f.TimeMs)!.Value, f.Note, 0.1));
    }

    [Fact]
    public void Notas_sao_contadas_com_comeco_fim_altura_e_firmeza()
    {
        var voice = new SungVoice(new Sung(300, 1300, 60), new Sung(1300, 2300, 64), new Sung(2600, 3600, 62)) { VibratoCents = 60 };
        var notes = Track(Analyze(voice.At, 4000));

        Assert.Equal(3, notes.Count);
        Assert.All(notes.Zip(voice.Notes), p =>
        {
            Assert.Equal(p.Second.Note, p.First.Note, 0.15);
            Assert.Equal(p.Second.StartMs, p.First.StartMs, 45.0);
            Assert.Equal(p.Second.EndMs, p.First.EndMs, 45.0);

            // Vibrato largo e regular ainda é uma nota firme.
            Assert.InRange(p.First.WobbleCents, 0, 12);
        });
    }

    [Fact]
    public void Nota_que_escorrega_e_menos_firme_que_uma_sustentada()
    {
        // A altura passeia 0,7 semitom para cima e para baixo, devagar demais para ser vibrato.
        var steady = Assert.Single(Track(Analyze(new SungVoice(new Sung(200, 3200, 57)).At, 3400)));
        var drifting = Track(Analyze(new SungVoice(new Sung(200, 3200, 57)) { VibratoCents = 70, VibratoHertz = 0.7 }.At, 3400));

        Assert.InRange(steady.WobbleCents, 0, 8);
        Assert.InRange(drifting.Max(n => n.WobbleCents), 25, 60);
    }

    internal static float[] Block(Func<double, double> signal, double startMs, int milliseconds = 10)
        => [.. Enumerable.Range(0, (int)(milliseconds * AudioFormat.FramesPerMs)).Select(i => (float)signal(startMs + (i / AudioFormat.FramesPerMs)))];

    private static List<SungNote> Track(List<VoiceFrame> frames)
    {
        var tracker = new NoteTracker();
        var notes = frames.Select(f => tracker.Add(f)).Append(tracker.Finish()).OfType<SungNote>().ToList();
        return notes;
    }

    /// <summary>Que parte das notas cantadas num trecho foi reconhecida, na altura certa.</summary>
    private static double Heard(List<VoiceFrame> frames, SungVoice voice, double fromMs, double toMs)
    {
        var sung = frames.Where(f => f.TimeMs >= fromMs && f.TimeMs < toMs && voice.NoteAt(f.TimeMs, 60) is not null).ToList();
        return sung.Count(f => f.HasNote && Math.Abs(f.Note - voice.NoteAt(f.TimeMs)!.Value) < 0.5) / (double)sung.Count;
    }

    /// <summary>Um acompanhamento que já começa tocando.</summary>
    private static Func<double, double> Song(int seconds)
    {
        const int Rate = VoiceAnalyzer.SampleRate;
        var music = VoiceDspTests.Music(new Random(8), seconds * Rate);
        return ms => (int)Math.Floor(ms * Rate / 1000) is >= 0 and var i && i < music.Length ? music[i] : 0;
    }

    private static List<VoiceFrame> Analyze(Func<double, double> signal, double lengthMs, EchoReference? reference = null, Func<double, double>? playing = null, double startMs = 0, Func<double, double>? gain = null)
    {
        var frames = new List<VoiceFrame>();
        var analyzer = new VoiceAnalyzer(frames.Add, reference);
        for (var ms = 0; ms < lengthMs; ms += 10)
        {
            if (reference is not null)
            {
                // A saída anda 30 ms na frente do que se ouve.
                reference.Mix([.. Block(playing!, ms + 30).SelectMany(v => new[] { v, v })], startMs + ms + 30);
            }

            analyzer.Process(Block(signal, ms), startMs + ms, gain: (float)(gain?.Invoke(ms) ?? 1));
        }

        return frames;
    }
}
