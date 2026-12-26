using KaraokePro.Core.Competitions;
using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Queue;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Performances;

/// <summary>Quais apresentações listar, das mais novas para as mais antigas.</summary>
public sealed record PerformanceQuery(long? ParticipantId = null, long? SongId = null, int Offset = 0, int Limit = 50);

/// <summary>O pedido não faz sentido; a mensagem já está pronta para mostrar.</summary>
public sealed class PerformanceException(string message) : Exception(message);

/// <summary>O histórico: cada música cantada, com a nota e o que permite conferi-la.</summary>
public sealed class PerformanceRepository(Database database, SongRepository songs)
{
    private const int MaxPage = 200;

    public event Action? Changed;

    /// <summary>Guarda uma apresentação. Se ela valia para uma competição que ainda está aberta, já conta lá.</summary>
    public Performance Add(PerformanceDraft draft)
    {
        var added = database.Write(c =>
        {
            var performance = c.Insert(
                """
                INSERT INTO performances (song_id, mode, duet, sung_at, unscored, combined, engine, competition_id)
                VALUES ($song, $mode, $duet, $at, $unscored, $combined, $engine, (SELECT id FROM competitions WHERE id = $competition AND ended_at IS NULL))
                """,
                ("$song", draft.SongId), ("$competition", draft.CompetitionId), ("$mode", DbEnum.Text(draft.Mode)), ("$duet", draft.Duet is { } d ? DbEnum.Text(d) : null), ("$at", DateTimeOffset.UtcNow),
                ("$unscored", draft.Unscored is { } u ? DbEnum.Text(u) : null), ("$combined", draft.Combined), ("$engine", draft.Engine));
            for (var i = 0; i < draft.Voices.Count; i++)
            {
                var voice = draft.Voices[i];
                c.Execute(
                    """
                    INSERT INTO performance_voices (performance_id, voice, total, pitch, accuracy, rhythm, continuity, coverage, confidence, issues)
                    VALUES ($p, $v, $total, $pitch, $accuracy, $rhythm, $continuity, $coverage, $confidence, $issues)
                    """,
                    ("$p", performance), ("$v", i), ("$total", voice.Total), ("$pitch", voice.Criteria.Pitch), ("$accuracy", voice.Criteria.Accuracy),
                    ("$rhythm", voice.Criteria.Rhythm), ("$continuity", voice.Criteria.Continuity), ("$coverage", voice.Coverage),
                    ("$confidence", DbEnum.Text(voice.Confidence)), ("$issues", string.Join(',', voice.Issues.Select(DbEnum.Text))));
            }

            SaveSingers(c, performance, draft.Singers);

            if (draft.Analysis is { } analysis)
            {
                c.Execute("INSERT INTO performance_analyses (performance_id, data) VALUES ($p, $data)", ("$p", performance), ("$data", analysis));
            }

            return Settled(c, performance);
        });
        Changed?.Invoke();
        return added;
    }

    /// <summary>Troca quem cantou, na mesma ordem. Uma nota que ficou sem nome pode ganhar um.</summary>
    /// <returns>Nulo se a apresentação não existe.</returns>
    public Performance? SetSingers(long id, IReadOnlyList<long> people)
    {
        if (Find(id) is not { } performance)
        {
            return null;
        }

        // Quem cantou em cada microfone não muda: só o nome.
        IReadOnlyList<int?> voices = performance.Singers.Count > 0 ? [.. performance.Singers.Select(s => s.Voice)] : [performance.Voices.Count > 0 ? 0 : null];
        if (people.Count != voices.Count || people.Distinct().Count() != people.Count)
        {
            throw new PerformanceException(voices.Count == 1 ? "Escolha uma pessoa." : $"Escolha {voices.Count} pessoas diferentes.");
        }

        var corrected = database.Write(c =>
        {
            foreach (var person in people)
            {
                if (c.Scalar<int>("SELECT COUNT(*) FROM participants WHERE id = $id", ("$id", person)) == 0)
                {
                    throw new PerformanceException("Um dos participantes não está mais no cadastro.");
                }
            }

            c.Execute("DELETE FROM performance_singers WHERE performance_id = $p", ("$p", id));
            SaveSingers(c, id, [.. people.Zip(voices)]);
            return Settled(c, id);
        });
        Changed?.Invoke();
        return corrected;
    }

    /// <summary>Apaga a apresentação e tudo o que ela mudava: médias, recordes e a classificação.</summary>
    public bool Delete(long id)
    {
        var deleted = database.Write(c =>
        {
            CompetitionRepository.Reopen(c, id);
            return c.Execute("DELETE FROM performances WHERE id = $id", ("$id", id)) > 0;
        });
        if (deleted)
        {
            Changed?.Invoke();
        }

        return deleted;
    }

    public Performance? Find(long id) => database.Read(c => Load(c, "WHERE p.id = $id", ("$id", id)).FirstOrDefault());

    public Page<Performance> List(PerformanceQuery query)
    {
        const string Filter = """
            WHERE ($song IS NULL OR p.song_id = $song)
              AND ($who IS NULL OR EXISTS (SELECT 1 FROM performance_singers s WHERE s.performance_id = p.id AND s.participant_id = $who))
            """;
        (string, object?)[] args = [("$song", query.SongId), ("$who", query.ParticipantId)];
        return database.Read(c => new Page<Performance>(
            c.Scalar<int>($"SELECT COUNT(*) FROM performances p {Filter}", args),
            Load(c, $"{Filter} ORDER BY p.sung_at DESC, p.id DESC LIMIT $limit OFFSET $offset", [.. args, ("$limit", Math.Clamp(query.Limit, 1, MaxPage)), ("$offset", Math.Max(0, query.Offset))])));
    }

    /// <summary>As medidas, a melodia e as regras que deram a nota; nulo quando não houve avaliação.</summary>
    public byte[]? Analysis(long id) => database.Read(c => c.QueryFirst("SELECT data FROM performance_analyses WHERE performance_id = $id", r => (byte[])r[0], ("$id", id)));

    /// <summary>Descarta o detalhe das apresentações mais antigas. As notas delas ficam.</summary>
    /// <returns>De quantas.</returns>
    public int ForgetDetails(int keep) => database.Write(c => c.Execute(
        "DELETE FROM performance_analyses WHERE performance_id <= (SELECT id FROM performances ORDER BY id DESC LIMIT 1 OFFSET $keep)",
        ("$keep", keep)));

    private Performance Settled(SqliteConnection c, long id)
    {
        var performance = Load(c, "WHERE p.id = $id", ("$id", id))[0];
        CompetitionRepository.Settle(c, performance);
        return performance;
    }

    private static void SaveSingers(SqliteConnection c, long performance, IReadOnlyList<(long ParticipantId, int? Voice)> singers)
    {
        for (var slot = 0; slot < singers.Count; slot++)
        {
            c.Execute(
                "INSERT INTO performance_singers (performance_id, slot, participant_id, voice) VALUES ($p, $s, $who, $v)",
                ("$p", performance), ("$s", slot), ("$who", singers[slot].ParticipantId), ("$v", singers[slot].Voice));
        }
    }

    private List<Performance> Load(SqliteConnection c, string condition, params ReadOnlySpan<(string, object?)> args)
    {
        var rows = c.Query(
            $"""
            SELECT p.id, p.song_id, p.mode, p.duet, p.sung_at, p.unscored, p.combined, p.engine, k.id, k.name
            FROM performances p LEFT JOIN competitions k ON k.id = p.competition_id {condition}
            """,
            r => (Id: r.GetInt64(0), SongId: r.GetInt64(1), Mode: DbEnum.Parse<SingingMode>(r.GetString(2)), Duet: r.Text(3) is { } d ? DbEnum.Parse<DuetKind>(d) : (DuetKind?)null,
                At: r.Instant(4), Unscored: r.Text(5) is { } u ? DbEnum.Parse<UnscoredReason>(u) : (UnscoredReason?)null, Combined: r.Real(6), Engine: r.GetInt32(7),
                Competition: r.Long(8) is { } k ? new CompetitionName(k, r.GetString(9)) : null),
            args);

        // Os identificadores são números vindos do próprio banco; não há texto de fora na consulta.
        var ids = string.Join(',', rows.Select(r => r.Id));
        var voices = c.Query(
                $"SELECT performance_id, total, pitch, accuracy, rhythm, continuity, coverage, confidence, issues FROM performance_voices WHERE performance_id IN ({ids}) ORDER BY performance_id, voice",
                r => (Performance: r.GetInt64(0), Result: new VoiceResult
                {
                    Total = r.Real(1),
                    Criteria = new Criteria(r.GetDouble(2), r.GetDouble(3), r.Real(4), r.GetDouble(5)),
                    Coverage = r.GetDouble(6),
                    Confidence = DbEnum.Parse<Confidence>(r.GetString(7)),
                    Issues = [.. r.GetString(8).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(DbEnum.Parse<ScoreIssue>)],
                }))
            .ToLookup(v => v.Performance, v => v.Result);
        var singers = c.Query(
                $"""
                SELECT s.performance_id, s.voice, {ParticipantRepository.Columns}
                FROM performance_singers s JOIN participants p ON p.id = s.participant_id WHERE s.performance_id IN ({ids}) ORDER BY s.performance_id, s.slot
                """,
                r => (Performance: r.GetInt64(0), Singer: new PerformanceSinger(ParticipantRepository.Read(r, 2), r.Int(1))))
            .ToLookup(s => s.Performance, s => s.Singer);
        var records = BrokenRecords(c, ids);
        var catalog = songs.FindMany(c, rows.Select(r => r.SongId));
        return [.. rows.Select(r => new Performance
        {
            Id = r.Id,
            Song = catalog[r.SongId],
            Mode = r.Mode,
            Duet = r.Duet,
            SungAt = r.At,
            Singers = [.. singers[r.Id]],
            Voices = [.. voices[r.Id]],
            Combined = r.Combined,
            Unscored = r.Unscored,
            Engine = r.Engine,
            Competition = r.Competition,
            Records = [.. records[r.Id]],
        })];
    }

    /// <summary>As marcas que cada apresentação derrubou, comparando-a só com as que vieram antes.</summary>
    /// <param name="ids">As apresentações, separadas por vírgula.</param>
    private static ILookup<long, BrokenRecord> BrokenRecords(SqliteConnection c, string ids)
    {
        var wanted = Scores($"o.performance_id IN ({ids})").ToDictionary(s => (s.Performance, s.Voice));
        if (wanted.Count == 0)
        {
            return Array.Empty<BrokenRecord>().ToLookup(_ => 0L);
        }

        // Uma passada por tudo o que pode ter sido a maior nota, da mais antiga para a mais nova.
        var last = wanted.Values.Max(s => s.Performance);
        var song = Falls(Scores($"o.is_whole AND o.performance_id <= {last} AND o.song_id IN ({List(s => s.Song)})"), s => s.Song);
        var own = Scores($"o.performance_id <= {last} AND o.participant_id IN ({List(s => s.Person)})");
        var personal = Falls(own, s => s.Person);
        var personalInSong = Falls(own, s => (s.Person, s.Song));
        var people = c.Query($"SELECT {ParticipantRepository.Columns} FROM participants p WHERE p.id IN ({List(s => s.Person)}{string.Concat(song.Values.Select(m => $",{m.Person}"))})", r => ParticipantRepository.Read(r))
            .ToDictionary(p => p.Id);
        return wanted.Keys.Order()
            .Select(key => (key.Performance, Record: Broken(key, song, RecordKind.Song) ?? Broken(key, personal, RecordKind.Personal) ?? Broken(key, personalInSong, RecordKind.PersonalInSong)))
            .Where(r => r.Record is not null)
            .ToLookup(r => r.Performance, r => r.Record!);

        string List(Func<OwnScore, long> value) => string.Join(',', wanted.Values.Select(value).Distinct());

        BrokenRecord? Broken((long, int Voice) key, Dictionary<(long, int), OwnScore> falls, RecordKind kind)
            => falls.TryGetValue(key, out var previous) ? new BrokenRecord(key.Voice, kind, previous.Total, people[previous.Person]) : null;

        List<OwnScore> Scores(string which) => c.Query(
            $"SELECT o.performance_id, o.voice, o.participant_id, o.song_id, o.total FROM own_scores o WHERE {which} ORDER BY o.performance_id, o.voice",
            r => new OwnScore(r.GetInt64(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetDouble(4)));
    }

    /// <summary>Cada nota que passou a ser a maior do seu grupo, com a que era antes dela.</summary>
    private static Dictionary<(long Performance, int Voice), OwnScore> Falls<TKey>(List<OwnScore> scores, Func<OwnScore, TKey> group)
        where TKey : notnull
    {
        var falls = new Dictionary<(long, int), OwnScore>();
        var best = new Dictionary<TKey, OwnScore>();
        foreach (var together in scores.GroupBy(s => (s.Performance, group(s))))
        {
            // Num duelo os dois podem passar da marca antiga, mas a nova é só da nota maior.
            var top = together.MaxBy(s => s.Total);
            if (!best.TryGetValue(together.Key.Item2, out var previous) || top.Total > previous.Total)
            {
                best[together.Key.Item2] = top;
                if (previous.Performance != 0)
                {
                    falls[(top.Performance, top.Voice)] = previous;
                }
            }
        }

        return falls;
    }

    private readonly record struct OwnScore(long Performance, int Voice, long Person, long Song, double Total);
}
