using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Queue;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Performances;

/// <summary>Quais apresentações listar, das mais novas para as mais antigas.</summary>
public sealed record PerformanceQuery(long? ParticipantId = null, long? SongId = null, int Offset = 0, int Limit = 50);

/// <summary>O histórico: cada música cantada, com a nota e o que permite conferi-la.</summary>
public sealed class PerformanceRepository(Database database, SongRepository songs)
{
    private const int MaxPage = 200;

    public Performance Add(PerformanceDraft draft)
    {
        var id = database.Write(c =>
        {
            var performance = c.Insert(
                "INSERT INTO performances (song_id, mode, duet, sung_at, unscored, combined, engine) VALUES ($song, $mode, $duet, $at, $unscored, $combined, $engine)",
                ("$song", draft.SongId), ("$mode", DbEnum.Text(draft.Mode)), ("$duet", draft.Duet is { } d ? DbEnum.Text(d) : null), ("$at", DateTimeOffset.UtcNow),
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

            for (var slot = 0; slot < draft.Singers.Count; slot++)
            {
                c.Execute(
                    "INSERT INTO performance_singers (performance_id, slot, participant_id, voice) VALUES ($p, $s, $who, $v)",
                    ("$p", performance), ("$s", slot), ("$who", draft.Singers[slot].ParticipantId), ("$v", draft.Singers[slot].Voice));
            }

            if (draft.Analysis is { } analysis)
            {
                c.Execute("INSERT INTO performance_analyses (performance_id, data) VALUES ($p, $data)", ("$p", performance), ("$data", analysis));
            }

            return performance;
        });
        return Find(id)!;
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

    private List<Performance> Load(SqliteConnection c, string condition, params ReadOnlySpan<(string, object?)> args)
    {
        var rows = c.Query(
            $"SELECT p.id, p.song_id, p.mode, p.duet, p.sung_at, p.unscored, p.combined, p.engine FROM performances p {condition}",
            r => (Id: r.GetInt64(0), SongId: r.GetInt64(1), Mode: DbEnum.Parse<SingingMode>(r.GetString(2)), Duet: r.Text(3) is { } d ? DbEnum.Parse<DuetKind>(d) : (DuetKind?)null,
                At: r.Instant(4), Unscored: r.Text(5) is { } u ? DbEnum.Parse<UnscoredReason>(u) : (UnscoredReason?)null, Combined: r.Real(6), Engine: r.GetInt32(7)),
            args);

        // Os identificadores são números vindos do próprio banco; não há texto de fora na consulta.
        var ids = string.Join(',', rows.Select(r => r.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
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
                SELECT s.performance_id, s.voice, p.id, p.name, p.color, p.avatar, p.created_by
                FROM performance_singers s JOIN participants p ON p.id = s.participant_id WHERE s.performance_id IN ({ids}) ORDER BY s.performance_id, s.slot
                """,
                r => (Performance: r.GetInt64(0), Singer: new PerformanceSinger(new Participant(r.GetInt64(2), r.GetString(3), r.GetInt32(4), r.Text(5), r.GetString(6)), r.Int(1))))
            .ToLookup(s => s.Performance, s => s.Singer);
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
        })];
    }
}
