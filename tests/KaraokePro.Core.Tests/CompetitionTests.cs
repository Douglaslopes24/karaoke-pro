using KaraokePro.Core.Competitions;
using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Tests;

namespace KaraokePro.Core.Tests;

public sealed class CompetitionTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly Database _database;
    private readonly SongRepository _songs;
    private readonly ParticipantRepository _people;
    private readonly PerformanceRepository _history;
    private readonly QueueRepository _queue;
    private readonly CompetitionRepository _competitions;
    private readonly IReadOnlyList<long> _ids;
    private readonly long _ana;
    private readonly long _bia;
    private readonly long _caio;
    private readonly long _dora;

    public CompetitionTests()
    {
        _database = _folder.CreateDatabase();
        _songs = new SongRepository(_database);
        _ids = Samples.Fill(_songs);
        _people = new ParticipantRepository(_database);
        _history = new PerformanceRepository(_database, _songs);
        _queue = new QueueRepository(_database, _songs);
        _competitions = new CompetitionRepository(_database);
        _ana = _people.Add("Ana", "t").Id;
        _bia = _people.Add("Bia", "t").Id;
        _caio = _people.Add("Caio", "t").Id;
        _dora = _people.Add("Dora", "t").Id;
    }

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(2, 1, 0)]
    [InlineData(3, 2, 1)]
    [InlineData(4, 2, 0)]
    [InlineData(5, 3, 3)]
    [InlineData(6, 3, 2)]
    [InlineData(8, 3, 0)]
    [InlineData(32, 5, 0)]
    public void A_chave_da_folga_aos_primeiros_e_nunca_a_duas_pessoas_do_mesmo_confronto(int people, int rounds, int byes)
    {
        var drawn = People(people);
        var bracket = Bracket.Build(drawn, new Dictionary<(int, int), Decision>());

        Assert.Equal(rounds, bracket.Count);
        Assert.Single(bracket[^1]);
        Assert.Equal(drawn.Select(p => p.Id), bracket[0].SelectMany(m => new[] { m.First, m.Second }).OfType<Participant>().Select(p => p.Id).Order());
        var resting = bracket[0].Where(m => m.Second is null).ToList();
        Assert.Equal(drawn.Take(byes).Select(p => p.Id), resting.Select(m => m.First!.Id).Order());
        Assert.All(resting, m => Assert.Equal((m.First!.Id, false), (m.WinnerId, m.IsOpen)));

        // Quem folgou já aparece na fase seguinte, e as folgas se dividem entre os dois lados da chave.
        if (rounds > 1)
        {
            Assert.Equal(byes, bracket[1].SelectMany(m => new[] { m.First, m.Second }).Count(p => p is not null));
            var half = bracket[0].Count / 2;
            Assert.InRange(bracket[0].Take(half).Count(m => m.Second is null) - bracket[0].Skip(half).Count(m => m.Second is null), -1, 1);
        }
    }

    [Fact]
    public void Quem_vence_segue_na_chave_e_um_resultado_desfeito_leva_os_seguintes()
    {
        var drawn = People(4);
        var decided = new Dictionary<(int, int), Decision> { [(0, 0)] = Won(1), [(0, 1)] = Won(3), [(1, 0)] = Won(3) };
        var bracket = Bracket.Build(drawn, decided);
        Assert.Equal((1, 4), (bracket[0][0].First!.Id, bracket[0][0].Second!.Id));
        Assert.Equal((1, 3, 3), (bracket[1][0].First!.Id, bracket[1][0].Second!.Id, bracket[1][0].WinnerId));

        decided.Remove((0, 1));
        bracket = Bracket.Build(drawn, decided);
        Assert.True(bracket[0][1].IsOpen);
        Assert.Equal((1, null, null), (bracket[1][0].First!.Id, bracket[1][0].Second?.Id, bracket[1][0].WinnerId));

        static Decision Won(long who) => new(who, null, new Dictionary<long, double?>());
    }

    [Fact]
    public void Pontos_corridos_somam_as_primeiras_notas_e_acabam_quando_todos_cantaram()
    {
        var league = League(2, _ana, _bia);
        Solo(league, _ana, 0, 80);
        Solo(league, _bia, 0, 90);
        Solo(league, _ana, 1, 75.5);
        var half = _competitions.Find(league)!;
        Assert.Equal([(1, "Ana", 155.5), (2, "Bia", 90)], half.Standings.Select(s => (s.Position, s.Participant.Name, s.Points)));
        Assert.Equal([("Evidências", 80), ("Fio de Cabelo", 75.5)], half.Standings[0].Scores.Select(s => (s.Title, s.Total)));
        Assert.Null(half.EndedAt);
        Assert.Empty(half.Champions);

        // A terceira da Ana não conta, por melhor que seja.
        Solo(league, _ana, 2, 100);
        Assert.Equal(155.5, _competitions.Find(league)!.Standings[0].Points);

        Solo(league, _bia, 3, 65.5);
        var final = _competitions.Find(league)!;
        Assert.NotNull(final.EndedAt);
        Assert.Equal([(1, "Ana"), (1, "Bia")], final.Standings.Select(s => (s.Position, s.Participant.Name)));
        Assert.Equal(["Ana", "Bia"], final.Champions.Select(p => p.Name));

        // Depois de encerrada, nada mais entra.
        Assert.Null(Solo(league, _bia, 4, 100).Competition);
        Assert.Equal(155.5, _competitions.Find(league)!.Standings[1].Points);
    }

    [Fact]
    public void Nota_com_ressalva_ou_de_duas_pessoas_nao_vale_e_apagar_devolve_a_vez()
    {
        var league = League(1, _ana, _bia);
        Add(league, SingingMode.Solo, [Samples.Voice(99) with { Confidence = Confidence.Flagged, Issues = [ScoreIssue.Distorted] }], (_ana, 0));
        Add(league, SingingMode.Duet, [Samples.Voice(98)], (_ana, 0), (_bia, 0));
        Assert.All(_competitions.Find(league)!.Standings, s => Assert.Equal((0, 0), (s.Points, s.Scores.Count)));

        var wrong = Solo(league, _ana, 0, 70);
        _history.Delete(wrong.Id);
        Assert.Empty(_competitions.Find(league)!.Standings[0].Scores);

        // Um dueto em que cada um tem o seu microfone vale para os dois.
        Add(league, SingingMode.Duet, [Samples.Voice(60), Samples.Voice(65)], (_ana, 0), (_bia, 1));
        Assert.Equal([("Bia", 65), ("Ana", 60)], _competitions.Find(league)!.Standings.Select(s => (s.Participant.Name, s.Points)));
        Assert.NotNull(_competitions.Find(league)!.EndedAt);
    }

    [Fact]
    public void Nos_pontos_corridos_da_para_entrar_e_sair_no_meio()
    {
        var league = League(1, _ana, _bia);
        Assert.Throws<CompetitionException>(() => _competitions.Withdraw(league, _bia));
        Assert.Equal(3, _competitions.Enroll(league, _caio)!.Standings.Count);
        Assert.Equal(3, _competitions.Enroll(league, _caio)!.Standings.Count);
        Assert.Throws<CompetitionException>(() => _competitions.Enroll(league, 999));

        // Só falta o Caio. Se ele desiste, acabou.
        Solo(league, _ana, 0, 80);
        Solo(league, _bia, 0, 70);
        var ended = _competitions.Withdraw(league, _caio)!;
        Assert.NotNull(ended.EndedAt);
        Assert.Equal("Ana", Assert.Single(ended.Champions).Name);
        Assert.Throws<CompetitionException>(() => _competitions.Enroll(league, _caio));

        Assert.Null(_competitions.SetEnded(league, false)!.EndedAt);
        Assert.Equal(3, _competitions.Enroll(league, _caio)!.Standings.Count);
        Assert.Null(_competitions.Enroll(999, _caio));
    }

    [Fact]
    public void No_mata_mata_o_duelo_decide_e_a_final_encerra()
    {
        var cup = Knockout(_ana, _bia, _caio, _dora);
        var (first, second) = Pair(cup, 0, 0);
        var (third, fourth) = Pair(cup, 0, 1);

        // Empate e nota com ressalva não decidem.
        Duel(cup, (first, 80), (second, 80));
        Add(cup, SingingMode.Duel, [Samples.Voice(90), Samples.Voice(50) with { Confidence = Confidence.Flagged, Issues = [ScoreIssue.Distorted] }], (first, 0), (second, 1));
        Assert.True(_competitions.Find(cup)!.Rounds[0][0].IsOpen);

        // A ordem no palco não importa.
        var semifinal = Duel(cup, (second, 70.5), (first, 60));
        var match = _competitions.Find(cup)!.Rounds[0][0];
        Assert.Equal((second, semifinal.Id), (match.WinnerId, match.PerformanceId));
        Assert.Equal([60, 70.5], match.Totals);
        Assert.Equal((second, null), (_competitions.Find(cup)!.Rounds[1][0].First!.Id, _competitions.Find(cup)!.Rounds[1][0].Second));

        Duel(cup, (third, 90), (fourth, 95));
        Assert.True(_competitions.Find(cup)!.Rounds[1][0].IsOpen);
        var final = Duel(cup, (second, 88), (fourth, 87.9));
        var over = _competitions.Find(cup)!;
        Assert.NotNull(over.EndedAt);
        Assert.Equal(second, Assert.Single(over.Champions).Id);

        // O resultado da final estava errado: volta a valer até ela ser cantada de novo.
        Assert.Throws<CompetitionException>(() => _competitions.SetEnded(cup, false));
        Assert.Throws<CompetitionException>(() => _competitions.Decide(cup, 0, 0, null));
        Assert.Null(_competitions.Decide(cup, 1, 0, null)!.EndedAt);
        Assert.True(_competitions.Find(cup)!.Rounds[1][0].IsOpen);
        Assert.Equal(fourth, Assert.Single(_competitions.Decide(cup, 1, 0, fourth)!.Champions).Id);
        Assert.NotNull(_history.Find(final.Id));
    }

    [Fact]
    public void Corrigir_quem_cantou_corrige_a_chave_enquanto_ela_nao_andou()
    {
        var cup = Knockout(_ana, _bia, _caio, _dora);
        var (first, second) = Pair(cup, 0, 0);
        var (third, fourth) = Pair(cup, 0, 1);
        var duel = Duel(cup, (first, 80), (second, 70));

        // Os nomes estavam trocados.
        _history.SetSingers(duel.Id, [second, first]);
        Assert.Equal(second, _competitions.Find(cup)!.Rounds[0][0].WinnerId);

        // Nem era deste confronto: ele volta a ficar aberto, e o outro fica decidido.
        _history.SetSingers(duel.Id, [third, fourth]);
        Assert.True(_competitions.Find(cup)!.Rounds[0][0].IsOpen);
        Assert.Equal(third, _competitions.Find(cup)!.Rounds[0][1].WinnerId);

        // Apagada, o confronto volta a ficar aberto. Depois que a final foi decidida, o resultado fica.
        _history.Delete(duel.Id);
        Assert.True(_competitions.Find(cup)!.Rounds[0][1].IsOpen);
        var semifinal = Duel(cup, (first, 80), (second, 70));
        Duel(cup, (third, 80), (fourth, 70));
        Duel(cup, (first, 80), (third, 70));
        _history.SetSingers(semifinal.Id, [second, first]);
        Assert.Equal(first, _competitions.Find(cup)!.Rounds[0][0].WinnerId);
        _history.Delete(semifinal.Id);
        var kept = _competitions.Find(cup)!;
        Assert.Equal((first, null, 0), (kept.Rounds[0][0].WinnerId, kept.Rounds[0][0].PerformanceId, kept.Rounds[0][0].Totals.Count));
        Assert.Equal(first, Assert.Single(kept.Champions).Id);
    }

    [Fact]
    public void Apagar_o_duelo_que_a_chave_ja_usou_nao_a_desmonta()
    {
        // Com cinco pessoas há três fases: a semifinal pode estar decidida com a final ainda por cantar.
        var cup = Knockout([.. People(5, add: true).Select(p => p.Id)]);
        var (first, second) = Pair(cup, 0, 1);
        var opening = Duel(cup, (first, 80), (second, 70));
        var (rested, winner) = Pair(cup, 1, 0);
        Assert.Equal(first, winner);
        var semifinal = Duel(cup, (rested, 60), (winner, 90));

        _history.Delete(opening.Id);
        var after = _competitions.Find(cup)!;
        Assert.Equal((first, null), (after.Rounds[0][1].WinnerId, after.Rounds[0][1].PerformanceId));
        Assert.Equal((first, semifinal.Id), (after.Rounds[1][0].WinnerId, after.Rounds[1][0].PerformanceId));
        Assert.Null(after.EndedAt);
    }

    [Fact]
    public void O_sorteio_espalha_as_pessoas_e_a_chave_nao_muda_depois()
    {
        var people = People(8, add: true).Select(p => p.Id).ToList();
        var orders = Enumerable.Range(0, 20).Select(seed =>
        {
            var drawn = _competitions.Create("Copa", CompetitionKind.Knockout, 1, people, new Random(seed));
            _competitions.SetEnded(drawn.Id, true);
            return string.Join(',', drawn.Rounds[0].SelectMany(m => new[] { m.First!.Id, m.Second!.Id }));
        }).ToList();
        Assert.InRange(orders.Distinct().Count(), 15, 20);

        var cup = _competitions.List(limit: 1).Items[0];
        Assert.Equal(cup.Rounds[0].Select(m => m.First!.Id), _competitions.Find(cup.Id)!.Rounds[0].Select(m => m.First!.Id));
        Assert.Throws<CompetitionException>(() => _competitions.Enroll(cup.Id, _ana));
        Assert.Throws<CompetitionException>(() => _competitions.Withdraw(cup.Id, people[0]));
    }

    [Fact]
    public void Confere_o_pedido_de_criacao()
    {
        Assert.Throws<CompetitionException>(() => League(1, _ana));
        Assert.Throws<CompetitionException>(() => League(1, _ana, _ana));
        Assert.Throws<CompetitionException>(() => League(0, _ana, _bia));
        Assert.Throws<CompetitionException>(() => League(CompetitionRepository.MostSongs + 1, _ana, _bia));
        Assert.Throws<CompetitionException>(() => League(1, _ana, 999));
        Assert.Throws<CompetitionException>(() => _competitions.Create("  ", CompetitionKind.League, 1, [_ana, _bia]));
        Assert.Throws<CompetitionException>(() => _competitions.Create("Copa", CompetitionKind.Knockout, 1, [.. People(33, add: true).Select(p => p.Id)]));
        _people.Archive(_caio);
        Assert.Throws<CompetitionException>(() => League(1, _ana, _caio));
        Assert.Equal(0, _competitions.List().Total);

        var league = _competitions.Create("  Liga   da   sala ", CompetitionKind.League, 3, [_ana, _bia]);
        Assert.Equal(("Liga da sala", 3), (league.Name, league.SongsEach));
        Assert.Equal("Outra", _competitions.Rename(league.Id, "Outra")!.Name);
        Assert.Null(_competitions.Rename(999, "Outra"));
    }

    [Fact]
    public void Ha_um_limite_de_competicoes_valendo_ao_mesmo_tempo()
    {
        var running = Enumerable.Range(0, CompetitionRepository.MostRunning).Select(_ => League(1, _ana, _bia)).ToList();
        Assert.Throws<CompetitionException>(() => League(1, _ana, _bia));
        _competitions.SetEnded(running[0], true);
        League(1, _ana, _bia);
        Assert.Throws<CompetitionException>(() => _competitions.SetEnded(running[0], false));
    }

    [Fact]
    public void Lista_primeiro_as_que_valem_e_as_telas_acompanham_a_ultima_encerrada()
    {
        var old = League(1, _ana, _bia);
        var recent = League(1, _ana, _bia);
        var running = League(1, _ana, _bia);
        var newest = League(1, _ana, _bia);
        _competitions.SetEnded(old, true);
        Thread.Sleep(5);
        _competitions.SetEnded(recent, true);

        var list = _competitions.List();
        Assert.Equal((4, new[] { newest, running, recent, old }), (list.Total, list.Items.Select(k => k.Id).ToArray()), Same);
        Assert.Equal([running, recent], _competitions.List(1, 2).Items.Select(k => k.Id));
        Assert.Equal([newest, running, recent], _competitions.Current().Select(k => k.Id));

        // Apagar a competição não apaga o que foi cantado.
        var sung = Solo(running, _ana, 0, 80);
        Assert.Equal(running, sung.Competition!.Id);
        Assert.True(_competitions.Delete(running));
        Assert.False(_competitions.Delete(running));
        Assert.Null(_history.Find(sung.Id)!.Competition);

        static bool Same((int, long[]) a, (int, long[]) b) => a.Item1 == b.Item1 && a.Item2.SequenceEqual(b.Item2);
    }

    [Fact]
    public void A_fila_so_aceita_para_a_competicao_o_que_pode_valer()
    {
        var league = League(2, _ana, _bia);
        Solo(league, _ana, 0, 80);
        var waiting = Queue(league, SingingMode.Solo, null, _ana);
        Assert.Equal((league, "Copa"), (waiting.Competition!.Id, waiting.Competition.Name));

        // A Ana já cantou uma e espera outra; a Bia ainda pode, e carrega a Ana num dueto.
        Assert.Contains("Ana", Assert.Throws<QueueException>(() => Queue(league, SingingMode.Solo, null, _ana)).Message, StringComparison.Ordinal);
        Queue(league, SingingMode.Duet, null, _ana, _bia);
        Assert.Throws<QueueException>(() => Queue(league, SingingMode.Solo, null, _caio));
        Assert.Throws<QueueException>(() => Queue(league, SingingMode.Solo, null));
        Assert.Throws<QueueException>(() => Queue(league, SingingMode.Group, null, _ana, _bia));

        // Alterar o próprio pedido não esbarra nele mesmo; sem a competição, vira uma música qualquer.
        Assert.NotNull(_queue.Update(waiting.Id, new QueueRequest(0, SingingMode.Solo, null, [new(_ana)], league))!.Competition);
        Assert.Null(_queue.Update(waiting.Id, new QueueRequest(0, SingingMode.Solo, null, [new(_ana)]))!.Competition);

        // Encerrada, o que esperava continua na fila, sem valer.
        Assert.Contains(_queue.Waiting(), i => i.Competition is not null);
        _competitions.SetEnded(league, true);
        Assert.All(_queue.Waiting(), i => Assert.Null(i.Competition));
        Assert.Throws<QueueException>(() => Queue(league, SingingMode.Solo, null, _bia));
        Assert.Throws<QueueException>(() => Queue(999, SingingMode.Solo, null, _bia));
    }

    [Fact]
    public void No_mata_mata_so_entra_na_fila_o_duelo_aberto_e_uma_vez()
    {
        var cup = Knockout(_ana, _bia, _caio, _dora);
        var (first, second) = Pair(cup, 0, 0);
        var (third, _) = Pair(cup, 0, 1);
        Assert.Throws<QueueException>(() => Queue(cup, SingingMode.Duet, null, first, second));
        Assert.Throws<QueueException>(() => Queue(cup, SingingMode.Duel, null, first, third));

        var duel = Queue(cup, SingingMode.Duel, DuetKind.Turns, second, first);
        Assert.Equal((DuetKind.Turns, cup), (duel.Duet, duel.Competition!.Id));
        Assert.Throws<QueueException>(() => Queue(cup, SingingMode.Duel, null, first, second));
        Assert.NotNull(_queue.Update(duel.Id, new QueueRequest(0, SingingMode.Duel, null, [new(first), new(second)], cup)));
    }

    private static List<Participant> People(int count) => [.. Enumerable.Range(1, count).Select(i => new Participant(i, $"Pessoa {i}", 0, null, "t"))];

    private List<Participant> People(int count, bool add) => add ? [.. Enumerable.Range(1, count).Select(i => _people.Add($"Pessoa {i}", "t"))] : People(count);

    private long League(int songs, params long[] people) => _competitions.Create("Copa", CompetitionKind.League, songs, people).Id;

    private long Knockout(params long[] people) => _competitions.Create("Copa", CompetitionKind.Knockout, 1, people).Id;

    private (long, long) Pair(long competition, int round, int slot)
    {
        var match = _competitions.Find(competition)!.Rounds[round][slot];
        return (match.First!.Id, match.Second!.Id);
    }

    private QueueItem Queue(long competition, SingingMode mode, DuetKind? duet, params long[] people)
        => _queue.Add(new QueueRequest(_ids[0], mode, duet, [.. people.Select(p => new SingerRequest(p))], competition), "t", "T");

    private Performance Solo(long competition, long person, int song, double total)
        => _history.Add(Samples.Sung(_ids[song], (person, total)) with { CompetitionId = competition });

    private Performance Duel(long competition, (long Person, double Total) first, (long Person, double Total) second)
        => _history.Add(Samples.Sung(_ids[0], first, second) with { CompetitionId = competition });

    private Performance Add(long competition, SingingMode mode, IReadOnlyList<VoiceResult> voices, params (long, int?)[] singers)
        => _history.Add(Samples.Sung(_ids[0]) with { CompetitionId = competition, Mode = mode, Singers = singers, Voices = voices });
}
