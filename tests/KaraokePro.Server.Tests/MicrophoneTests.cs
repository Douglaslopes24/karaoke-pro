using System.Net;
using System.Text.Json;
using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Microphones;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Microphones;
using KaraokePro.Server.Stage;
using KaraokePro.Tests;

namespace KaraokePro.Server.Tests;

/// <summary>Microfones simulados num servidor de verdade: do cadastro à nota que aparece na tela.</summary>
public sealed class MicrophoneTests : SimulatedRoom
{
    [Fact]
    public async Task Microfone_cadastrado_vale_para_todos_os_aparelhos_e_continua_depois_de_reiniciar()
    {
        Sound.AddMicrophone("mesa", Silence, "Interface de 2 canais", channels: 2, sampleRate: 44_100);
        await using var socket = await Tablet.ConnectAsync("microphones");
        var inputs = (await (await Panel.ConnectAsync("audio-devices")).StateAsync("audio-devices", d => d.GetProperty("inputs").GetArrayLength() == 1)).GetProperty("inputs")[0];
        Assert.Equal(("Interface de 2 canais", 2, 44_100), (inputs.GetProperty("name").GetString(), inputs.GetProperty("channels").GetInt32(), inputs.GetProperty("sampleRate").GetInt32()));

        var first = await AddAsync("mesa");
        var second = await AddAsync("mesa", channel: 1);
        var person = (await Tablet.PostAsync("/api/participants", new { name = "Marina" })).GetProperty("id").GetInt64();
        await Panel.PatchAsync($"/api/microphones/{second}", new { gainDb = 6.5, participantId = person, name = "Vermelho" });
        await Tablet.PatchAsync($"/api/microphones/{second}", new { volume = 40 });

        var seen = (await socket.StateAsync("microphones", s => Count(s) == 2 && Mic(s, second).GetProperty("volume").GetInt32() == 40)).GetProperty("microphones");
        Assert.Equal(["Microfone 1", "Vermelho"], seen.EnumerateArray().Select(m => m.GetProperty("name").GetString()));
        Assert.Equal((1, 6.5, person), (seen[1].GetProperty("channel").GetInt32(), seen[1].GetProperty("gainDb").GetDouble(), seen[1].GetProperty("participantId").GetInt64()));

        // O microfone próprio é um só: passa do vermelho para o outro.
        await Panel.PatchAsync($"/api/microphones/{first}", new { participantId = person });
        Assert.Equal([person, null], Profiles().Select(p => p.ParticipantId));
        await Panel.PatchAsync($"/api/microphones/{first}", new { participantId = (long?)null });

        await StopAsync();
        await StartAsync(sound => sound.AddMicrophone("mesa", Silence, "Interface de 2 canais", channels: 2));
        Assert.Equal([("Microfone 1", 0, 75), ("Vermelho", 1, 40)], Profiles().Select(p => (p.Name, p.Channel, p.Volume)));
        await Panel.DeleteAsync($"/api/microphones/{first}");
        await Panel.DeleteAsync($"/api/microphones/{first}", HttpStatusCode.NotFound);
        Assert.Equal(second, Assert.Single(Profiles()).Id);
    }

    [Fact]
    public async Task Com_o_disco_cheio_ainda_da_para_baixar_o_som_e_calar_um_microfone()
    {
        Sound.AddMicrophone("usb", Silence, "Microfone USB");
        var id = await AddAsync("usb");
        var person = (await Tablet.PostAsync("/api/participants", new { name = "Marina" })).GetProperty("id").GetInt64();
        await Panel.PatchAsync($"/api/microphones/{id}", new { participantId = person });
        Server.Get<SettingsStore>().SaveRest();
        await using var socket = await Tablet.ConnectAsync("sound", "microphones");
        Server.Get<Database>().Write(c => c.Execute("CREATE TRIGGER cheio BEFORE INSERT ON settings BEGIN SELECT RAISE(ABORT, 'sem espaço'); END;"));

        await Tablet.PutAsync("/api/sound/volume", new { music = 15 });
        await Tablet.PatchAsync("/api/settings/mix", new { echo = 0 });
        await Tablet.PatchAsync($"/api/microphones/{id}", new { volume = 0 });
        await socket.StateAsync("sound", s => s.GetProperty("musicVolume").GetInt32() == 15 && s.GetProperty("mix").GetProperty("echo").GetInt32() == 0);
        await socket.StateAsync("microphones", s => Mic(s, id).GetProperty("volume").GetInt32() == 0);
        Server.Get<SettingsStore>().SaveRest();

        // Com espaço de novo, o que estava valendo é gravado, no máximo quando o programa fecha.
        Server.Get<Database>().Write(c => c.Execute("DROP TRIGGER cheio;"));
        await StopAsync();
        await StartAsync(sound => sound.AddMicrophone("usb", Silence, "Microfone USB"));
        var settings = Server.Get<SettingsStore>();
        Assert.Equal((15, 0, 0), (settings.Get<SoundSettings>().MusicVolume, settings.Get<MixSettings>().Echo, Assert.Single(Profiles()).Volume));
    }

    [Fact]
    public async Task Pedidos_que_nao_fazem_sentido_sao_recusados_com_explicacao()
    {
        Sound.AddMicrophone("usb", Silence, "Microfone USB");
        var id = await AddAsync("usb");
        await RefusedAsync(Panel.PostAsync("/api/microphones", new { deviceId = "usb" }, HttpStatusCode.Conflict), "já é o Microfone 1");
        await RefusedAsync(Panel.PostAsync("/api/microphones", new { deviceId = "sumiu" }, HttpStatusCode.Conflict), "não está mais ligado");
        await RefusedAsync(Panel.PatchAsync($"/api/microphones/{id}", new { deviceId = "sumiu" }, HttpStatusCode.Conflict), "não está mais ligado");
        await RefusedAsync(Panel.PatchAsync($"/api/microphones/{id}", new { participantId = 999 }, HttpStatusCode.Conflict), "não encontrado");
        await Panel.PatchAsync($"/api/microphones/{id}", new { gainDb = "alto" }, HttpStatusCode.BadRequest);
        await Panel.PatchAsync("/api/microphones/outro", new { gainDb = 3 }, HttpStatusCode.NotFound);
        await Panel.PostAsync("/api/microphones/outro/calibration", expect: HttpStatusCode.Conflict);

        // Id e medidas são do servidor; ganho e volume ficam dentro do que faz sentido.
        await Panel.PatchAsync($"/api/microphones/{id}", new { id = "trocado", gainDb = 500, volume = -3, delays = Array.Empty<object>() });
        var profile = Assert.Single(Profiles());
        Assert.Equal((id, MicrophoneProfile.HighestGainDb, 0), (profile.Id, profile.GainDb, profile.Volume));

        // Quem opera a festa passa o som, mas não troca o dispositivo; o convidado só escolhe com qual cantar.
        await Tablet.PatchAsync($"/api/microphones/{id}", new { gainDb = 1, monitor = true });
        await RefusedAsync(Tablet.PatchAsync($"/api/microphones/{id}", new { gainDb = 2, Channel = 1 }, HttpStatusCode.Forbidden), "Só um administrador");
        Assert.Equal((1.0, true, 0), (Profiles().Single().GainDb, Profiles().Single().Monitor, Profiles().Single().Channel));
        using var guest = await Server.PairAsync(DeviceRole.Guest, "Convidado", DeviceKind.Phone);
        await guest.PatchAsync($"/api/microphones/{id}", new { volume = 1 }, HttpStatusCode.Forbidden);
        await using var socket = await guest.ConnectAsync("meters");
        await socket.MessageAsync("denied");
    }

    [Fact]
    public async Task Medidores_abrem_o_microfone_e_mostram_a_nota_cantada_ate_ninguem_mais_olhar()
    {
        var voice = new SungVoice(new Sung(StartMs, StartMs + 60_000, 57)) { VibratoCents = 0 };
        Sound.AddMicrophone("usb", new VirtualSound((ms, _) => voice.At(ms)), "Microfone USB");
        var id = await AddAsync("usb");
        Assert.Equal(MicrophoneState.Idle, State(id));

        await using var socket = await Tablet.ConnectAsync("meters", "microphones");
        await Server.UntilAsync(() => State(id) == MicrophoneState.Listening, "o microfone abrir");
        await AdvanceAsync(1500);
        var meter = (await socket.StateAsync("meters", IsSinging))[0];
        Assert.Equal((id, "Lá 3", true, false), (meter.GetProperty("id").GetString(), meter.GetProperty("noteName").GetString(), meter.GetProperty("voice").GetBoolean(), meter.GetProperty("clipped").GetBoolean()));
        Assert.Equal(57, meter.GetProperty("note").GetDouble(), 0.05);
        Assert.InRange(meter.GetProperty("peakDb").GetDouble(), -20, -3);

        // Mais ganho: o medidor sobe na mesma medida, e a nota é a mesma.
        await Panel.PatchAsync($"/api/microphones/{id}", new { gainDb = -12 });
        await AdvanceAsync(1500);
        socket.Forget();
        await AdvanceAsync(500);
        var quieter = (await socket.StateAsync("meters", IsSinging))[0];
        Assert.Equal(meter.GetProperty("levelDb").GetDouble() - 12, quieter.GetProperty("levelDb").GetDouble(), 1.5);
        Assert.Equal(57, quieter.GetProperty("note").GetDouble(), 0.05);

        await socket.SendAsync(new { t = "unsubscribe", topics = new[] { "meters" } });
        await Server.UntilAsync(() => State(id) == MicrophoneState.Idle, "o microfone fechar");
        Assert.Empty(Sound.Inputs);
    }

    [Fact]
    public async Task No_dueto_cada_um_tem_o_seu_microfone_e_uma_queda_nao_troca_ninguem()
    {
        Sound.AddMicrophone("a", Silence, "Microfone A");
        Sound.AddMicrophone("b", Silence, "Microfone B");
        var (first, second) = (await AddAsync("a"), await AddAsync("b"));
        await using var socket = await Tablet.ConnectAsync("microphones");
        var people = new List<object>();
        foreach (var name in new[] { "Marina", "Bia" })
        {
            var person = (await Tablet.PostAsync("/api/participants", new { name })).GetProperty("id").GetInt64();
            people.Add(new { participantId = person, microphoneId = name == "Marina" ? second : null });
        }

        await Tablet.PostAsync("/api/queue", new { songId = Song(), mode = "duet", duet = "together", singers = people });
        var solo = await Tablet.PostAsync("/api/queue", new { songId = Song(), singers = new[] { new { participantId = 1, microphoneId = "não existe" } } });
        Assert.Equal(JsonValueKind.Null, solo.GetProperty("singers")[0].GetProperty("microphoneId").ValueKind);
        await Tablet.PostAsync("/api/stage/play");
        Assert.Equal([second, first], OnStage());
        await UntilStageAsync(StagePhase.Playing);
        await Server.UntilAsync(() => State(first) == MicrophoneState.Listening && State(second) == MicrophoneState.Listening, "os dois abertos");

        Sound.Remove("b");
        await Server.UntilAsync(() => State(second) == MicrophoneState.Missing, "a falta do microfone");
        Assert.Equal([second, first], OnStage());
        Assert.Contains("não está conectado", Mic(await socket.StateAsync("microphones", s => Mic(s, second).GetProperty("state").GetString() == "missing"), second).GetProperty("problem").GetString(), StringComparison.Ordinal);
        await AdvanceAsync(1000);
        Assert.Equal(StagePhase.Playing, Stage.Phase);

        Sound.AddMicrophone("b", Silence, "Microfone B");
        await Server.UntilAsync(() => State(second) == MicrophoneState.Listening, "a volta do microfone");
        await Tablet.PostAsync("/api/stage/stop");
        await Server.UntilAsync(() => State(first) == MicrophoneState.Idle, "os microfones fecharem");
        Assert.Null(Server.Get<MicrophoneService>().OnStage);

        // Na próxima, quem está desligado não é escolhido.
        Sound.Remove("b");
        await Server.UntilAsync(() => State(second) == MicrophoneState.Missing, "a falta do microfone");
        await Tablet.PostAsync("/api/stage/play");
        Assert.Equal([first, first], OnStage());
    }

    [Fact]
    public async Task Atraso_medido_com_bipes_fica_guardado_para_a_saida_em_uso()
    {
        const double Delay = 130;
        Sound.AddMicrophone("usb", new VirtualSound((ms, _) => Sound.Outputs.Count == 0 ? 0 : 0.3 * Sound.Outputs[0].HeardAt(ms - Delay)), "Microfone USB");
        var id = await AddAsync("usb");
        await Panel.PatchAsync("/api/settings/sound", new { outputDelayMs = 40 });
        await using var socket = await Tablet.ConnectAsync("microphones");

        var measuring = Panel.PostAsync($"/api/microphones/{id}/calibration");
        await socket.StateAsync("microphones", s => s.GetProperty("calibrating").GetString() == id);
        await RefusedAsync(Panel.PostAsync($"/api/microphones/{id}/calibration", expect: HttpStatusCode.Conflict), "em andamento");
        var measured = await WhileAdvancingAsync(measuring);
        Assert.Equal(Delay, measured.GetProperty("totalMs").GetDouble(), 4.0);
        var seen = Mic(await socket.StateAsync("microphones", s => s.GetProperty("calibrating").ValueKind == JsonValueKind.Null && Mic(s, id).GetProperty("delay").ValueKind == JsonValueKind.Object), id);
        Assert.Equal("caixa", seen.GetProperty("delay").GetProperty("outputName").GetString());

        // A análise procura a música um pouco antes desse ponto, já contando o ajuste da televisão.
        Assert.Equal(measured.GetProperty("totalMs").GetDouble() - 40 - 20, Server.Get<MicrophoneBank>()[id]!.EchoDelayMs, 0.1);

        // Outro aparelho no lugar: a medida antiga não serve mais.
        Sound.AddMicrophone("outro", Silence, "Outro microfone");
        await Panel.PatchAsync($"/api/microphones/{id}", new { deviceId = "outro" });
        Assert.Equal(("Outro microfone", 0), (Profiles().Single().DeviceName, Profiles().Single().Delays.Count));
        await RefusedAsync(WhileAdvancingAsync(Panel.PostAsync($"/api/microphones/{id}/calibration", expect: HttpStatusCode.Conflict)), "");
    }

    [Fact]
    public async Task Musica_que_comeca_interrompe_a_medicao()
    {
        Sound.AddMicrophone("usb", Silence, "Microfone USB");
        var id = await AddAsync("usb");
        await Tablet.PostAsync("/api/queue", new { songId = Song() });
        var measuring = Panel.PostAsync($"/api/microphones/{id}/calibration", expect: HttpStatusCode.Conflict);
        await Server.UntilAsync(() => State(id) == MicrophoneState.Listening, "o microfone abrir");
        await Tablet.PostAsync("/api/stage/play");
        await RefusedAsync(measuring, "Uma música começou");
        await RefusedAsync(Panel.PostAsync($"/api/microphones/{id}/calibration", expect: HttpStatusCode.Conflict), "Pare a música");
    }

    [Fact]
    public async Task Voz_so_sai_nas_caixas_quando_alguem_liga()
    {
        // Uma voz baixa, que o nivelador deixa passar como veio.
        Sound.AddMicrophone("usb", new VirtualSound((ms, _) => 0.05 * Math.Sin(ms * Math.Tau * 0.44)), "Microfone USB");
        var id = await AddAsync("usb");
        await using var socket = await Tablet.ConnectAsync("meters");
        await Server.UntilAsync(() => State(id) == MicrophoneState.Listening, "o microfone abrir");
        await AdvanceAsync(1000);
        Assert.Equal(0, PeakOfLast(500));

        await Panel.PatchAsync($"/api/microphones/{id}", new { monitor = true, volume = 100, noise = "off", effects = 0 });
        await AdvanceAsync(1000);
        Assert.Equal(0.05f, PeakOfLast(300), 0.003f);
        await Tablet.PatchAsync($"/api/microphones/{id}", new { volume = 50 });
        await AdvanceAsync(1000);
        Assert.Equal(0.0125f, PeakOfLast(300), 0.001f);

        // O tom de cada voz é de quem opera, no painel ou no tablet: em 440 Hz, os médios pesam e os agudos quase nada.
        await Tablet.PatchAsync($"/api/microphones/{id}", new { mid = 12, treble = -12 });
        await AdvanceAsync(1000);
        Assert.InRange(PeakOfLast(300), 0.015, 0.03);

        // Com a voz ligada o microfone fica aberto mesmo sem música nem medidores: alguém pode querer falar.
        await socket.SendAsync(new { t = "unsubscribe", topics = new[] { "meters" } });
        await Task.Delay(400);
        Assert.Equal(MicrophoneState.Listening, State(id));
    }

    [Fact]
    public async Task Microfone_no_mudo_e_avisado_e_o_aviso_some_quando_o_som_volta()
    {
        var isMute = true;
        Sound.AddMicrophone("usb", new VirtualSound((ms, _) => Volatile.Read(ref isMute) ? 0 : 0.1 * Math.Sin(ms)), "Microfone USB");
        var id = await AddAsync("usb");
        await using var socket = await Tablet.ConnectAsync("meters", "microphones");
        await Server.UntilAsync(() => State(id) == MicrophoneState.Listening, "o microfone abrir");
        await AdvanceAsync(5000);
        await socket.StateAsync("microphones", s => Mic(s, id).GetProperty("problem").GetString() == MicrophoneHealth.Mute);
        Volatile.Write(ref isMute, false);
        await AdvanceAsync(500);
        await Server.UntilAsync(() => Mic(JsonSerializer.SerializeToElement(Server.Get<MicrophoneService>().State(), SettingsStore.Json), id).GetProperty("problem").GetString() is null, "o aviso sumir");
    }

    [Fact]
    public async Task Microfonia_e_cortada_e_quem_opera_fica_sabendo()
    {
        // O microfone ouve a caixa, e numa frequência a sala devolve o som mais forte do que ele saiu.
        var room = new Biquad(BiquadCoefficients.Peak(AudioFormat.SampleRate, 900, 18, 6));
        var random = new Random(5);
        Sound.AddMicrophone("usb", new VirtualSound((ms, _) => (0.25 * room.Process(Sound.Outputs[0].HeardAt(ms - 10))) + (0.001 * (random.NextDouble() - 0.5))), "Microfone USB");
        var id = await AddAsync("usb");
        await using var socket = await Tablet.ConnectAsync("meters", "microphones");
        await Panel.PatchAsync($"/api/microphones/{id}", new { monitor = true, volume = 100, noise = "off", effects = 0 });
        for (var i = 0; i < 40 && Server.Get<MicrophoneBank>()[id]?.Monitor.Howl.State.Cuts is not 1; i++)
        {
            await AdvanceAsync(200);
        }

        await socket.StateAsync("meters", s => s.ValueKind == JsonValueKind.Array && s[0].GetProperty("cuts").GetInt32() == 1 && s[0].GetProperty("loweredDb").GetDouble() == 0);
        await socket.StateAsync("microphones", s => Mic(s, id).GetProperty("problem").GetString() == MicrophoneHealth.Howling);
        Assert.InRange(PeakOfLast(200), 0, 0.03);

        // Com a proteção desligada, a mesma sala apita.
        await Tablet.PatchAsync("/api/settings/mix", new { cutsHowl = false });
        await AdvanceAsync(4000);
        Assert.InRange(PeakOfLast(200), 0.15, 1);
    }

    [Fact]
    public void Avisos_de_qualidade_esperam_o_problema_se_repetir_e_somem_quando_ele_passa()
    {
        var health = new MicrophoneHealth();
        var good = new MicrophoneReading(-12, -18, -60, IsClipped: false, IsMute: false, null, null);
        var now = 0.0;
        string? Check(MicrophoneReading reading, double load = 0.01, long dropped = 0, long breaks = 0, HowlState? howl = null)
            => health.Check(reading, howl ?? new HowlState(), load, dropped, breaks, now += 50);
        string? Repeat(int times, MicrophoneReading reading) => times == 1 ? Check(reading) : (Check(reading), Repeat(times - 1, reading)).Item2;

        // O que aconteceu antes de alguém olhar não conta.
        Assert.Null(Check(good, dropped: 90, breaks: 90));
        health = new MicrophoneHealth();

        Assert.Null(Check(good));
        Assert.Null(Check(good with { IsClipped = true }));
        Assert.Equal(MicrophoneHealth.Clipping, Repeat(5, good with { IsClipped = true }));
        Assert.Null(Repeat(100, good));

        Assert.Null(Check(good, breaks: 2));
        Assert.Equal(MicrophoneHealth.Breaking, Check(good, breaks: 3));
        now += 31_000;
        Assert.Null(Check(good, breaks: 3));

        Assert.Equal(MicrophoneHealth.Overloaded, Check(good, dropped: 1, breaks: 3));
        now += 11_000;
        Assert.Null(Check(good, dropped: 1, breaks: 3));
        Assert.Equal(MicrophoneHealth.Overloaded, Check(good, load: 0.95, dropped: 1, breaks: 3));
        Assert.Equal(MicrophoneHealth.Mute, Check(good with { IsMute = true }, dropped: 1, breaks: 3));
        now += 11_000;

        // O corte resolveu: o aviso dura uns segundos. Se a voz foi abaixada, dura até ela voltar.
        Assert.Equal(MicrophoneHealth.Howling, Check(good, dropped: 1, breaks: 3, howl: new HowlState(1, 0, 900, 1)));
        now += 9000;
        Assert.Null(Check(good, dropped: 1, breaks: 3, howl: new HowlState(1, 0, 900, 1)));
        Assert.Equal(MicrophoneHealth.TooClose, Check(good, dropped: 1, breaks: 3, howl: new HowlState(1, 6, 900, 2)));
        now += 9000;
        Assert.Equal(MicrophoneHealth.TooClose, Check(good, dropped: 1, breaks: 3, howl: new HowlState(1, 0.4, 900, 2)));
        Assert.Null(Check(good, dropped: 1, breaks: 3, howl: new HowlState(1, 0, 900, 2)));
    }

    /// <summary>Com o relógio parado não chega som novo, e o medidor cai: vale a leitura feita com som.</summary>
    private static bool IsSinging(JsonElement meters) => meters.ValueKind == JsonValueKind.Array && meters[0].GetProperty("peakDb").GetDouble() > -90 && meters[0].GetProperty("noteName").ValueKind == JsonValueKind.String;

    private static int Count(JsonElement state) => state.GetProperty("microphones").GetArrayLength();

    private static JsonElement Mic(JsonElement state, string id) => state.GetProperty("microphones").EnumerateArray().First(m => m.GetProperty("id").GetString() == id);

    private static async Task RefusedAsync(Task<JsonElement> request, string reason)
        => Assert.Contains(reason, (await request).GetProperty("message").GetString(), StringComparison.Ordinal);

    private IReadOnlyList<MicrophoneProfile> Profiles() => Server.Get<SettingsStore>().Get<MicrophoneSettings>().Microphones;

    protected override void CreateSongs(string folder) => SampleFiles.Wav(Path.Combine(folder, "Ana - Primeira.wav"), 20, hertz: 300);

    private long Song() => SongId("Primeira");
}
