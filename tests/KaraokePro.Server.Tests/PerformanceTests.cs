using System.Net;
using System.Text.Json;
using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Performances;
using KaraokePro.Server.Performances;
using KaraokePro.Server.Stage;
using KaraokePro.Tests;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Server.Tests;

/// <summary>Pessoas simuladas cantando músicas de verdade, da primeira nota ao resultado guardado.</summary>
public sealed class PerformanceTests : SingingRoom
{
    [Fact]
    public async Task A_nota_aparece_durante_a_musica_e_fica_guardada_com_o_que_a_explica()
    {
        await AddSingerAsync(Sings(FirstPart));
        using var tv = await Server.PairAsync(DeviceRole.Display, "TV", DeviceKind.Tv);
        await using var screen = await tv.ConnectAsync("score", "voice", "stage");
        var ana = await AddPersonAsync("Ana");
        await SingAsync("Escala", ana);

        var melody = await tv.GetJsonAsync("/api/stage/melody");
        Assert.Equal(First, Assert.Single(melody.GetProperty("voices").EnumerateArray()).EnumerateArray().Select(n => n.GetProperty("midi").GetInt32()));

        await AdvanceAsync(7000);
        var live = await screen.StateAsync("score", s => s.ValueKind == JsonValueKind.Object && s.GetProperty("voices")[0].GetProperty("total").ValueKind == JsonValueKind.Number);
        Assert.Equal(Stage.Take, live.GetProperty("take").GetInt64());
        Assert.InRange(live.GetProperty("voices")[0].GetProperty("total").GetDouble(), 85, 100);
        Assert.InRange(live.GetProperty("voices")[0].GetProperty("line").GetProperty("score").GetDouble(), 85, 100);
        Assert.Equal(0, live.GetProperty("voices")[0].GetProperty("singers")[0].GetInt32());

        // A voz desenhada cai em cima da nota que se canta naquele ponto.
        var trace = await screen.StateAsync("voice", s => s.ValueKind == JsonValueKind.Object && s.GetProperty("voices")[0].GetArrayLength() > 90);
        var points = trace.GetProperty("voices")[0].EnumerateArray().Select(n => n.GetDouble()).Chunk(3).ToList();
        Assert.InRange(points.Count(p => p[2] == 1) / (double)points.Count, 0.9, 1);
        Assert.All(points.Where(p => p[2] == 1), p => Assert.Equal(FirstPart.NoteAt(p[0]) ?? p[1], p[1], 0.7));

        var result = await ResultAsync();
        var voice = Assert.Single(result.Voices);
        Assert.Equal((Confidence.Reliable, 0), (voice.Confidence, voice.Issues.Count));
        Assert.InRange(voice.Total!.Value, 92, 100);
        Assert.Equal(("Escala", "Ana", 0), (result.Song.Title, result.Singers.Single().Participant.Name, result.Singers.Single().Voice));
        Assert.Equal(StagePhase.Results, Stage.Phase);
        Assert.Equal("Escala", Stage.Item!.Song.Title);
        await screen.StateAsync("score", s => s.ValueKind == JsonValueKind.Object && s.GetProperty("result").ValueKind == JsonValueKind.Object);
        await screen.EventAsync("performance");

        // A comparação completa, para o gráfico.
        var analysis = (await Tablet.GetJsonAsync($"/api/performances/{result.Id}/analysis")).GetProperty("voices")[0];
        Assert.Equal(24, analysis.GetProperty("notes").GetArrayLength());
        Assert.All(analysis.GetProperty("notes").EnumerateArray(), n => Assert.InRange(n.GetProperty("cents").GetDouble(), -25, 25));
        Assert.Equal(["lala lala lala lala", "lele lele lele lele", "lili lili lili lili"], analysis.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("text").GetString()));
        Assert.InRange(analysis.GetProperty("trace").GetArrayLength() / 3, 150, 260);

        // Refazer a conta a partir das medidas dá exatamente a mesma nota.
        Assert.True((await Tablet.PostAsync($"/api/performances/{result.Id}/verify")).GetProperty("matches").GetBoolean());

        await UntilStageAsync(StagePhase.Idle);
        var history = await Tablet.GetJsonAsync($"/api/performances?participant={ana}");
        Assert.Equal(result.Id, Assert.Single(history.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt64());
        Assert.Equal(0, (await Tablet.GetJsonAsync("/api/performances?participant=999")).GetProperty("total").GetInt32());
        await Tablet.PostAsync("/api/performances/999/verify", expect: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Com_ninguem_cantando_a_musica_que_vaza_da_caixa_nao_vira_nota()
    {
        await AddSingerAsync(Listens(0.4));
        await SingAsync("Escala", await AddPersonAsync("Ana"));
        var result = await ResultAsync();
        var voice = Assert.Single(result.Voices);
        Assert.Null(voice.Total);
        Assert.Equal((Confidence.Unreliable, ScoreIssue.TooLittleVoice), (voice.Confidence, voice.Issues[0]));

        // A tela explica por que não houve nota, e a festa segue mais depressa.
        Assert.Equal(StagePhase.Results, Stage.Phase);
        await AdvanceAsync(8000);
        Assert.Equal(StagePhase.Idle, Stage.Phase);
    }

    [Fact]
    public async Task Voz_nas_caixas_com_todos_os_efeitos_nao_muda_a_nota()
    {
        var id = await AddSingerAsync(Sings(FirstPart));
        var ana = await AddPersonAsync("Ana");
        await SingAsync("Escala", ana);
        var plain = await ResultAsync();
        await UntilStageAsync(StagePhase.Idle);

        // Eco, reverb, tom e redução de ruído no talo, e o microfone ouvindo tudo isso de volta.
        await Panel.PatchAsync($"/api/microphones/{id}", new { monitor = true, volume = 100, bass = 6, mid = -6, treble = 12, noise = "strong", effects = 100 });
        await Tablet.PatchAsync("/api/settings/mix", new { echo = 80, echoRepeats = 60, reverb = 90, reverbSeconds = 4, bass = 6, treble = 6, equalizer = new[] { 6, 3, 0, -3, 0, 3, 6 } });
        await SingAsync("Escala", ana);
        await AdvanceAsync(3000);
        Assert.InRange(PeakOfLast(500), 0.3, 1);
        var dressed = await ResultAsync();
        Assert.Equal((Confidence.Reliable, 0), (dressed.Voices[0].Confidence, dressed.Voices[0].Issues.Count));
        Assert.Equal(plain.Voices[0].Total!.Value, dressed.Voices[0].Total!.Value, 1.0);
    }

    [Fact]
    public async Task No_duelo_cada_um_tem_a_propria_nota_e_vence_quem_canta_melhor()
    {
        // Obrigatório 6: duas pessoas ao mesmo tempo, cada microfone ouvindo um pouco da outra.
        Func<double, double> ana = At(FirstPart), rui = At(FirstPart, cents: 70, octaves: -1);
        await AddSingerAsync(Hears(ms => ana(ms) + (0.05 * rui(ms))), "a");
        await AddSingerAsync(Hears(ms => rui(ms) + (0.05 * ana(ms))), "b");
        await SingAsync("Escala", "duel", null, await AddPersonAsync("Ana"), await AddPersonAsync("Rui"));
        var result = await ResultAsync();
        Assert.InRange(result.Voices[0].Total!.Value, 90, 100);
        Assert.InRange(result.Voices[1].Total!.Value, 40, 75);
        Assert.InRange(result.Voices[1].Criteria.Rhythm!.Value, 80, 100);
        Assert.Equal((0, null, "0,1"), (result.Winner, result.Combined, string.Join(',', result.Singers.Select(s => s.Voice))));
    }

    [Fact]
    public async Task Alternando_cada_um_so_responde_pelas_suas_linhas()
    {
        // Obrigatório 7: um canta duas linhas enquanto o outro espera, e a vez passa.
        await AddSingerAsync(Sings(Lines(FirstPart, 0, 1)), "a");
        await AddSingerAsync(Sings(Lines(FirstPart, 2)), "b");
        await SingAsync("Escala", "duet", "alternating", await AddPersonAsync("Ana"), await AddPersonAsync("Rui"));
        Assert.Equal([16, 8], Server.Get<PerformanceJudge>().Melody!.Value.Lanes.Select(l => l.Passages.Sum(p => p.Notes.Count)));
        var result = await ResultAsync();
        Assert.All(result.Voices, v => Assert.InRange(v.Total!.Value, 88, 100));
        Assert.InRange(result.Combined!.Value, result.Voices.Min(v => v.Total!.Value), result.Voices.Max(v => v.Total!.Value));
    }

    [Fact]
    public async Task Com_duas_partes_escritas_cada_microfone_segue_a_sua()
    {
        await AddSingerAsync(Sings(FirstPart), "a");
        await AddSingerAsync(Sings(FirstPart), "b");
        await SingAsync("Duas vozes", "duet", "parts", await AddPersonAsync("Ana"), await AddPersonAsync("Rui"));
        var result = await ResultAsync();

        // Rui cantou bem, mas a parte da Ana.
        Assert.InRange(result.Voices[0].Total!.Value, 90, 100);
        Assert.InRange(result.Voices[1].Total!.Value, 0, 35);
    }

    [Fact]
    public async Task Dois_no_mesmo_microfone_recebem_uma_nota_so()
    {
        await AddSingerAsync(Sings(FirstPart));
        await SingAsync("Escala", "duet", "together", await AddPersonAsync("Ana"), await AddPersonAsync("Rui"));
        Assert.Equal([0, 1], Server.Get<PerformanceJudge>().State!.Voices.Single().Singers);
        var result = await ResultAsync();
        Assert.Single(result.Voices);
        Assert.Equal([0, 0], result.Singers.Select(s => s.Voice));
        Assert.Null(result.Combined);
    }

    [Fact]
    public async Task Microfone_que_cai_no_meio_marca_a_nota_e_nao_prejudica_o_outro()
    {
        // Obrigatório 5, agora com a nota.
        await AddSingerAsync(Sings(FirstPart), "a");
        var second = await AddSingerAsync(Sings(FirstPart), "b");
        await SingAsync("Escala", "duel", null, await AddPersonAsync("Ana"), await AddPersonAsync("Rui"));
        await AdvanceAsync(3000);
        Sound.Remove("b");
        await Server.UntilAsync(() => State(second) == Audio.Capture.MicrophoneState.Missing, "a falta do microfone");
        await AdvanceAsync(3500);
        Sound.AddMicrophone("b", Sings(FirstPart), "b");
        await Server.UntilAsync(() => State(second) == Audio.Capture.MicrophoneState.Listening, "a volta do microfone");
        var result = await ResultAsync();
        Assert.Equal((Confidence.Reliable, 0), (result.Voices[0].Confidence, result.Voices[0].Issues.Count));
        Assert.InRange(result.Voices[0].Total!.Value, 90, 100);
        Assert.NotEqual(Confidence.Reliable, result.Voices[1].Confidence);
        Assert.Contains(ScoreIssue.MissingSound, result.Voices[1].Issues);
    }

    [Fact]
    public async Task Num_computador_ocupado_a_nota_espera_a_voz_que_ja_foi_captada()
    {
        var id = await AddSingerAsync(Sings(FirstPart));
        await SingAsync("Escala", await AddPersonAsync("Ana"));
        await AdvanceAsync(10_000);

        // A análise engasga no meio da última linha e só volta três segundos depois de a música acabar.
        using var stuck = new ManualResetEventSlim(false);
        void Hang(VoiceFrame frame) => stuck.Wait();
        var microphone = Server.Get<MicrophoneBank>()[id]!;
        microphone.FrameReady += Hang;
        for (var i = 0; i < 100 && Stage.Phase == StagePhase.Playing; i++)
        {
            Sound.Advance(100);
            await Task.Delay(5);
        }

        Sound.Advance(3000);
        await Task.Delay(300);
        var (phase, early) = (Stage.Phase, Server.Get<PerformanceJudge>().State!.Result);
        microphone.FrameReady -= Hang;
        stuck.Set();
        Assert.Equal((StagePhase.Results, null), (phase, early));
        var voice = Assert.Single((await ResultAsync()).Voices);
        Assert.Equal((Confidence.Reliable, 0), (voice.Confidence, voice.Issues.Count));
        Assert.InRange(voice.Total!.Value, 90, 100);
    }

    [Fact]
    public async Task Pausar_nao_muda_a_nota_e_pular_ou_voltar_um_trecho_fica_registrado()
    {
        await AddSingerAsync(Sings(FirstPart));
        var ana = await AddPersonAsync("Ana");
        await SingAsync("Escala", ana);
        await AdvanceAsync(4000);
        await Tablet.PostAsync("/api/stage/pause");
        await AdvanceAsync(2000);
        await Tablet.PostAsync("/api/stage/play");
        var paused = Assert.Single((await ResultAsync()).Voices);
        Assert.Equal((Confidence.Reliable, 0), (paused.Confidence, paused.Issues.Count));
        Assert.InRange(paused.Total!.Value, 88, 100);

        await UntilStageAsync(StagePhase.Idle);
        await SingAsync("Escala", ana);
        await AdvanceAsync(4000);
        await SeekAsync(8000);
        Assert.Contains(ScoreIssue.SongSkipped, Assert.Single((await ResultAsync()).Voices).Issues);

        await UntilStageAsync(StagePhase.Idle);
        await SingAsync("Escala", ana);
        await AdvanceAsync(6000);
        await SeekAsync(1000);
        var repeated = Assert.Single((await ResultAsync()).Voices);
        Assert.Equal([ScoreIssue.SongRepeated], repeated.Issues);
        Assert.Equal(Confidence.Flagged, repeated.Confidence);
    }

    [Fact]
    public async Task Recomecar_zera_tudo_e_vale_so_a_segunda_vez()
    {
        // Na primeira vez ela canta bem errado; na segunda, certo.
        Func<double, double> good = At(FirstPart), bad = At(FirstPart, cents: 300);
        var isGood = false;
        await AddSingerAsync(Hears(ms => (Volatile.Read(ref isGood) ? good : bad)(ms)));
        await SingAsync("Escala", await AddPersonAsync("Ana"));
        await AdvanceAsync(8000);
        var take = Stage.Take;
        await Tablet.PostAsync("/api/stage/restart");
        Volatile.Write(ref isGood, true);
        var result = await ResultAsync();
        Assert.Equal(take + 1, Stage.Take);
        var voice = Assert.Single(result.Voices);
        Assert.Equal((Confidence.Reliable, 0), (voice.Confidence, voice.Issues.Count));
        Assert.InRange(voice.Total!.Value, 90, 100);
        Assert.Equal(1, (await Tablet.GetJsonAsync("/api/performances")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Pular_o_final_instrumental_da_nota_e_pular_antes_disso_nao()
    {
        await AddSingerAsync(Sings(FirstPart));
        var ana = await AddPersonAsync("Ana");
        await SingAsync("Escala", ana);
        await AdvanceAsync(12_400);
        await Tablet.PostAsync("/api/stage/skip");
        Assert.Equal(StagePhase.Results, Stage.Phase);
        Assert.InRange(Assert.Single((await ResultAsync()).Voices).Total!.Value, 88, 100);

        // Tocou mais da metade: conta como cantada, sem nota.
        await UntilStageAsync(StagePhase.Idle);
        await SingAsync("Escala", ana);
        await AdvanceAsync(9000);
        await Tablet.PostAsync("/api/stage/skip");
        Assert.Equal(StagePhase.Idle, Stage.Phase);
        var interrupted = await ResultAsync();
        Assert.Equal((UnscoredReason.Interrupted, 0), (interrupted.Unscored, interrupted.Voices.Count));

        // Mal começou: nem aparece no histórico.
        await SingAsync("Escala", ana);
        await AdvanceAsync(1500);
        await Tablet.PostAsync("/api/stage/skip");
        await AdvanceAsync(2000);
        Assert.Equal(2, (await Tablet.GetJsonAsync("/api/performances")).GetProperty("total").GetInt32());
        Assert.Null(Server.Get<PerformanceJudge>().State);
    }

    [Fact]
    public async Task Musica_que_o_computador_cortou_nao_vira_nota_baixa()
    {
        await AddSingerAsync(Sings(FirstPart));
        SampleFiles.CutShort(Path.Combine(Server.Music, "Banda - Escala.wav"), 9);
        await SingAsync("Escala", await AddPersonAsync("Ana"));
        await AdvanceAsync(8500);
        await Server.UntilAsync(() => Server.Get<SongPlayer>().Error is not null, "o fim das tentativas", 20_000);
        var interrupted = await ResultAsync();
        Assert.Equal((UnscoredReason.Interrupted, 0), (interrupted.Unscored, interrupted.Voices.Count));
        Assert.Contains("parou de ser lido", Stage.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nota_que_nao_pode_ser_gravada_espera_e_aparece_depois()
    {
        await AddSingerAsync(Sings(FirstPart));
        await SingAsync("Escala", await AddPersonAsync("Ana"));
        var judge = Server.Get<PerformanceJudge>();
        await AdvanceAsync(Stage.DurationMs - Stage.Position!.Ms - 1000);
        using (var other = new SqliteConnection($"Data Source={Server.Get<Database>().FilePath};Pooling=False"))
        {
            // Outro programa segura o banco bem na hora em que a música acaba e a nota fecha.
            other.Open();
            other.Execute("BEGIN IMMEDIATE");
            await AdvanceAsync(3000);
            await Server.UntilAsync(() => judge.State is { HasFailed: true }, "o aviso de que não gravou", 30_000);
            Assert.Null(judge.State!.Result);
        }

        await AdvanceAsync(5000);
        await Server.UntilAsync(() => judge.State is { HasFailed: false, Result: not null }, "a nota gravada");
        Assert.InRange(judge.State!.Result!.Voices.Single().Total!.Value, 90, 100);
        Assert.Equal(1, (await Tablet.GetJsonAsync("/api/performances")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Apresentacao_encerrada_sai_da_memoria()
    {
        await AddSingerAsync(Sings(FirstPart));
        await SingAsync("Escala", await AddPersonAsync("Ana"));
        // Quem segura a apresentação inteira, com as vozes, segura também o pedido dela.
        var item = new WeakReference(Stage.Item);
        await ResultAsync();
        await UntilStageAsync(StagePhase.Idle);
        await Server.UntilAsync(
            () =>
            {
                GC.Collect();
                return !item.IsAlive;
            },
            "a apresentação ser esquecida");
    }

    [Fact]
    public async Task Sem_melodia_sem_microfone_ou_desligada_nao_ha_nota_e_o_motivo_aparece()
    {
        var ana = await AddPersonAsync("Ana");
        Assert.Equal(UnscoredReason.NoMicrophone, await ReasonAsync("Escala", ana));
        await AddSingerAsync(Sings(FirstPart));
        Assert.Equal(UnscoredReason.NoReference, await ReasonAsync("Sem melodia", ana));
        await Tablet.PatchAsync("/api/settings/scoring", new { enabled = false });
        Assert.Equal(UnscoredReason.Disabled, await ReasonAsync("Escala", ana));

        var history = (await Tablet.GetJsonAsync("/api/performances")).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["disabled", "noReference", "noMicrophone"], history.Select(p => p.GetProperty("unscored").GetString()));
        await Tablet.SendAsync(HttpMethod.Get, $"/api/performances/{history[0].GetProperty("id").GetInt64()}/analysis", expect: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Regras_mais_exigentes_mudam_a_nota_e_ficam_guardadas_com_ela()
    {
        await AddSingerAsync(Sings(FirstPart, cents: 40));
        var ana = await AddPersonAsync("Ana");
        await SingAsync("Escala", ana);
        var normal = await ResultAsync();
        await UntilStageAsync(StagePhase.Idle);

        await Tablet.PatchAsync("/api/settings/scoring", new { pitchTolerance = 20 });
        await SingAsync("Escala", ana);
        var strict = await ResultAsync();
        Assert.InRange(strict.Voices[0].Total!.Value, 40, normal.Voices[0].Total!.Value - 5);

        // Cada nota se confere com as regras do dia dela.
        foreach (var performance in new[] { normal, strict })
        {
            Assert.True((await Tablet.PostAsync($"/api/performances/{performance.Id}/verify")).GetProperty("matches").GetBoolean());
        }
    }

    [Fact]
    public async Task Referencia_danificada_nao_impede_a_musica_de_tocar()
    {
        await AddSingerAsync(Sings(FirstPart));
        var ana = await AddPersonAsync("Ana");
        Server.Get<Database>().Write(c => c.Execute("UPDATE song_references SET data = '{}'"));
        await SingAsync("Escala", ana);
        Assert.Equal(UnscoredReason.NoReference, (await ResultAsync()).Unscored);
    }

    private async Task SeekAsync(double ms)
    {
        await Tablet.PostAsync("/api/stage/seek", new { positionMs = ms });
        for (var i = 0; i < 200 && Math.Abs((Stage.Position?.Ms ?? -1) - ms) > 1; i++)
        {
            await AdvanceAsync(20);
        }
    }

    private async Task<UnscoredReason?> ReasonAsync(string title, long person)
    {
        await SingAsync(title, person);
        var live = Server.Get<PerformanceJudge>().State!;
        Assert.Equal((Stage.Take, null), (live.Take, live.Result));
        var result = await ResultAsync();
        await UntilStageAsync(StagePhase.Idle);
        Assert.Equal(live.Unscored, result.Unscored);
        return result.Unscored;
    }
}
