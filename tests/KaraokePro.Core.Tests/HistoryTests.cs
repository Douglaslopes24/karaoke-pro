using KaraokePro.Core.Competitions;
using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Tests;

namespace KaraokePro.Core.Tests;

public sealed class HistoryTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly Database _database;
    private readonly PerformanceRepository _history;
    private readonly ParticipantRepository _people;
    private readonly IReadOnlyList<long> _songs;
    private readonly long _ana;
    private readonly long _rui;

    public HistoryTests()
    {
        _database = _folder.CreateDatabase();
        var songs = new SongRepository(_database);
        _songs = Samples.Fill(songs);
        _history = new PerformanceRepository(_database, songs);
        _people = new ParticipantRepository(_database);
        _ana = _people.Add("Ana", "tablet").Id;
        _rui = _people.Add("Rui", "tablet").Id;
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Apresentacao_volta_do_banco_como_foi_guardada()
    {
        var first = Voice(91.4);
        var second = Voice(null) with
        {
            Criteria = new Criteria(40.5, 12, null, 60.1),
            Confidence = Confidence.Unreliable,
            Issues = [ScoreIssue.TooLittleVoice, ScoreIssue.MissingSound],
        };
        var saved = _history.Add(Draft(_songs[2], (_ana, 0), (_rui, 1)) with
        {
            Mode = SingingMode.Duet,
            Duet = DuetKind.Parts,
            Voices = [first, second],
            Engine = 7,
            Analysis = [1, 2, 3],
        });

        Assert.Equal(("É o Amor", SingingMode.Duet, DuetKind.Parts, 7), (saved.Song.Title, saved.Mode, saved.Duet, saved.Engine));
        Assert.Equal([("Ana", 0), ("Rui", 1)], saved.Singers.Select(s => (s.Participant.Name, s.Voice!.Value)));
        Assert.Equivalent(new[] { first, second }, saved.Voices, strict: true);
        Assert.Equal((null, null, null), (saved.Combined, saved.Unscored, saved.Winner));
        Assert.InRange(DateTimeOffset.UtcNow - saved.SungAt, TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(30));
        Assert.Equal([1, 2, 3], _history.Analysis(saved.Id)!);
        Assert.Equivalent(saved, _history.Find(saved.Id), strict: true);

        var unscored = _history.Add(Draft(_songs[1], (_ana, null)) with { Voices = [], Unscored = UnscoredReason.NoReference });
        Assert.Equal((UnscoredReason.NoReference, 0, null), (unscored.Unscored, unscored.Voices.Count, unscored.Singers.Single().Voice));
        Assert.Null(_history.Analysis(unscored.Id));
        Assert.Null(_history.Find(999));
    }

    [Fact]
    public void Lista_por_pessoa_por_musica_e_por_pagina_da_mais_nova_para_a_mais_antiga()
    {
        var alone = _history.Add(Draft(_songs[0], (_ana, 0))).Id;
        var duel = _history.Add(Draft(_songs[0], (_ana, 0), (_rui, 1)) with { Mode = SingingMode.Duel, Voices = [Voice(80), Voice(70)] }).Id;
        var other = _history.Add(Draft(_songs[4], (_rui, 0))).Id;

        Assert.Equal([other, duel, alone], Ids(new PerformanceQuery()));
        Assert.Equal([duel, alone], Ids(new PerformanceQuery(ParticipantId: _ana)));
        Assert.Equal([other, duel], Ids(new PerformanceQuery(ParticipantId: _rui)));
        Assert.Equal([duel, alone], Ids(new PerformanceQuery(SongId: _songs[0])));
        Assert.Equal([duel], Ids(new PerformanceQuery(ParticipantId: _rui, SongId: _songs[0])));
        Assert.Empty(Ids(new PerformanceQuery(ParticipantId: 999)));

        var page = _history.List(new PerformanceQuery(Offset: 1, Limit: 1));
        Assert.Equal((3, duel), (page.Total, Assert.Single(page.Items).Id));
        Assert.Empty(_history.List(new PerformanceQuery(Offset: 3)).Items);
    }

    [Fact]
    public void Quem_saiu_da_lista_e_a_musica_que_sumiu_continuam_no_historico()
    {
        var id = _history.Add(Draft(_songs[0], (_ana, 0))).Id;
        Assert.True(_people.Archive(_ana));
        _database.Write(c => c.Execute("UPDATE songs SET available = 0 WHERE id = $id", ("$id", _songs[0])));

        var performance = _history.Find(id)!;
        Assert.Equal(("Evidências", "Ana"), (performance.Song.Title, performance.Singers.Single().Participant.Name));
        Assert.Equal(1, _history.List(new PerformanceQuery(ParticipantId: _ana)).Total);
    }

    [Theory]
    [InlineData(SingingMode.Duel, 80.0, 79.9, 0)]
    [InlineData(SingingMode.Duel, 60.0, 79.9, 1)]
    [InlineData(SingingMode.Duel, 80.0, 80.0, null)]
    [InlineData(SingingMode.Duel, 80.0, null, null)]
    [InlineData(SingingMode.Duet, 80.0, 60.0, null)]
    public void So_ha_vencedor_no_duelo_com_duas_notas_diferentes(SingingMode mode, double? first, double? second, int? winner)
        => Assert.Equal(winner, _history.Add(Draft(_songs[0], (_ana, 0), (_rui, 1)) with { Mode = mode, Voices = [Voice(first), Voice(second)] }).Winner);

    [Fact]
    public void Banco_antigo_ganha_o_historico_e_pede_a_afinacao_das_musicas()
    {
        using var database = Old(3);
        var songs = new SongRepository(database);
        var song = songs.Save(Samples.Song("Evidências", "Chitãozinho & Xororó", parts: 1));
        database.Write(c => c.Execute("UPDATE songs SET measured = 1, gain_db = -3"));

        database.Migrate();

        var media = songs.Media(song)!;
        Assert.Equal((false, -3.0, null), (media.Measured, media.GainDb, media.TuningCents));
        songs.SetMeasured(song, 200_000, -3, 12.5);
        Assert.Equal((true, 12.5), (songs.Media(song)!.Measured, songs.Media(song)!.TuningCents));
        Assert.Equal(0, new PerformanceRepository(database, songs).List(new PerformanceQuery()).Total);
    }

    [Fact]
    public void Banco_com_historico_ja_abre_com_ranking_e_sem_competicoes()
    {
        using var database = Old(4);
        var songs = new SongRepository(database);
        var song = songs.Save(Samples.Song("Evidências", "Chitãozinho & Xororó", parts: 1));
        var ana = new ParticipantRepository(database).Add("Ana", "tablet").Id;
        database.Write(c =>
        {
            c.Execute("INSERT INTO queue_items (position, song_id, mode, added_by, added_by_name, added_at) VALUES (1, $s, 'solo', 't', 'T', 0)", ("$s", song));
            c.Execute("INSERT INTO performances (id, song_id, mode, sung_at, engine) VALUES (1, $s, 'solo', 1000, 1)", ("$s", song));
            c.Execute("INSERT INTO performance_voices VALUES (1, 0, 81.5, 80, 80, 80, 80, 1, 'reliable', '')");
            c.Execute("INSERT INTO performance_singers VALUES (1, 0, $a, 0)", ("$a", ana));
        });

        database.Migrate();

        var history = new PerformanceRepository(database, songs);
        Assert.Equal((81.5, null), (history.Find(1)!.Voices[0].Total, history.Find(1)!.Competition));
        Assert.Equal(("Ana", 81.5), new ScoreboardRepository(database, songs).Ranking(RankingOrder.Best).Select(r => (r.Participant.Name, r.Best)).Single());
        Assert.Null(Assert.Single(new QueueRepository(database, songs).Waiting()).Competition);
        Assert.Equal(0, new CompetitionRepository(database).List().Total);
    }

    /// <summary>Um banco deixado por uma versão antiga do programa.</summary>
    private Database Old(int version)
    {
        var database = new Database(_folder.File("antigo.db"));
        database.Write(c =>
        {
            c.Execute("CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, name TEXT NOT NULL, applied_at INTEGER NOT NULL)");
            foreach (var migration in Database.LoadMigrations().Where(m => m.Version <= version))
            {
                c.Execute(migration.Sql);
                c.Execute("INSERT INTO schema_migrations (version, name, applied_at) VALUES ($v, $n, 0)", ("$v", migration.Version), ("$n", migration.Name));
            }
        });
        return database;
    }

    private IEnumerable<long> Ids(PerformanceQuery query) => _history.List(query).Items.Select(p => p.Id);

    private static VoiceResult Voice(double? total) => new()
    {
        Total = total,
        Criteria = new Criteria(90.2, 88, 95.5, 99.9),
        Coverage = 0.987,
        Confidence = Confidence.Reliable,
        Issues = [],
    };

    [Fact]
    public void Detalhes_antigos_dao_lugar_aos_novos_e_as_notas_ficam()
    {
        var ids = Enumerable.Range(0, 5).Select(i => _history.Add(Draft(_songs[0], (_ana, 0)) with { Analysis = [(byte)i] }).Id).ToList();

        Assert.Equal(0, _history.ForgetDetails(5));
        Assert.Equal(2, _history.ForgetDetails(3));
        Assert.Equal([null, null, 2, 3, 4], ids.Select(id => _history.Analysis(id)?[0] is { } first ? (int?)first : null));
        Assert.All(ids, id => Assert.NotNull(_history.Find(id)!.Voices[0].Total));
        Assert.Equal(0, _history.ForgetDetails(3));
    }

    private static PerformanceDraft Draft(long song, params (long, int?)[] singers) => new()
    {
        SongId = song,
        Mode = SingingMode.Solo,
        Duet = null,
        Singers = singers,
        Voices = [Voice(90)],
        Combined = null,
        Unscored = null,
        Engine = 1,
        Analysis = null,
    };
}
