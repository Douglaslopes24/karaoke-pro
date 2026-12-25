using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Performances;

/// <summary>
/// Recordes, rankings e perfis, contados na hora a partir do histórico: não há segunda via dos números que
/// possa discordar dele. As notas que contam são as da visão <c>own_scores</c>.
/// </summary>
public sealed class ScoreboardRepository(Database database, SongRepository songs)
{
    private const int RecentScores = 30;
    private const int BestSongs = 10;

    /// <param name="since">Só o que foi cantado a partir deste instante; nulo conta desde sempre.</param>
    public IReadOnlyList<RankedSinger> Ranking(RankingOrder order, DateTimeOffset? since = null) => database.Read(c => Ranking(c, order, since));

    /// <summary>As maiores notas de uma música, uma por pessoa. Quem cantou só a sua parte dela não disputa.</summary>
    public IReadOnlyList<SongMark> Marks(long songId, int limit = 5) => database.Read(c => c.Query(
        $"""
        SELECT o.total, o.performance_id, o.sung_at, {ParticipantRepository.Columns} FROM (
            SELECT *, ROW_NUMBER() OVER (PARTITION BY participant_id ORDER BY total DESC, performance_id) AS place FROM own_scores WHERE song_id = $song AND is_whole
        ) o JOIN participants p ON p.id = o.participant_id
        WHERE o.place = 1 ORDER BY o.total DESC, o.performance_id LIMIT $limit
        """,
        r => new SongMark(ParticipantRepository.Read(r, 3), r.GetDouble(0), r.GetInt64(1), r.Instant(2)),
        ("$song", songId), ("$limit", limit)));

    public Profile? Profile(long participantId) => database.Read(c =>
    {
        if (c.QueryFirst($"SELECT {ParticipantRepository.Columns} FROM participants p WHERE p.id = $who", r => ParticipantRepository.Read(r), ("$who", participantId)) is not { } person)
        {
            return null;
        }

        var (sung, different, last) = c.Query(
            """
            SELECT COUNT(*), COUNT(DISTINCT p.song_id), MAX(p.sung_at)
            FROM performance_singers s JOIN performances p ON p.id = s.performance_id WHERE s.participant_id = $who
            """,
            r => (r.GetInt32(0), r.GetInt32(1), r.InstantOrNull(2)), ("$who", participantId))[0];
        var scores = c.Query(
            "SELECT song_id, total, performance_id, sung_at, is_whole, pitch, accuracy, rhythm, continuity FROM own_scores WHERE participant_id = $who ORDER BY performance_id",
            r => (Song: r.GetInt64(0), Total: r.GetDouble(1), Performance: r.GetInt64(2), At: r.Instant(3), IsWhole: r.Flag(4), Criteria: new Criteria(r.GetDouble(5), r.GetDouble(6), r.Real(7), r.GetDouble(8))),
            ("$who", participantId));
        var recent = scores.TakeLast(RecentScores).ToList();
        var best = scores.GroupBy(s => s.Song).Select(g => g.MaxBy(s => s.Total)).OrderByDescending(s => s.Total).Take(BestSongs).ToList();
        var shown = recent.Concat(best).Select(s => s.Song).Distinct().ToList();
        var catalog = songs.FindMany(c, shown);
        var records = c.Query(
                $"SELECT song_id, MAX(total) FROM own_scores WHERE is_whole AND song_id IN ({string.Join(',', shown)}) GROUP BY song_id",
                r => (Song: r.GetInt64(0), Total: r.GetDouble(1)))
            .ToDictionary(r => r.Song, r => r.Total);
        var ranking = Ranking(c, RankingOrder.Best, null);
        return new Profile
        {
            Participant = person,
            Performances = sung,
            Songs = different,
            LastSungAt = last,
            Ranking = ranking.FirstOrDefault(r => r.Participant.Id == participantId),
            Ranked = ranking.Count,
            Criteria = scores.Count == 0 ? null : new Criteria(
                Round(scores.Average(s => s.Criteria.Pitch)),
                Round(scores.Average(s => s.Criteria.Accuracy)),
                scores.Average(s => s.Criteria.Rhythm) is { } rhythm ? Round(rhythm) : null,
                Round(scores.Average(s => s.Criteria.Continuity))),
            Recent = [.. recent.Select(Mark)],
            Marks = [.. best.Select(Mark)],
        };

        PersonMark Mark((long Song, double Total, long Performance, DateTimeOffset At, bool IsWhole, Criteria) s)
            => new(catalog[s.Song], s.Total, s.Performance, s.At, s.IsWhole && s.Total == records[s.Song]);
    });

    private static List<RankedSinger> Ranking(SqliteConnection c, RankingOrder order, DateTimeOffset? since)
    {
        var from = since ?? DateTimeOffset.UnixEpoch;
        var duels = c.Query(
                """
                SELECT o.participant_id, COUNT(*), SUM(o.total > r.total) FROM own_scores o
                JOIN own_scores r ON r.performance_id = o.performance_id AND r.voice <> o.voice
                WHERE o.mode = 'duel' AND o.sung_at >= $since GROUP BY o.participant_id
                """,
                r => (Person: r.GetInt64(0), Duels: r.GetInt32(1), Wins: r.GetInt32(2)), ("$since", from))
            .ToDictionary(d => d.Person);
        var rows = c.Query(
            $"""
            SELECT o.scores, o.best, o.average, {ParticipantRepository.Columns} FROM (
                SELECT participant_id, COUNT(*) AS scores, MAX(total) AS best, AVG(total) AS average FROM own_scores WHERE sung_at >= $since GROUP BY participant_id
            ) o JOIN participants p ON p.id = o.participant_id WHERE p.archived = 0
            """,
            r => (Scores: r.GetInt32(0), Best: r.GetDouble(1), Average: Round(r.GetDouble(2)), Person: ParticipantRepository.Read(r, 3)),
            ("$since", from));

        // Primeiro o que ordena; depois o que desempata, só para a ordem na tela não mudar sozinha.
        var ranked = rows
            .Select(r => (Row: r, Duels: duels.GetValueOrDefault(r.Person.Id)))
            .Where(r => order != RankingOrder.Duels || r.Duels.Duels > 0)
            .Select(r => (r.Row, r.Duels, Main: order switch { RankingOrder.Best => r.Row.Best, RankingOrder.Average => r.Row.Average, _ => r.Duels.Wins }))
            .OrderByDescending(r => r.Main)
            .ThenBy(r => order == RankingOrder.Duels ? r.Duels.Duels : 0)
            .ThenByDescending(r => r.Row.Average)
            .ThenBy(r => r.Row.Person.Id)
            .ToList();
        return [.. ranked.Select(r => new RankedSinger(1 + ranked.Count(other => other.Main > r.Main), r.Row.Person, r.Row.Scores, r.Row.Best, r.Row.Average, r.Duels.Duels, r.Duels.Wins))];
    }

    private static double Round(double value) => Math.Round(value, 1);
}
