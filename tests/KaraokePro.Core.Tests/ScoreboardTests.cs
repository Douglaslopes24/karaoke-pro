using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Tests;

namespace KaraokePro.Core.Tests;

public sealed class ScoreboardTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly Database _database;
    private readonly PerformanceRepository _history;
    private readonly ScoreboardRepository _scoreboard;
    private readonly ParticipantRepository _people;
    private readonly IReadOnlyList<long> _songs;
    private readonly long _ana;
    private readonly long _bia;
    private readonly long _rui;

    public ScoreboardTests()
    {
        _database = _folder.CreateDatabase();
        var songs = new SongRepository(_database);
        _songs = Samples.Fill(songs);
        _history = new PerformanceRepository(_database, songs);
        _scoreboard = new ScoreboardRepository(_database, songs);
        _people = new ParticipantRepository(_database);
        _ana = _people.Add("Ana", "tablet").Id;
        _bia = _people.Add("Bia", "tablet").Id;
        _rui = _people.Add("Rui", "tablet").Id;
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Ranking_pela_maior_nota_pela_media_e_por_duelos()
    {
        Solo(_ana, 0, 95);
        Solo(_ana, 1, 60);
        Solo(_bia, 0, 88);
        Duel((_bia, 90), (_rui, 70));
        Duel((_rui, 80), (_ana, 79.9));
        Duel((_rui, 80), (_ana, 80));

        Assert.Equal([(1, "Ana", 95), (2, "Bia", 90), (3, "Rui", 80)], Ranking(RankingOrder.Best).Select(r => (r.Position, r.Participant.Name, r.Best)));
        Assert.Equal([("Bia", 89, 2), ("Ana", 78.7, 4), ("Rui", 76.7, 3)], Ranking(RankingOrder.Average).Select(r => (r.Participant.Name, r.Average, r.Scores)));

        // Uma vitória cada; quem precisou de menos duelos aparece antes, na mesma posição.
        Assert.Equal([(1, "Bia", 1, 1), (1, "Rui", 1, 3), (3, "Ana", 0, 2)], Ranking(RankingOrder.Duels).Select(r => (r.Position, r.Participant.Name, r.Wins, r.Duels)));
    }

    [Fact]
    public void So_conta_nota_sem_ressalva_e_de_uma_pessoa_so()
    {
        Solo(_ana, 0, 70);
        _history.Add(Draft(0, [Samples.Voice(99) with { Confidence = Confidence.Flagged, Issues = [ScoreIssue.Distorted] }], (_ana, 0)));
        _history.Add(Draft(0, [Samples.Voice(null) with { Confidence = Confidence.Unreliable }], (_ana, 0)));
        _history.Add(Draft(0, [Samples.Voice(98)], (_ana, 0), (_bia, 0)) with { Mode = SingingMode.Group });
        _history.Add(Draft(0, [Samples.Voice(97)], (_ana, 0), (_bia, 0)) with { Mode = SingingMode.Duel });
        _history.Add(Draft(0, [Samples.Voice(96)]));
        _history.Add(Draft(0, [], (_ana, null)) with { Unscored = UnscoredReason.NoMicrophone });

        var only = Assert.Single(Ranking(RankingOrder.Best));
        Assert.Equal(("Ana", 70, 1, 0), (only.Participant.Name, only.Best, only.Scores, only.Duels));
        Assert.Equal(70, Assert.Single(_scoreboard.Marks(_songs[0])).Total);
        Assert.All(_history.List(new PerformanceQuery()).Items, p => Assert.Empty(p.Records));

        var profile = _scoreboard.Profile(_ana)!;
        Assert.Equal((6, 1, 1), (profile.Performances, profile.Songs, profile.Recent.Count));
        var bia = _scoreboard.Profile(_bia)!;
        Assert.Equal((2, null, null, 0), (bia.Performances, bia.Ranking, bia.Criteria, bia.Recent.Count));
    }

    [Fact]
    public void Ranking_de_um_periodo_e_sem_quem_saiu_do_cadastro()
    {
        var old = Solo(_ana, 0, 99);
        Solo(_ana, 1, 70);
        Solo(_bia, 0, 80);
        Solo(_rui, 0, 90);
        _database.Write(c => c.Execute("UPDATE performances SET sung_at = $at WHERE id = $id", ("$at", DateTimeOffset.UtcNow.AddDays(-2)), ("$id", old)));
        _people.Archive(_rui);

        Assert.Equal([("Bia", 80), ("Ana", 70)], Ranking(RankingOrder.Best, DateTimeOffset.UtcNow.AddDays(-1)).Select(r => (r.Participant.Name, r.Best)));
        Assert.Equal([("Ana", 99), ("Bia", 80)], Ranking(RankingOrder.Best).Select(r => (r.Participant.Name, r.Best)));

        // O recorde de quem saiu continua sendo o recorde.
        Assert.Equal(["Ana", "Rui", "Bia"], _scoreboard.Marks(_songs[0]).Select(m => m.Participant.Name));
    }

    [Theory]
    [InlineData("2026-12-25T21:30:00-03:00", "2026-12-25T06:00:00-03:00")]
    [InlineData("2026-12-26T02:10:00-03:00", "2026-12-25T06:00:00-03:00")]
    [InlineData("2026-12-26T05:59:59-03:00", "2026-12-25T06:00:00-03:00")]
    [InlineData("2026-12-26T06:00:00-03:00", "2026-12-26T06:00:00-03:00")]
    public void A_noite_passa_da_meia_noite(string now, string since)
    {
        Assert.Equal(DateTimeOffset.Parse(since, null), RankingPeriod.Night.Since(DateTimeOffset.Parse(now, null)));
        Assert.Equal(DateTimeOffset.Parse(now, null).AddDays(-30), RankingPeriod.Month.Since(DateTimeOffset.Parse(now, null)));
        Assert.Null(RankingPeriod.All.Since(DateTimeOffset.Parse(now, null)));
    }

    [Fact]
    public void Cada_nota_sabe_qual_marca_derrubou_naquela_hora()
    {
        var first = Solo(_ana, 0, 80);
        var other = Solo(_ana, 1, 75);
        var again = Solo(_ana, 1, 78);
        var best = Solo(_ana, 1, 85);
        var house = Solo(_bia, 0, 90);
        var worse = Solo(_bia, 0, 89);

        Assert.Empty(_history.Find(first)!.Records);
        Assert.Empty(_history.Find(other)!.Records);

        // Só ela cantou esta: o recorde da casa vale mais que o pessoal, mesmo batendo o próprio.
        Assert.Equal((RecordKind.Song, 75, "Ana"), Broken(again));
        Assert.Equal((RecordKind.Song, 78, "Ana"), Broken(best));
        Assert.Equal((RecordKind.Song, 80, "Ana"), Broken(house));
        Assert.Empty(_history.Find(worse)!.Records);

        // Fora do topo da casa, vale a marca da própria pessoa: em qualquer música, ou nesta.
        Solo(_rui, 0, 50);
        Assert.Equal((RecordKind.Personal, 50, "Rui"), Broken(Solo(_rui, 0, 60)));
        Assert.Equal((RecordKind.Personal, 60, "Rui"), Broken(Solo(_rui, 4, 70)));
        Assert.Equal((RecordKind.PersonalInSong, 60, "Rui"), Broken(Solo(_rui, 0, 65)));

        // Empatar não derruba nada: o recorde é de quem chegou antes.
        Assert.Empty(_history.Find(Solo(_rui, 0, 65))!.Records);
        Assert.DoesNotContain(_history.Find(Solo(_ana, 0, 90))!.Records, r => r.Kind == RecordKind.Song);
        Assert.Equal("Bia", _scoreboard.Marks(_songs[0])[0].Participant.Name);

        // A marca que caiu é a daquele dia: o que veio depois não muda o que foi recorde.
        Assert.Equal((RecordKind.Song, 80, "Ana"), Broken(house));
        _history.Delete(best);
        Assert.Equal((RecordKind.Song, 75, "Ana"), Broken(again));
    }

    [Fact]
    public void No_duelo_so_um_leva_o_recorde_da_musica_e_no_dueto_por_partes_ninguem()
    {
        Solo(_rui, 0, 70);
        Solo(_ana, 1, 50);
        Solo(_bia, 1, 40);
        var duel = _history.Find(Duel((_ana, 80), (_bia, 90)))!;
        Assert.Equal([(0, RecordKind.Personal), (1, RecordKind.Song)], duel.Records.Select(r => (r.Voice, r.Kind)));

        var parts = _history.Add(Draft(0, [Samples.Voice(99), Samples.Voice(98)], (_ana, 0), (_bia, 1)) with { Mode = SingingMode.Duet, Duet = DuetKind.Parts });
        Assert.All(parts.Records, r => Assert.Equal(RecordKind.Personal, r.Kind));
        Assert.Equal((90, "Bia"), _scoreboard.Marks(_songs[0]).Select(m => (m.Total, m.Participant.Name)).First());
    }

    [Fact]
    public void Perfil_soma_o_que_a_pessoa_fez_e_mostra_as_melhores_musicas()
    {
        Solo(_ana, 0, 80);
        Solo(_ana, 0, 85);
        Solo(_ana, 1, 70);
        Solo(_bia, 1, 90);
        Duel((_ana, 60), (_bia, 65));
        _history.Add(Draft(2, [Samples.Voice(75) with { Criteria = new Criteria(60, 50, null, 40) }], (_ana, 0)));

        var profile = _scoreboard.Profile(_ana)!;
        Assert.Equal(("Ana", 5, 3, 2), (profile.Participant.Name, profile.Performances, profile.Songs, profile.Ranked));
        Assert.Equal((2, 85, 74, 1, 0), (profile.Ranking!.Position, profile.Ranking.Best, profile.Ranking.Average, profile.Ranking.Duels, profile.Ranking.Wins));
        Assert.Equal(new Criteria(84.2, 80.4, 95.5, 87.9), profile.Criteria);
        Assert.Equal([80, 85, 70, 60, 75], profile.Recent.Select(m => m.Total));
        Assert.Equal([("Evidências", 85, true), ("É o Amor", 75, true), ("Fio de Cabelo", 70, false)], profile.Marks.Select(m => (m.Song.Title, m.Total, m.IsRecord)));
        Assert.InRange(DateTimeOffset.UtcNow - profile.LastSungAt!.Value, TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(30));
        Assert.Null(_scoreboard.Profile(999));
        Assert.Null(_scoreboard.Profile(_rui)!.LastSungAt);
    }

    [Fact]
    public void Trocar_quem_cantou_leva_a_nota_para_a_pessoa_certa()
    {
        var changes = 0;
        _history.Changed += () => changes++;
        var id = Solo(_ana, 0, 80);
        Assert.Equal("Bia", _history.SetSingers(id, [_bia])!.Singers.Single().Participant.Name);
        Assert.Equal("Bia", Assert.Single(Ranking(RankingOrder.Best)).Participant.Name);

        // Num duelo, cada nota continua no seu microfone.
        var duel = _history.SetSingers(Duel((_ana, 60), (_bia, 65)), [_bia, _rui])!;
        Assert.Equal([("Bia", 0), ("Rui", 1)], duel.Singers.Select(s => (s.Participant.Name, s.Voice!.Value)));

        // Ninguém tinha dito quem ia cantar.
        var nobody = _history.Add(Draft(1, [Samples.Voice(91)])).Id;
        Assert.Equal(("Rui", 0), _history.SetSingers(nobody, [_rui])!.Singers.Select(s => (s.Participant.Name, s.Voice!.Value)).Single());
        Assert.Equal(6, changes);

        Assert.Throws<PerformanceException>(() => _history.SetSingers(id, [_ana, _bia]));
        Assert.Throws<PerformanceException>(() => _history.SetSingers(duel.Id, [_ana, _ana]));
        Assert.Throws<PerformanceException>(() => _history.SetSingers(id, [999]));
        Assert.Equal("Bia", _history.Find(id)!.Singers.Single().Participant.Name);
        Assert.Null(_history.SetSingers(999, [_ana]));
    }

    [Fact]
    public void Apagar_uma_apresentacao_desfaz_o_que_ela_mudava()
    {
        Solo(_ana, 0, 80);
        var wrong = Solo(_bia, 0, 99);
        Assert.True(_history.Delete(wrong));
        Assert.False(_history.Delete(wrong));
        Assert.Null(_history.Find(wrong));
        Assert.Equal("Ana", Assert.Single(Ranking(RankingOrder.Best)).Participant.Name);
        Assert.Equal(0, _database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM performance_voices WHERE performance_id = $id", ("$id", wrong))));
    }

    [Fact]
    public void Anos_de_festa_nao_deixam_o_placar_lento()
    {
        var people = Enumerable.Range(0, 60).Select(i => _people.Add($"Pessoa {i}", "tablet").Id).ToList();
        var random = new Random(7);
        _database.Write(c =>
        {
            for (var i = 1; i <= 6000; i++)
            {
                c.Execute("INSERT INTO performances (id, song_id, mode, sung_at, engine) VALUES ($id, $song, 'duel', $id, 1)", ("$id", i), ("$song", _songs[random.Next(_songs.Count)]));
                var first = random.Next(people.Count);
                for (var voice = 0; voice < 2; voice++)
                {
                    c.Execute(
                        "INSERT INTO performance_voices VALUES ($id, $v, $total, 80, 80, 80, 80, 1, 'reliable', '')",
                        ("$id", i), ("$v", voice), ("$total", Math.Round(random.NextDouble() * 100, 1)));
                    c.Execute("INSERT INTO performance_singers VALUES ($id, $v, $who, $v)", ("$id", i), ("$v", voice), ("$who", people[(first + voice) % people.Count]));
                }
            }
        });

        // Folga de dez vezes sobre o que se mede: o que se procura é uma consulta que cresce ao quadrado.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(60, Ranking(RankingOrder.Duels).Count);
        var ranking = watch.ElapsedMilliseconds;
        Assert.Equal(200, _scoreboard.Profile(people[0])!.Performances, 40.0);
        var profile = watch.ElapsedMilliseconds - ranking;
        Assert.Equal(60, _history.List(new PerformanceQuery(Limit: 60)).Items.Count);
        var page = watch.ElapsedMilliseconds - ranking - profile;
        Assert.True(ranking < 1500 && profile < 1500 && page < 1500, $"ranking {ranking} ms, perfil {profile} ms, página {page} ms");
    }

    private IReadOnlyList<RankedSinger> Ranking(RankingOrder order, DateTimeOffset? since = null) => _scoreboard.Ranking(order, since);

    private (RecordKind, double, string) Broken(long id)
    {
        var record = Assert.Single(_history.Find(id)!.Records);
        return (record.Kind, record.Previous, record.Holder.Name);
    }

    private long Solo(long person, int song, double total) => _history.Add(Samples.Sung(_songs[song], (person, total))).Id;

    private long Duel((long Person, double Total) first, (long Person, double Total) second) => _history.Add(Samples.Sung(_songs[0], first, second)).Id;

    private PerformanceDraft Draft(int song, IReadOnlyList<VoiceResult> voices, params (long, int?)[] singers)
        => Samples.Sung(_songs[song]) with { Voices = voices, Singers = singers };
}
