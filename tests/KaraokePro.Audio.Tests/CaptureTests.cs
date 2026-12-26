using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Voice;
using KaraokePro.Tests;

namespace KaraokePro.Audio.Tests;

public sealed class CaptureTests : IDisposable
{
    private readonly Room _room = new();

    private double Start => _room.Clock.NowMs;

    [Theory]
    [InlineData(44_100, 1)]
    [InlineData(48_000, 2)]
    [InlineData(16_000, 1)]
    [InlineData(96_000, 4)]
    public void Um_microfone_USB_e_ouvido_no_formato_que_ele_tiver(int sampleRate, int channels)
    {
        var voice = SungVoice.Scale(Start + 500, 400, 80, 55, 60, 64, 67);
        _room.Backend.AddMicrophone("usb", new VirtualSound((ms, _) => voice.At(ms)), "Microfone (USB Audio Device)", channels, sampleRate);
        _room.Use(new MicrophoneSetup("m1", "usb", "Microfone (USB Audio Device)"));
        _room.UntilListening("m1");
        _room.Advance(2500);

        AssertHears("m1", voice);
        var status = _room.Bank.Statuses["m1"];
        Assert.Equal((sampleRate, channels, AudioConnection.Usb), (status.Device!.SampleRate, status.Device.Channels, status.Device.Connection));
        Assert.Null(status.Problem);
    }

    [Fact]
    public void Dois_microfones_USB_ao_mesmo_tempo_nao_se_misturam()
    {
        var ana = SungVoice.Scale(Start + 500, 500, 50, 64, 67, 69, 72);
        var beto = SungVoice.Scale(Start + 600, 700, 90, 45, 48, 52);
        _room.Backend.AddMicrophone("usb1", new VirtualSound((ms, _) => ana.At(ms)), "Microfone (USB Audio Device)", sampleRate: 48_000);
        _room.Backend.AddMicrophone("usb2", new VirtualSound((ms, _) => beto.At(ms)), "Microfone (2- USB Audio Device)", sampleRate: 44_100);
        _room.Use(new MicrophoneSetup("ana", "usb1", "Microfone (USB Audio Device)"), new MicrophoneSetup("beto", "usb2", "Microfone (2- USB Audio Device)"));
        _room.UntilListening("ana", "beto");
        _room.Advance(3000);

        Assert.Equal(2, _room.Backend.Inputs.Count);
        AssertHears("ana", ana);
        AssertHears("beto", beto);
    }

    [Fact]
    public void Interface_com_dois_canais_e_um_dispositivo_e_dois_microfones()
    {
        var ana = SungVoice.Scale(Start + 500, 500, 50, 64, 67, 69, 72);
        var beto = SungVoice.Scale(Start + 600, 700, 90, 45, 48, 52);
        _room.Backend.AddMicrophone("mesa", new VirtualSound((ms, channel) => channel == 0 ? ana.At(ms) : beto.At(ms)), "Interface", channels: 2);
        _room.Use(new MicrophoneSetup("ana", "mesa", "Interface", 0), new MicrophoneSetup("beto", "mesa", "Interface", 1), new MicrophoneSetup("sobra", "mesa", "Interface", 5));
        _room.UntilListening("ana", "beto");
        _room.Advance(3000);

        // Aberta uma vez só: muitas interfaces não aceitam dois donos.
        Assert.Single(_room.Backend.Inputs);
        AssertHears("ana", ana);
        AssertHears("beto", beto);
        Assert.Equal((MicrophoneState.Failed, "Este dispositivo só tem 2 canais; escolha outro canal."), (_room.Bank.Statuses["sobra"].State, _room.Bank.Statuses["sobra"].Problem));
        Assert.Empty(_room.Frames("sobra"));
    }

    [Fact]
    public void Microfone_Bluetooth_com_qualidade_de_telefone_atraso_e_entregas_irregulares()
    {
        // O som chega em pacotes de 60 ms, 180 ms atrasado, com carimbos que tremem.
        var voice = SungVoice.Scale(Start + 680, 500, 80, 57, 60, 62, 64);
        _room.Backend.AddMicrophone("fone", new VirtualSound((ms, _) => voice.At(ms), BurstMs: 60, JitterMs: 8), "Fone (Hands-Free)", sampleRate: 16_000, connection: AudioConnection.Bluetooth);
        _room.Use(new MicrophoneSetup("m1", "fone", "Fone (Hands-Free)"));
        _room.UntilListening("m1");
        _room.Advance(3300);

        AssertHears("m1", voice);
        var frames = _room.Frames("m1");
        Assert.Equal(1, frames.Count(f => (f.Flags & VoiceFlags.AfterBreak) != 0));
        Assert.Equal(0, _room.Bank["m1"]!.Breaks);
        Assert.All(frames.Zip(frames.Skip(1)), p => Assert.InRange(p.Second.TimeMs - p.First.TimeMs, VoiceFrame.StepMs - 1, VoiceFrame.StepMs + 1));
    }

    [Fact]
    public async Task Microfone_desconectado_durante_a_musica_nao_para_nada_e_volta_sozinho()
    {
        var ana = new SungVoice(new Sung(Start + 500, Start + 20_000, 64));
        var beto = new SungVoice(new Sung(Start + 500, Start + 20_000, 50));
        _room.Backend.AddMicrophone("usb1", new VirtualSound((ms, _) => ana.At(ms)), "Microfone A");
        _room.Backend.AddMicrophone("usb2", new VirtualSound((ms, _) => beto.At(ms)), "Microfone B");
        _room.Use(new MicrophoneSetup("ana", "usb1", "Microfone A"), new MicrophoneSetup("beto", "usb2", "Microfone B"));
        _room.UntilListening("ana", "beto");
        await _room.Player.LoadAsync(new PlainSound(VoiceDspTests.Music(new Random(3), 12 * VoiceAnalyzer.SampleRate)));
        _room.Player.Play();
        _room.Advance(3000);

        var cutAt = _room.Clock.NowMs;
        _room.Backend.Remove("usb1");
        Room.Until(() => _room.Bank.Statuses["ana"].State == MicrophoneState.Missing, "a queda aparecer");
        Assert.Equal("Microfone A não está conectado.", _room.Bank.Statuses["ana"].Problem);
        Assert.Equal(MicrophoneState.Listening, _room.Bank.Statuses["beto"].State);
        _room.Advance(3000);

        var backAt = _room.Clock.NowMs;
        _room.Backend.AddMicrophone("usb1", new VirtualSound((ms, _) => ana.At(ms)), "Microfone A");
        _room.UntilListening("ana");
        _room.Advance(3000);

        // Quem ficou não perdeu um quadro sequer; quem caiu tem um buraco marcado, e nada inventado dentro dele.
        var steady = _room.Frames("beto");
        Assert.All(steady.Zip(steady.Skip(1)), p => Assert.Equal(VoiceFrame.StepMs, p.Second.TimeMs - p.First.TimeMs, 3));
        var broken = _room.Frames("ana");
        Assert.DoesNotContain(broken, f => f.TimeMs > cutAt && f.TimeMs < backAt);
        var resumed = broken.First(f => f.TimeMs >= backAt);
        Assert.NotEqual(VoiceFlags.None, resumed.Flags & VoiceFlags.AfterBreak);
        Assert.InRange(broken.Count(f => f.TimeMs > backAt + 200 && Math.Abs(f.Note - 64) < 0.5) / (double)broken.Count(f => f.TimeMs > backAt + 200), 0.99, 1);
        AssertMusicIsWhole(9000);
    }

    [Fact]
    public async Task Analise_que_engasga_alcanca_depois_sem_perder_nada()
    {
        // Um computador ocupado por alguns segundos: a voz espera na fila, e a música que vaza ainda é descontada.
        var voice = SungVoice.Scale(Start + 1000, 700, 100, 64, 67, 69, 72);
        var music = VoiceDspTests.Music(new Random(8), 12 * VoiceAnalyzer.SampleRate);
        _room.Backend.AddMicrophone("usb", new VirtualSound((ms, _) => voice.At(ms) + (0.5 * _room.Backend.Outputs[0].HeardAt(ms - 22))));
        _room.Use(new MicrophoneSetup("m1", "usb", "usb"));
        _room.UntilListening("m1");
        await _room.Player.LoadAsync(new PlainSound(music));
        _room.Player.Play();
        _room.Advance(3000);

        using var stuck = new ManualResetEventSlim(false);
        void Hang(VoiceFrame frame) => stuck.Wait();
        _room.Bank["m1"]!.FrameReady += Hang;
        _room.Backend.Advance(5000);
        _room.Bank["m1"]!.FrameReady -= Hang;
        stuck.Set();
        _room.Advance(1000);

        Assert.Equal(0, _room.Bank["m1"]!.DroppedBlocks);
        var frames = _room.Frames("m1");
        Assert.All(frames.Zip(frames.Skip(1)), p => Assert.Equal(VoiceFrame.StepMs, p.Second.TimeMs - p.First.TimeMs, 3));
        AssertHears("m1", voice, 0.9);
    }

    [Fact]
    public async Task Analise_travada_nao_para_a_musica_nem_a_captura()
    {
        var voice = new SungVoice(new Sung(Start, Start + 60_000, 60));
        _room.Backend.AddMicrophone("usb", new VirtualSound((ms, _) => voice.At(ms)));
        _room.Use(new MicrophoneSetup("m1", "usb", "usb", Speakers: new VoiceSound(0.5f)));
        _room.UntilListening("m1");
        await _room.Player.LoadAsync(new CountingSound(60));
        _room.Player.Play();
        _room.Advance(1000);

        // Quem recebe os quadros trava por mais tempo do que a fila aguenta.
        using var stuck = new ManualResetEventSlim(false);
        void Hang(VoiceFrame frame) => stuck.Wait();
        _room.Bank["m1"]!.FrameReady += Hang;
        var stuckAt = _room.Clock.NowMs;
        _room.Backend.Advance(12_000);
        _room.Bank["m1"]!.FrameReady -= Hang;
        stuck.Set();
        _room.Advance(1000);

        Assert.InRange(_room.Bank["m1"]!.DroppedBlocks, 150, 250);
        AssertMusicIsWhole(14_000);
        var frames = _room.Frames("m1");
        var gap = frames.Zip(frames.Skip(1)).Single(p => p.Second.TimeMs - p.First.TimeMs > 100);
        Assert.NotEqual(VoiceFlags.None, gap.Second.Flags & VoiceFlags.AfterBreak);
        Assert.InRange(gap.Second.TimeMs, stuckAt + 10_000, stuckAt + 12_200);
    }

    [Fact]
    public async Task Musica_e_dois_microfones_ao_mesmo_tempo_com_a_musica_vazando()
    {
        var ana = SungVoice.Scale(Start + 4000, 700, 100, 64, 67, 69, 72);
        var beto = SungVoice.Scale(Start + 4100, 600, 100, 45, 48, 52, 50);
        var music = VoiceDspTests.Music(new Random(8), 9 * VoiceAnalyzer.SampleRate);
        var heard = (double ms, double delay) => _room.Backend.Outputs[0].HeardAt(ms - delay);
        _room.Backend.AddMicrophone("mesa", new VirtualSound((ms, channel) => channel == 0 ? ana.At(ms) + (0.7 * heard(ms, 22)) : beto.At(ms) + (0.5 * heard(ms, 31))), "Interface", channels: 2);
        _room.Use(new MicrophoneSetup("ana", "mesa", "Interface", 0), new MicrophoneSetup("beto", "mesa", "Interface", 1));
        _room.UntilListening("ana", "beto");
        await _room.Player.LoadAsync(new PlainSound(music));
        _room.Player.Play();
        _room.Advance(7400);

        AssertHears("ana", ana, 0.9);
        AssertHears("beto", beto, 0.9);
        foreach (var id in new[] { "ana", "beto" })
        {
            var before = _room.Frames(id).Where(f => f.TimeMs < ana.Notes[0].StartMs - 50 && f.TimeMs > ana.Notes[0].StartMs - 2000).ToList();
            Assert.InRange(before.Count(f => f.IsVoice) / (double)before.Count, 0, 0.01);
        }
    }

    [Theory]
    [InlineData(300, -300)]
    [InlineData(-300, 300)]
    public async Task Caixa_e_microfone_com_relogios_que_se_afastam_nao_tiram_nada_do_lugar(double speaker, double microphone)
    {
        // Em 24 s, 600 partes por milhão somam 14 ms, e numa música inteira passam de um décimo de segundo.
        using var room = new Room(backend =>
        {
            backend.SetDrift("caixa", speaker);
            backend.SetDrift("usb", microphone);
        });
        var voice = SungVoice.Scale(Start + 15_000, 700, 100, 57, 60, 62, 64, 60, 57, 55, 57, 60);
        var music = VoiceDspTests.Music(new Random(8), 26 * VoiceAnalyzer.SampleRate);
        room.Backend.AddMicrophone("usb", new VirtualSound((ms, _) => voice.At(ms) + (0.7 * room.Backend.Outputs[0].HeardAt(ms - 22))));
        room.Use(new MicrophoneSetup("ana", "usb", "usb"));
        room.UntilListening("ana");
        await room.Player.LoadAsync(new PlainSound(music));
        room.Player.Play();
        room.Advance(24_000);

        var frames = room.Frames("ana");
        var alone = frames.Where(f => f.TimeMs > Start + 3000 && f.TimeMs < voice.Notes[0].StartMs - 50).ToList();
        Assert.InRange(alone.Count(f => f.IsVoice) / (double)alone.Count, 0, 0.01);
        var sung = frames.Where(f => voice.NoteAt(f.TimeMs, 20) is not null).ToList();
        Assert.InRange(sung.Count(f => f.HasNote && Math.Abs(f.Note - voice.NoteAt(f.TimeMs)!.Value) < 0.5) / (double)sung.Count, 0.93, 1);

        // O ponto da música que o programa diz é mesmo o que se ouve: a letra e as notas dependem dele.
        var now = Start + 23_900;
        double Heard(int i) => room.Backend.Outputs[0].HeardAt(now - 2000 + i);
        double Song(int i, double error) => music[(int)Math.Round((room.Player.PositionAt(now - 2000 + i).Ms + error) * VoiceAnalyzer.SampleRate / 1000)];
        var best = Enumerable.Range(-40, 81).Select(e => e / 4.0).MaxBy(error => Enumerable.Range(0, 1900).Sum(i => Heard(i) * Song(i, error)));
        Assert.InRange(best, -1, 1);
    }

    [Fact]
    public void Medidor_mostra_nivel_nota_estouro_e_mudo()
    {
        var loud = 0.2;
        var voice = new SungVoice(new Sung(0, 1e9, 69)) { VibratoCents = 0 };
        _room.Backend.AddMicrophone("usb", new VirtualSound((ms, _) => loud * 4 * voice.At(ms)));
        _room.Use(new MicrophoneSetup("m1", "usb", "usb", Gain: 2));
        _room.UntilListening("m1");
        _room.Advance(1000);

        var reading = _room.Bank["m1"]!.Read();
        Assert.InRange(reading.PeakDb, -20, -1);
        Assert.InRange(reading.LevelDb, reading.PeakDb - 15, reading.PeakDb);
        Assert.False(reading.IsClipped);
        Assert.False(reading.IsMute);
        Assert.Equal("Lá 4", Notes.Name(reading.Voice!.Value.Note));
        Assert.Equal(69, reading.Note!.Value.Note, 0.05);

        // O estouro é o da entrada, antes do ganho: abaixar o ganho não conserta.
        loud = 20;
        _room.Bank["m1"]!.Gain = 0.1f;
        _room.Advance(100);
        Assert.True(_room.Bank["m1"]!.Read().IsClipped);
        loud = 0;
        _room.Advance(200);
        _room.Bank["m1"]!.Read();
        _room.Advance(100);
        Assert.False(_room.Bank["m1"]!.Read().IsClipped);
        Assert.False(_room.Bank["m1"]!.Read().IsMute);
        _room.Advance(4000);
        reading = _room.Bank["m1"]!.Read();
        Assert.True(reading.IsMute);
        Assert.False(reading.Voice?.IsVoice);
        Assert.Null(reading.Note);
    }

    [Fact]
    public void Dispositivos_so_ficam_abertos_enquanto_alguem_precisa()
    {
        using var bank = new MicrophoneBank(_room.Backend, _room.Clock, null, Microsoft.Extensions.Logging.Abstractions.NullLogger<MicrophoneBank>.Instance) { CloseAfter = TimeSpan.FromMilliseconds(150) };
        _room.Backend.AddMicrophone("usb", new VirtualSound((_, _) => 0));
        bank.Arrange([new MicrophoneSetup("m1", "usb", "usb")]);
        Room.Until(() => bank.Statuses.GetValueOrDefault("m1")?.State == MicrophoneState.Idle, "o microfone aparecer");
        Assert.Empty(_room.Backend.Inputs);

        var first = bank.Hold();
        var second = bank.Hold();
        Room.Until(() => bank.Statuses["m1"].State == MicrophoneState.Listening, "o microfone abrir");
        first.Dispose();
        first.Dispose();
        Thread.Sleep(300);
        Assert.Single(_room.Backend.Inputs);

        second.Dispose();
        Room.Until(() => _room.Backend.Inputs.Count == 0, "o microfone fechar");
        Room.Until(() => bank.Statuses["m1"].State == MicrophoneState.Idle, "o estado mudar");
    }

    [Fact]
    public void Microfone_que_nao_abre_diz_por_que_e_tenta_de_novo()
    {
        _room.Backend.AddMicrophone("usb", new VirtualSound((_, _) => 0));
        _room.Backend.RefuseToOpen = "Outro programa está usando o dispositivo.";
        _room.Use(new MicrophoneSetup("m1", "usb", "usb"));
        Room.Until(() => _room.Bank.Statuses.GetValueOrDefault("m1")?.State == MicrophoneState.Failed, "a falha aparecer");
        Assert.Equal("Outro programa está usando o dispositivo.", _room.Bank.Statuses["m1"].Problem);

        _room.Backend.RefuseToOpen = null;
        _room.UntilListening("m1");
        Assert.Null(_room.Bank.Statuses["m1"].Problem);
    }

    [Fact]
    public void Aparelho_que_mudou_de_porta_e_reconhecido_pelo_nome_so_sem_duvida()
    {
        AudioDevice Device(string id, string name) => new() { Id = id, Name = name, Direction = AudioDirection.Input };
        MicrophoneSetup[] setups = [new("a", "porta1", "Microfone (USB Audio)"), new("b", "mesa", "Mesa", 0), new("c", "mesa", "Mesa", 1)];

        // Mudou de porta: outro id, o mesmo nome com um número na frente.
        var moved = MicrophoneBank.Match(setups, [Device("porta2", "Microfone (3- USB Audio)"), Device("mesa2", "Mesa")]);
        Assert.Equal(["porta2", "mesa2", "mesa2"], setups.Select(s => moved[s.Id]?.Id));

        // Dois iguais livres: não há como saber qual é qual.
        var doubt = MicrophoneBank.Match(setups, [Device("porta2", "Microfone (3- USB Audio)"), Device("porta3", "Microfone (4- USB Audio)")]);
        Assert.All(setups, s => Assert.Null(doubt[s.Id]));

        // O dispositivo de outro microfone não é tomado, mesmo com o mesmo nome.
        MicrophoneSetup[] twins = [new("a", "porta1", "Microfone (USB Audio)"), new("b", "porta2", "Microfone (2- USB Audio)")];
        var one = MicrophoneBank.Match(twins, [Device("porta2", "Microfone (2- USB Audio)")]);
        Assert.Null(one["a"]);
        Assert.Equal("porta2", one["b"]!.Id);
    }

    [Fact]
    public void Voz_nas_caixas_sai_inteira_e_com_pouco_atraso()
    {
        // Um som que nunca se repete: só coincide consigo mesmo no atraso certo. É baixo o bastante para o
        // nivelador, que segura os gritos, não ter o que fazer.
        var random = new Random(2);
        var parts = Enumerable.Range(0, 24).Select(_ => (Turns: random.Next(200, 3000) + random.NextDouble(), Phase: random.NextDouble())).ToArray();
        double Sound(double ms) => parts.Sum(p => 0.003 * Math.Sin(Math.Tau * ((p.Turns * ms / 1000) + p.Phase)));
        _room.Backend.AddMicrophone("usb", new VirtualSound((ms, _) => Sound(ms)), sampleRate: 44_100);
        _room.Use(new MicrophoneSetup("m1", "usb", "usb", Speakers: new VoiceSound(1)));
        _room.UntilListening("m1");
        _room.Advance(3000);

        // Procura o atraso em que a saída mais se parece com a voz.
        var output = _room.Backend.Outputs[0];
        var from = Start - 2000;
        var original = Enumerable.Range(0, 2400).Select(i => Sound(from + (i / 48.0))).ToArray();
        var best = Enumerable.Range(0, 1000).Select(d => d / 10.0).MaxBy(d => original.Select((v, i) => v * output.HeardAt(from + (i / 48.0) + d)).Sum());
        Assert.InRange(best, 10, 70);

        // Nenhum buraco: a força é a mesma do começo ao fim.
        for (var ms = from; ms < from + 1500; ms += 25)
        {
            var size = Math.Sqrt(Enumerable.Range(0, 1200).Average(i => Math.Pow(output.HeardAt(ms + (i / 48.0)), 2)));
            var expected = Math.Sqrt(Enumerable.Range(0, 1200).Average(i => Math.Pow(Sound(ms - best + (i / 48.0)), 2)));
            Assert.InRange(size / expected, 0.8, 1.2);
        }
    }

    [Theory]
    [InlineData(150)]
    [InlineData(-150)]
    public void Relogios_diferentes_nao_fazem_a_voz_falhar_nem_atrasar(double partsPerMillion)
    {
        var monitor = new VoiceMonitor { Sound = new VoiceSound(1) };
        var (sent, holes, waits) = (0.0, 0, new List<double>());
        var (voice, effects) = (new float[480], new float[480]);
        for (var block = 0; block < 6000; block++)
        {
            // O microfone entrega um pouco mais, ou menos, do que a caixa gasta.
            var next = (block + 1) * 480 * (1 + (partsPerMillion / 1e6));
            var input = Enumerable.Repeat(0f, (int)next - (int)sent).Select((_, i) => (float)Math.Sin((sent + i) * 0.06)).ToArray();
            sent = next;
            foreach (var part in input.Chunk(480))
            {
                monitor.Push(part, block * 10, input.Length);
            }

            Array.Clear(voice);
            monitor.Mix(voice, effects);
            holes += block > 20 && voice.Chunk(96).Any(c => c.All(v => Math.Abs(v) < 1e-4)) ? 1 : 0;
            if (block > 500)
            {
                waits.Add(monitor.WaitMs);
            }
        }

        Assert.Equal(0, holes);
        Assert.InRange(waits.Min(), 5, 25);
        Assert.InRange(waits.Max(), 5, 25);
    }

    public void Dispose() => _room.Dispose();

    private void AssertHears(string id, SungVoice voice, double share = 0.97)
    {
        var frames = _room.Frames(id);
        var sung = frames.Where(f => voice.NoteAt(f.TimeMs, 60) is not null).ToList();
        Assert.InRange(sung.Count, 100, 10_000);
        Assert.InRange(sung.Count(f => f.HasNote && Math.Abs(f.Note - voice.NoteAt(f.TimeMs)!.Value) < 0.3) / (double)sung.Count, share, 1);
    }

    /// <summary>Cada amostra que saiu na caixa é a que devia: nenhum buraco, nenhum pulo.</summary>
    private void AssertMusicIsWhole(double lengthMs)
    {
        var output = _room.Backend.Outputs[0];
        var end = _room.Clock.NowMs;
        // Do que soou há mais de dez segundos o programa não se lembra.
        var lastMs = Math.Min(lengthMs, 10_000);
        var (checkedMs, holes) = (0, 0);
        for (var ms = Math.Ceiling(end - lastMs) + 200; ms < end; ms++)
        {
            var position = _room.Player.PositionAt(ms);
            checkedMs++;
            holes += position.IsMoving ? 0 : 1;
        }

        Assert.InRange(checkedMs, lastMs - 300, lastMs);
        Assert.Equal(0, holes);
        Assert.Equal(lengthMs, _room.Player.PositionAt(end).Ms, 150.0);
        Assert.NotEmpty(output.Recording);
    }
}
