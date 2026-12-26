using System.Text.Json;
using KaraokePro.Audio.Capture;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Scoring;
using KaraokePro.Server.Performances;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Tests;

/// <summary>Duelos em que cada um canta a música inteira na sua vez.</summary>
public sealed class TurnTests : SingingRoom
{
    private long _ana;
    private long _rui;

    [Fact]
    public async Task Com_um_microfone_so_cada_um_canta_na_sua_vez_e_o_duelo_tem_vencedor()
    {
        var microphone = await AddPeopleAsync();
        using var tv = await Server.PairAsync(DeviceRole.Display, "TV", DeviceKind.Tv);
        await using var screen = await tv.ConnectAsync("score", "voice", "stage");
        await Tablet.PatchAsync("/api/settings/stage", new { announceSeconds = 0 });
        await SingAsync("Escala", "duel", null, _ana, _rui);
        var (take, item) = (Stage.Take, Stage.Item!.Id);
        Assert.Equal(0, Stage.Turn);
        Assert.Equal([microphone, null], OnStage());
        Assert.Equal([0], Assert.Single(Judge.State!.Voices).Singers);

        await UntilTurnAsync(1);
        Assert.Equal((take + 1, item, StagePhase.Announcing), (Stage.Take, Stage.Item!.Id, Stage.Phase));
        Assert.Equal([null, microphone], OnStage());
        Assert.Equal(item, Server.Get<QueueRepository>().OnStage()!.Id);

        // Mesmo sem pausa entre as músicas, dá tempo de o microfone trocar de mão.
        await Server.UntilAsync(() => !Stage.Loading, "a música abrir de novo");
        await AdvanceAsync(4000);
        Assert.Equal(StagePhase.Announcing, Stage.Phase);
        await UntilStageAsync(StagePhase.Playing);

        // A nota da primeira pessoa fica na tela, fechada, enquanto a segunda canta.
        await AdvanceAsync(7000);
        var live = await screen.StateAsync("score", s => s.ValueKind == JsonValueKind.Object && s.GetProperty("voices") is var v && v.GetArrayLength() == 2 && v[1].GetProperty("total").ValueKind == JsonValueKind.Number);
        var first = live.GetProperty("voices")[0].GetProperty("total").GetDouble();
        Assert.InRange(first, 90, 100);
        Assert.InRange(live.GetProperty("voices")[1].GetProperty("total").GetDouble(), 35, 75);
        Assert.Equal(1, live.GetProperty("voices")[1].GetProperty("singers")[0].GetInt32());
        Assert.Equal(2, (await tv.GetJsonAsync("/api/stage/melody")).GetProperty("voices").GetArrayLength());
        var trace = await screen.StateAsync("voice", s => s.ValueKind == JsonValueKind.Object && s.GetProperty("take").GetInt64() == take + 1 && s.GetProperty("voices")[1].GetArrayLength() > 30);
        Assert.Equal(0, trace.GetProperty("voices")[0].GetArrayLength());

        var result = await ResultAsync();
        Assert.Equal((SingingMode.Duel, DuetKind.Turns, 0, null), (result.Mode, result.Duet, result.Winner, result.Combined));
        Assert.Equal(first, result.Voices[0].Total);
        Assert.InRange(result.Voices[1].Total!.Value, 40, 75);
        Assert.All(result.Voices, v => Assert.Equal((Confidence.Reliable, 0), (v.Confidence, v.Issues.Count)));
        Assert.Equal([("Ana", 0), ("Rui", 1)], result.Singers.Select(s => (s.Participant.Name, s.Voice!.Value)));

        // É uma apresentação só, com as duas análises, e conta como uma música tocada.
        Assert.Equal(1, Server.Get<PerformanceRepository>().List(new PerformanceQuery()).Total);
        Assert.Equal(1, Server.Get<SongRepository>().Find(result.Song.Id)!.PlayCount);
        Assert.True((await Tablet.PostAsync($"/api/performances/{result.Id}/verify")).GetProperty("matches").GetBoolean());
        Assert.True(AnalysisFile.Read(Server.Get<PerformanceRepository>().Analysis(result.Id)!).InTurns);
        var analysis = (await Tablet.GetJsonAsync($"/api/performances/{result.Id}/analysis")).GetProperty("voices");
        Assert.All(analysis.EnumerateArray(), v => Assert.InRange(v.GetProperty("trace").GetArrayLength() / 3, 150, 260));
        await UntilStageAsync(StagePhase.Idle);
    }

    [Fact]
    public async Task Um_segundo_microfone_ligado_durante_a_chamada_junta_os_dois()
    {
        await AddPeopleAsync();
        await Tablet.PostAsync("/api/queue", new { songId = SongId("Escala"), mode = "duel", singers = new[] { new { participantId = _ana }, new { participantId = _rui } } });
        await Tablet.PostAsync("/api/stage/play");
        await UntilStageAsync(StagePhase.Announcing);
        Assert.Equal(0, Stage.Turn);
        var take = Stage.Take;
        await AddSingerAsync(Sings(FirstPart), "outro");
        await Server.UntilAsync(() => Stage.Turn is null, "o duelo virar simultâneo");
        Assert.Equal(take, Stage.Take);
        await Server.UntilAsync(() => Judge.State!.Voices.Count == 2, "as duas vozes");
    }

    [Fact]
    public async Task Com_o_segundo_microfone_desligado_canta_um_de_cada_vez()
    {
        await AddPeopleAsync();
        var other = await AddSingerAsync(Sings(FirstPart), "outro");
        Sound.Remove("outro");
        await Server.UntilAsync(() => State(other) == MicrophoneState.Missing, "a falta do microfone ser percebida");
        await SingAsync("Escala", "duel", null, _ana, _rui);
        Assert.Equal(0, Stage.Turn);
    }

    [Fact]
    public async Task Fechar_o_programa_na_segunda_vez_guarda_a_nota_do_primeiro_e_devolve_o_duelo_a_fila()
    {
        await AddPeopleAsync();
        await SingAsync("Escala", "duel", null, _ana, _rui);
        await UntilTurnAsync(1);
        await UntilStageAsync(StagePhase.Playing);
        await AdvanceAsync(2000);
        await StopAsync();
        await StartAsync();
        Assert.InRange(Assert.Single(Assert.Single(Server.Get<PerformanceRepository>().List(new PerformanceQuery()).Items).Voices).Total!.Value, 90, 100);
        Assert.Equal(SingingMode.Duel, Assert.Single(Server.Get<QueueRepository>().Waiting()).Mode);
    }

    [Fact]
    public async Task Pedido_um_de_cada_vez_vale_mesmo_com_dois_microfones()
    {
        await AddPeopleAsync();
        await AddSingerAsync(Sings(FirstPart), "outro");
        await SingAsync("Escala", "duel", "turns", _ana, _rui);
        Assert.Equal(0, Stage.Turn);
        Assert.Single(OnStage().OfType<string>());
        Assert.Single(Judge.State!.Voices);
    }

    [Fact]
    public async Task So_ha_vez_quando_ela_faz_diferenca_na_nota()
    {
        await AddPeopleAsync();
        await SingAsync("Sem melodia", "duel", null, _ana, _rui);
        Assert.Null(Stage.Turn);
        await Tablet.PostAsync("/api/stage/stop");
        await Tablet.DeleteAsync("/api/queue");
        await Tablet.PatchAsync("/api/settings/scoring", new { enabled = false });
        await SingAsync("Escala", "duel", null, _ana, _rui);
        Assert.Null(Stage.Turn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Se_o_segundo_desiste_a_nota_do_primeiro_vale(bool hasStarted)
    {
        await AddPeopleAsync();
        await SingAsync("Escala", "duel", null, _ana, _rui);
        await UntilTurnAsync(1);
        if (hasStarted)
        {
            await UntilStageAsync(StagePhase.Playing);
            await AdvanceAsync(9000);
        }

        await Tablet.PostAsync("/api/stage/skip", new { take = Stage.Take });
        Assert.Equal(StagePhase.Results, Stage.Phase);
        var result = await ResultAsync();
        Assert.InRange(Assert.Single(result.Voices).Total!.Value, 90, 100);
        Assert.Equal([0, null], result.Singers.Select(s => s.Voice));
        Assert.Equal((null, null), (result.Winner, result.Unscored));
        Assert.Equal(1, Server.Get<SongRepository>().Find(result.Song.Id)!.PlayCount);
        Assert.Equal([("Ana", 1, 0)], Server.Get<ScoreboardRepository>().Ranking(RankingOrder.Best).Select(r => (r.Participant.Name, r.Scores, r.Duels)));
        Assert.Equal(0, (await Tablet.GetJsonAsync("/api/queue")).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Pular_no_meio_da_primeira_vez_encerra_o_duelo_e_no_final_instrumental_chama_o_segundo()
    {
        await AddPeopleAsync();
        await SingAsync("Escala", "duel", null, _ana, _rui);
        await AdvanceAsync(9000);
        await Tablet.PostAsync("/api/stage/skip", new { take = Stage.Take });
        Assert.Equal(StagePhase.Idle, Stage.Phase);
        Assert.Equal((UnscoredReason.Interrupted, 0), ((await ResultAsync()).Unscored, (await ResultAsync()).Voices.Count));

        await SingAsync("Escala", "duel", null, _ana, _rui);
        await AdvanceAsync(12_400);
        await Tablet.PostAsync("/api/stage/skip", new { take = Stage.Take });
        Assert.Equal((StagePhase.Announcing, 1), (Stage.Phase, Stage.Turn));
        await UntilStageAsync(StagePhase.Playing);
        Assert.Equal(2, (await ResultAsync()).Voices.Count(v => v.Total is not null));
    }

    [Fact]
    public async Task Recomecar_na_segunda_vez_repete_so_o_segundo()
    {
        await AddPeopleAsync();
        await SingAsync("Escala", "duel", null, _ana, _rui);
        await UntilTurnAsync(1);
        await UntilStageAsync(StagePhase.Playing);
        await AdvanceAsync(6000);
        var take = Stage.Take;
        await Tablet.PostAsync("/api/stage/restart");
        Assert.Equal((take + 1, 1), (Stage.Take, Stage.Turn));
        var result = await ResultAsync();
        Assert.InRange(result.Voices[0].Total!.Value, 90, 100);
        Assert.InRange(result.Voices[1].Total!.Value, 40, 75);
        Assert.All(result.Voices, v => Assert.Equal(Confidence.Reliable, v.Confidence));
    }

    [Fact]
    public async Task Parar_a_festa_ou_chamar_outra_na_segunda_vez_guarda_a_nota_do_primeiro()
    {
        await AddPeopleAsync();
        await SingAsync("Escala", "duel", null, _ana, _rui);
        await UntilTurnAsync(1);
        await Tablet.PostAsync("/api/stage/stop");
        await AdvanceAsync(1000);
        await Server.UntilAsync(() => Total() == 1, "a nota da primeira pessoa");

        // Voltou para a fila inteiro: recomeça pela primeira.
        await Tablet.PostAsync("/api/stage/play");
        await UntilStageAsync(StagePhase.Playing);
        Assert.Equal(0, Stage.Turn);
        await UntilTurnAsync(1);
        await UntilStageAsync(StagePhase.Playing);
        var other = (await Tablet.PostAsync("/api/queue", new { songId = SongId("Sem melodia") })).GetProperty("id").GetInt64();
        await Tablet.PostAsync("/api/stage/start", new { itemId = other });
        await AdvanceAsync(1000);
        await Server.UntilAsync(() => Total() == 2, "a nota do segundo duelo");
        Assert.All(Server.Get<PerformanceRepository>().List(new PerformanceQuery()).Items, p => Assert.Equal((1, null), (p.Voices.Count, p.Winner)));

        int Total() => Server.Get<PerformanceRepository>().List(new PerformanceQuery()).Total;
    }

    [Fact]
    public async Task No_mata_mata_o_duelo_em_rodadas_decide_o_confronto_e_as_telas_sabem()
    {
        await AddPeopleAsync();
        using var tv = await Server.PairAsync(DeviceRole.Display, "TV", DeviceKind.Tv);
        await using var screen = await tv.ConnectAsync("scoreboard", "queue");
        var cup = (await Tablet.PostAsync("/api/competitions", new { name = "Copa da sala", kind = "knockout", participants = new[] { _ana, _rui } })).GetProperty("id").GetInt64();
        var before = await screen.StateAsync("scoreboard", s => s.GetProperty("competitions").GetArrayLength() == 1);
        Assert.Equal(JsonValueKind.Null, before.GetProperty("competitions")[0].GetProperty("rounds")[0][0].GetProperty("winnerId").ValueKind);

        await Tablet.PostAsync("/api/queue", new { songId = SongId("Escala"), mode = "duel", singers = new[] { new { participantId = _rui }, new { participantId = _ana } }, competitionId = cup });
        await screen.StateAsync("queue", s => s.GetProperty("items").GetArrayLength() == 1 && s.GetProperty("items")[0].GetProperty("competition").GetProperty("name").GetString() == "Copa da sala");
        await Tablet.PostAsync("/api/stage/play");
        await UntilTurnAsync(1);
        await UntilStageAsync(StagePhase.Playing);
        var result = await ResultAsync();

        // Na ordem do pedido, quem canta bem é o segundo.
        Assert.Equal(("Copa da sala", 1), (result.Competition!.Name, result.Winner));
        var after = await screen.StateAsync("scoreboard", s => s.GetProperty("competitions")[0].GetProperty("endedAt").ValueKind == JsonValueKind.String);
        Assert.Equal("Rui", result.Singers[0].Participant.Name);
        Assert.Equal(_ana, after.GetProperty("competitions")[0].GetProperty("champions")[0].GetProperty("id").GetInt64());
        Assert.True(after.GetProperty("version").GetInt64() > before.GetProperty("version").GetInt64());
    }

    private PerformanceJudge Judge => Server.Get<PerformanceJudge>();

    /// <summary>Um microfone que passa de mão em mão: quem canta primeiro canta bem; depois, bem menos.</summary>
    private async Task<string> AddPeopleAsync()
    {
        Func<double, double> good = At(FirstPart), poor = At(FirstPart, cents: 70, octaves: -1);
        var microphone = await AddSingerAsync(Hears(ms => (Stage is { Turn: { } turn, Item: { } item } && item.Singers[turn].Participant.Id == _rui ? poor : good)(ms)));
        _ana = await AddPersonAsync("Ana");
        _rui = await AddPersonAsync("Rui");
        return microphone;
    }

    private async Task UntilTurnAsync(int turn)
    {
        for (var i = 0; i < 200 && Stage.Turn != turn; i++)
        {
            await StepAsync(200);
            await Task.Delay(5);
        }

        Assert.Equal(turn, Stage.Turn);
    }
}
