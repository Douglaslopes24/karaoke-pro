using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Competitions;

/// <summary>O pedido não faz sentido; a mensagem já está pronta para mostrar.</summary>
public sealed class CompetitionException(string message) : Exception(message);

/// <summary>
/// As competições. A classificação e a chave são montadas na hora, a partir das apresentações que valeram, e
/// só vale nota sem ressalva: um microfone que falhou não elimina ninguém.
/// </summary>
public sealed class CompetitionRepository(Database database)
{
    public const int MaxName = 40;
    public const int MostSongs = 10;
    public const int MostPeople = 32;

    /// <summary>Todas as telas acompanham ao vivo as que estão valendo.</summary>
    public const int MostRunning = 5;

    private const int MaxPage = 100;

    public event Action? Changed;

    /// <summary>Primeiro as que estão valendo, depois as que acabaram, das mais novas para as mais antigas.</summary>
    public Page<Competition> List(int offset = 0, int limit = 20) => database.Read(c => new Page<Competition>(
        c.Scalar<int>("SELECT COUNT(*) FROM competitions"),
        Load(
            c,
            "ORDER BY k.ended_at IS NOT NULL, COALESCE(k.ended_at, k.created_at) DESC, k.id DESC LIMIT $limit OFFSET $offset",
            ("$limit", Math.Clamp(limit, 1, MaxPage)), ("$offset", Math.Max(0, offset)))));

    /// <summary>As que estão valendo e a última que acabou: o que as telas acompanham ao vivo.</summary>
    public IReadOnlyList<Competition> Current() => database.Read(c => Load(
        c,
        """
        WHERE k.ended_at IS NULL OR k.id = (SELECT id FROM competitions WHERE ended_at IS NOT NULL ORDER BY ended_at DESC, id DESC LIMIT 1)
        ORDER BY k.ended_at IS NOT NULL, k.created_at DESC, k.id DESC
        """));

    public Competition? Find(long id) => database.Read(c => Load(c, id));

    /// <param name="songsEach">Quantas músicas cada um canta nos pontos corridos; o mata-mata não usa.</param>
    /// <param name="draw">Sorteia os lugares na chave do mata-mata.</param>
    public Competition Create(string name, CompetitionKind kind, int songsEach, IReadOnlyList<long> people, Random? draw = null)
    {
        var clean = Clean(name);
        var entrants = people.Distinct().ToArray();
        if (entrants.Length is < 2 or > MostPeople)
        {
            throw new CompetitionException($"Escolha de 2 a {MostPeople} pessoas.");
        }

        if (kind == CompetitionKind.Knockout)
        {
            songsEach = 1;
            (draw ?? Random.Shared).Shuffle(entrants);
        }
        else if (songsEach is < 1 or > MostSongs)
        {
            throw new CompetitionException($"Cada um pode cantar de 1 a {MostSongs} músicas.");
        }

        var id = database.Write(c =>
        {
            RequireRoom(c);
            var competition = c.Insert(
                "INSERT INTO competitions (name, kind, songs_each, created_at) VALUES ($name, $kind, $songs, $now)",
                ("$name", clean), ("$kind", DbEnum.Text(kind)), ("$songs", songsEach), ("$now", DateTimeOffset.UtcNow));
            for (var seat = 0; seat < entrants.Length; seat++)
            {
                Seat(c, competition, seat, entrants[seat]);
            }

            return competition;
        });
        Changed?.Invoke();
        return Find(id)!;
    }

    public Competition? Rename(long id, string name)
    {
        var clean = Clean(name);
        return Change(id, (c, _) => c.Execute("UPDATE competitions SET name = $name WHERE id = $id", ("$id", id), ("$name", clean)));
    }

    /// <summary>Quem chegou depois entra nos pontos corridos. A chave do mata-mata já foi sorteada.</summary>
    public Competition? Enroll(long id, long participantId) => Change(id, (c, competition) =>
    {
        RequireOpenLeague(competition);
        if (competition.Standings.Any(s => s.Participant.Id == participantId))
        {
            return;
        }

        if (competition.Standings.Count >= MostPeople)
        {
            throw new CompetitionException($"O limite é de {MostPeople} pessoas.");
        }

        Seat(c, id, c.Scalar<int>("SELECT MAX(seat) + 1 FROM competition_entries WHERE competition_id = $id", ("$id", id)), participantId);
    });

    public Competition? Withdraw(long id, long participantId) => Change(id, (c, competition) =>
    {
        RequireOpenLeague(competition);
        if (competition.Standings.Count <= 2 && competition.Standings.Any(s => s.Participant.Id == participantId))
        {
            throw new CompetitionException("Uma competição precisa de pelo menos duas pessoas.");
        }

        c.Execute("DELETE FROM competition_entries WHERE competition_id = $id AND participant_id = $who", ("$id", id), ("$who", participantId));
        EndIfComplete(c, id);
    });

    /// <summary>Encerra como está, ou volta a valer.</summary>
    public Competition? SetEnded(long id, bool ended) => Change(id, (c, competition) =>
    {
        if (!ended && competition.Kind == CompetitionKind.Knockout && competition.Rounds[^1][0].WinnerId is not null)
        {
            throw new CompetitionException("A final já foi decidida. Para continuar, desfaça o resultado dela.");
        }

        if (ended != competition.EndedAt.HasValue)
        {
            if (!ended)
            {
                RequireRoom(c);
            }

            SetEnd(c, id, ended ? DateTimeOffset.UtcNow : null);
        }
    });

    /// <summary>Decide um confronto fora do palco, quando alguém desistiu ou o duelo não valeu; sem vencedor, desfaz.</summary>
    public Competition? Decide(long id, int round, int slot, long? winnerId) => Change(id, (c, competition) =>
    {
        if (competition.Rounds.ElementAtOrDefault(round)?.ElementAtOrDefault(slot) is not { First: { } first, Second: { } second })
        {
            throw new CompetitionException("Esse confronto ainda não tem os dois cantores.");
        }

        if (IsFollowed(competition, round, slot))
        {
            throw new CompetitionException("O confronto seguinte já foi decidido. Desfaça aquele primeiro.");
        }

        if (winnerId is not null && winnerId != first.Id && winnerId != second.Id)
        {
            throw new CompetitionException("Quem vence precisa ser um dos dois.");
        }

        c.Execute("DELETE FROM competition_matches WHERE competition_id = $id AND round = $round AND slot = $slot", ("$id", id), ("$round", round), ("$slot", slot));
        if (winnerId is { } winner)
        {
            Record(c, id, round, slot, winner, null);
        }

        Continue(c, competition, round);
    });

    public bool Delete(long id)
    {
        var deleted = database.Write(c => c.Execute("DELETE FROM competitions WHERE id = $id", ("$id", id))) > 0;
        if (deleted)
        {
            Changed?.Invoke();
        }

        return deleted;
    }

    /// <summary>
    /// Uma apresentação foi guardada, ou corrigida: decide o confronto dela e encerra a competição se era o
    /// que faltava. Corre na mesma gravação da apresentação, para uma nunca ficar sem a outra.
    /// </summary>
    internal static void Settle(SqliteConnection c, Performance performance)
    {
        if (performance.Competition is null || Load(c, performance.Competition.Id) is not { } competition)
        {
            return;
        }

        if (competition.Kind == CompetitionKind.Knockout)
        {
            Decide(c, competition, performance);
        }
        else if (competition.EndedAt is null)
        {
            EndIfComplete(c, competition.Id);
        }
    }

    /// <summary>
    /// Uma apresentação vai ser apagada: o confronto que ela decidiu volta a ficar aberto. Se a chave já andou,
    /// ou a competição já acabou, o resultado fica, só que sem a apresentação.
    /// </summary>
    internal static void Reopen(SqliteConnection c, long performanceId) => c.Execute(
        """
        DELETE FROM competition_matches AS m WHERE m.performance_id = $p
          AND EXISTS (SELECT 1 FROM competitions k WHERE k.id = m.competition_id AND k.ended_at IS NULL)
          AND NOT EXISTS (SELECT 1 FROM competition_matches n WHERE n.competition_id = m.competition_id AND n.round = m.round + 1 AND n.slot = m.slot / 2)
        """,
        ("$p", performanceId));

    /// <summary>Confere se um pedido da fila pode valer para a competição.</summary>
    /// <param name="itemId">O pedido que está sendo alterado; nulo quando é novo.</param>
    /// <exception cref="QueueException">Não pode, e a mensagem diz por quê.</exception>
    internal static void RequirePlace(SqliteConnection c, long id, QueueRequest request, long? itemId)
    {
        if (Load(c, id) is not { EndedAt: null } competition)
        {
            throw new QueueException("Essa competição já terminou.");
        }

        var people = request.Singers.Select(s => s.ParticipantId).ToList();

        // Quem já estava no pedido que está sendo alterado não perde o lugar para os que vieram depois.
        var waiting = c.Query(
                """
                SELECT s.participant_id, COUNT(*), MAX(i.id IS $item) FROM queue_items i JOIN queue_singers s ON s.item_id = i.id
                WHERE i.competition_id = $id GROUP BY s.participant_id
                """,
                r => (Person: r.GetInt64(0), Songs: r.GetInt32(1), HasPlace: r.Flag(2)), ("$id", id), ("$item", itemId))
            .ToDictionary(w => w.Person);
        if (competition.Kind == CompetitionKind.Knockout)
        {
            if (request.Mode != SingingMode.Duel || !competition.Rounds.SelectMany(r => r).Any(m => m.IsOpen && m.IsBetween(people[0], people[1])))
            {
                throw new QueueException($"{competition.Name} é mata-mata: só valem os duelos abertos na chave.");
            }

            if (people.Any(p => waiting.GetValueOrDefault(p) is { Songs: > 0, HasPlace: false }))
            {
                throw new QueueException("Esse duelo já está na fila.");
            }

            return;
        }

        if (request.Mode == SingingMode.Group)
        {
            throw new QueueException("A nota do grupo é de todos. Para valer na competição, cada um precisa do próprio microfone.");
        }

        var entrants = competition.Standings.Where(s => people.Contains(s.Participant.Id)).ToList();
        if (entrants.Count == 0)
        {
            throw new QueueException($"Quem vai cantar não está em {competition.Name}.");
        }

        if (entrants.All(s => waiting.GetValueOrDefault(s.Participant.Id) is { HasPlace: false } w && s.Scores.Count + w.Songs >= competition.SongsEach))
        {
            throw new QueueException($"{string.Join(" e ", entrants.Select(s => s.Participant.Name))}: todas as músicas de {competition.Name} já foram cantadas ou estão na fila.");
        }
    }

    private static bool IsFollowed(Competition competition, int round, int slot)
        => round + 1 < competition.Rounds.Count && competition.Rounds[round + 1][slot / 2].WinnerId is not null;

    private static void Decide(SqliteConnection c, Competition competition, Performance performance)
    {
        var matches = competition.Rounds.SelectMany((round, r) => round.Select((match, s) => (Round: r, Slot: s, Match: match))).ToList();
        var old = matches.Find(m => m.Match.PerformanceId == performance.Id);
        if (old.Match is not null)
        {
            // Uma correção não mexe no que a chave já usou para seguir.
            if (IsFollowed(competition, old.Round, old.Slot))
            {
                return;
            }

            c.Execute("DELETE FROM competition_matches WHERE performance_id = $p", ("$p", performance.Id));
            Continue(c, competition, old.Round);
        }

        if (performance is { Winner: { } voice, Voices: [{ Confidence: Confidence.Reliable }, { Confidence: Confidence.Reliable }], Singers: [var one, var other] }
            && matches.Find(m => (m.Match.IsOpen || m.Match.PerformanceId == performance.Id) && m.Match.IsBetween(one.Participant.Id, other.Participant.Id)) is { Match: not null } match)
        {
            Record(c, competition.Id, match.Round, match.Slot, (one.Voice == voice ? one : other).Participant.Id, performance.Id);
            Continue(c, competition, match.Round);
        }
    }

    /// <summary>Um confronto mudou. É a final que encerra o mata-mata: decidida, ele acaba; desfeita, volta a valer.</summary>
    private static void Continue(SqliteConnection c, Competition competition, int round)
    {
        if (round == competition.Rounds.Count - 1)
        {
            SetEnd(c, competition.Id, null);
            EndIfComplete(c, competition.Id);
        }
    }

    private static void Record(SqliteConnection c, long id, int round, int slot, long winner, long? performance) => c.Execute(
        "INSERT OR REPLACE INTO competition_matches (competition_id, round, slot, winner_id, performance_id) VALUES ($id, $round, $slot, $winner, $performance)",
        ("$id", id), ("$round", round), ("$slot", slot), ("$winner", winner), ("$performance", performance));

    private static void EndIfComplete(SqliteConnection c, long id)
    {
        var competition = Load(c, id)!;
        if (competition.Kind == CompetitionKind.League ? competition.Standings.All(s => s.Scores.Count == competition.SongsEach) : competition.Rounds[^1][0].WinnerId is not null)
        {
            SetEnd(c, id, DateTimeOffset.UtcNow);
        }
    }

    private static void SetEnd(SqliteConnection c, long id, DateTimeOffset? at) => c.Execute("UPDATE competitions SET ended_at = $at WHERE id = $id", ("$id", id), ("$at", at));

    private static void Seat(SqliteConnection c, long competition, int seat, long person)
    {
        var seated = c.Execute(
            "INSERT INTO competition_entries (competition_id, seat, participant_id) SELECT $id, $seat, id FROM participants WHERE id = $who AND archived = 0",
            ("$id", competition), ("$seat", seat), ("$who", person));
        if (seated == 0)
        {
            throw new CompetitionException("Um dos participantes não está mais no cadastro.");
        }
    }

    private static void RequireRoom(SqliteConnection c)
    {
        if (c.Scalar<int>("SELECT COUNT(*) FROM competitions WHERE ended_at IS NULL") >= MostRunning)
        {
            throw new CompetitionException($"Já há {MostRunning} competições valendo. Encerre uma delas primeiro.");
        }
    }

    private static void RequireOpenLeague(Competition competition)
    {
        if (competition.Kind != CompetitionKind.League)
        {
            throw new CompetitionException("A chave do mata-mata já foi sorteada. Para mudar quem participa, crie outra competição.");
        }

        if (competition.EndedAt is not null)
        {
            throw new CompetitionException("Essa competição já terminou.");
        }
    }

    private static string Clean(string name)
    {
        var clean = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? throw new CompetitionException("Dê um nome à competição.") : clean.Length <= MaxName ? clean : clean[..MaxName].TrimEnd();
    }

    /// <returns>Como ela ficou; nulo se não existe.</returns>
    private Competition? Change(long id, Action<SqliteConnection, Competition> work)
    {
        var after = database.Write(c =>
        {
            if (Load(c, id) is not { } competition)
            {
                return null;
            }

            work(c, competition);
            return Load(c, id);
        });
        if (after is not null)
        {
            Changed?.Invoke();
        }

        return after;
    }

    private static Competition? Load(SqliteConnection c, long id) => Load(c, "WHERE k.id = $id", ("$id", id)).FirstOrDefault();

    private static List<Competition> Load(SqliteConnection c, string condition, params ReadOnlySpan<(string, object?)> args)
    {
        var rows = c.Query(
            $"SELECT k.id, k.name, k.kind, k.songs_each, k.created_at, k.ended_at FROM competitions k {condition}",
            r => (Id: r.GetInt64(0), Name: r.GetString(1), Kind: DbEnum.Parse<CompetitionKind>(r.GetString(2)), SongsEach: r.GetInt32(3), CreatedAt: r.Instant(4), EndedAt: r.InstantOrNull(5)),
            args);

        // Os identificadores são números vindos do próprio banco; não há texto de fora nas consultas.
        var ids = string.Join(',', rows.Select(r => r.Id));
        var entrants = c.Query(
                $"SELECT e.competition_id, {ParticipantRepository.Columns} FROM competition_entries e JOIN participants p ON p.id = e.participant_id WHERE e.competition_id IN ({ids}) ORDER BY e.seat",
                r => (Competition: r.GetInt64(0), Person: ParticipantRepository.Read(r, 1)))
            .ToLookup(e => e.Competition, e => e.Person);
        var scores = c.Query(
                $"SELECT o.competition_id, o.participant_id, o.performance_id, s.title, o.total FROM own_scores o JOIN songs s ON s.id = o.song_id WHERE o.competition_id IN ({ids}) ORDER BY o.performance_id",
                r => (Key: (r.GetInt64(0), r.GetInt64(1)), Score: new CountedScore(r.GetInt64(2), r.GetString(3), r.GetDouble(4))))
            .ToLookup(s => s.Key, s => s.Score);
        var totals = c.Query(
                $"""
                SELECT s.performance_id, s.participant_id, v.total FROM performance_singers s
                JOIN performance_voices v ON v.performance_id = s.performance_id AND v.voice = s.voice
                WHERE s.performance_id IN (SELECT performance_id FROM competition_matches WHERE competition_id IN ({ids}))
                """,
                r => (Performance: r.GetInt64(0), Person: r.GetInt64(1), Total: r.Real(2)))
            .ToLookup(t => (long?)t.Performance);
        var decisions = c.Query(
                $"SELECT competition_id, round, slot, winner_id, performance_id FROM competition_matches WHERE competition_id IN ({ids})",
                r => (Competition: r.GetInt64(0), Match: (r.GetInt32(1), r.GetInt32(2)), Winner: r.GetInt64(3), Performance: r.Long(4)))
            .ToLookup(d => d.Competition);
        return [.. rows.Select(r => new Competition
        {
            Id = r.Id,
            Name = r.Name,
            Kind = r.Kind,
            SongsEach = r.SongsEach,
            CreatedAt = r.CreatedAt,
            EndedAt = r.EndedAt,
            Standings = r.Kind == CompetitionKind.League ? Rank([.. entrants[r.Id].Select(p => (p, scores[(r.Id, p.Id)].Take(r.SongsEach).ToList()))]) : [],
            Rounds = r.Kind == CompetitionKind.Knockout
                ? Bracket.Build([.. entrants[r.Id]], decisions[r.Id].ToDictionary(d => d.Match, d => new Decision(d.Winner, d.Performance, totals[d.Performance].ToDictionary(t => t.Person, t => t.Total))))
                : [],
        })];
    }

    private static List<Standing> Rank(IReadOnlyList<(Participant Person, List<CountedScore> Scores)> entrants)
    {
        var points = entrants.Select(e => (e.Person, e.Scores, Points: Math.Round(e.Scores.Sum(s => s.Total), 1))).OrderByDescending(e => e.Points).ToList();
        return [.. points.Select(e => new Standing(1 + points.Count(other => other.Points > e.Points), e.Person, e.Points, e.Scores))];
    }
}
