using KaraokePro.Core.Competitions;
using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Queue;

/// <summary>O pedido não faz sentido; a mensagem já está pronta para mostrar.</summary>
public sealed class QueueException(string message) : Exception(message);

/// <summary>
/// A fila mora no banco: cada mudança já fica gravada e sobrevive a uma queda de energia.
/// A posição é renumerada a cada alteração, o que é barato para o tamanho de uma fila.
/// </summary>
public sealed class QueueRepository(Database database, SongRepository songs)
{
    public const int MaxItems = 300;
    public const int MaxGroup = 12;

    /// <summary>Disparado depois de cada mudança gravada.</summary>
    public event Action? Changed;

    /// <summary>Quem está esperando, em ordem.</summary>
    public IReadOnlyList<QueueItem> Waiting() => Load("i.on_stage = 0");

    /// <summary>A que está no palco agora.</summary>
    public QueueItem? OnStage() => Load("i.on_stage = 1").FirstOrDefault();

    public QueueItem? Find(long id) => Load("i.id = $id", ("$id", id)).FirstOrDefault();

    public QueueItem Add(QueueRequest request, string deviceId, string deviceName, bool next = false)
    {
        var id = database.Write(c =>
        {
            var valid = Validate(c, request, null);
            if (c.Scalar<int>("SELECT COUNT(*) FROM queue_items") >= MaxItems)
            {
                throw new QueueException($"A fila já tem {MaxItems} músicas. Espere algumas tocarem.");
            }

            var position = next ? "SELECT COALESCE(MIN(position), 0) - 1 FROM queue_items WHERE on_stage = 0" : "SELECT COALESCE(MAX(position), 0) + 1 FROM queue_items";
            var item = c.Insert(
                $"""
                INSERT INTO queue_items (position, song_id, mode, duet, competition_id, added_by, added_by_name, added_at)
                VALUES (({position}), $song, $mode, $duet, $competition, $by, $name, $now)
                """,
                ("$song", valid.SongId), ("$mode", DbEnum.Text(valid.Mode)), ("$duet", valid.Duet is { } d ? DbEnum.Text(d) : null), ("$competition", valid.CompetitionId),
                ("$by", deviceId), ("$name", deviceName), ("$now", DateTimeOffset.UtcNow));
            SaveSingers(c, item, valid.Singers);
            Renumber(c);
            return item;
        });
        Changed?.Invoke();
        return Find(id)!;
    }

    /// <summary>Várias músicas de uma vez, sem ninguém escalado. Devolve quantas couberam.</summary>
    public IReadOnlyList<long> AddMany(IReadOnlyList<long> songIds, string deviceId, string deviceName)
    {
        var added = database.Write(c =>
        {
            var room = MaxItems - c.Scalar<int>("SELECT COUNT(*) FROM queue_items");
            var last = c.Scalar<int>("SELECT COALESCE(MAX(position), 0) FROM queue_items");
            return songIds.Take(Math.Max(0, room)).Select(song => c.Insert(
                "INSERT INTO queue_items (position, song_id, mode, added_by, added_by_name, added_at) VALUES ($p, $song, 'solo', $by, $name, $now)",
                ("$p", ++last), ("$song", song), ("$by", deviceId), ("$name", deviceName), ("$now", DateTimeOffset.UtcNow))).ToList();
        });
        Changed?.Invoke();
        return added;
    }

    /// <summary>Troca quem canta e como. Vale só enquanto a música espera.</summary>
    public QueueItem? Update(long id, QueueRequest request)
    {
        var found = database.Write(c =>
        {
            var song = c.Scalar<long?>("SELECT song_id FROM queue_items WHERE id = $id AND on_stage = 0", ("$id", id));
            if (song is null)
            {
                return false;
            }

            var valid = Validate(c, request with { SongId = song.Value }, id);
            c.Execute(
                "UPDATE queue_items SET mode = $mode, duet = $duet, competition_id = $competition WHERE id = $id",
                ("$id", id), ("$mode", DbEnum.Text(valid.Mode)), ("$duet", valid.Duet is { } d ? DbEnum.Text(d) : null), ("$competition", valid.CompetitionId));
            c.Execute("DELETE FROM queue_singers WHERE item_id = $id", ("$id", id));
            SaveSingers(c, id, valid.Singers);
            return true;
        });
        if (!found)
        {
            return null;
        }

        Changed?.Invoke();
        return Find(id);
    }

    public bool Remove(long id) => Change(c => c.Execute("DELETE FROM queue_items WHERE id = $id AND on_stage = 0", ("$id", id)) > 0);

    public bool Clear() => Change(c => c.Execute("DELETE FROM queue_items WHERE on_stage = 0") > 0);

    /// <summary>Leva a música para antes de outra; sem outra, para o fim.</summary>
    public bool Move(long id, long? beforeId) => Change(c =>
    {
        var order = c.Query("SELECT id FROM queue_items WHERE on_stage = 0 ORDER BY position", r => r.GetInt64(0));
        if (id == beforeId || !order.Remove(id))
        {
            return false;
        }

        var target = beforeId is null ? order.Count : order.IndexOf(beforeId.Value);
        order.Insert(target < 0 ? order.Count : target, id);
        SaveOrder(c, order);
        return true;
    });

    /// <summary>Tira a primeira da espera e a põe no palco.</summary>
    public QueueItem? TakeNext(long? id = null)
    {
        var taken = database.Write(c =>
        {
            var next = c.Scalar<long?>(
                """
                SELECT i.id FROM queue_items i JOIN songs s ON s.id = i.song_id
                WHERE i.on_stage = 0 AND s.available = 1 AND ($id IS NULL OR i.id = $id) ORDER BY i.position LIMIT 1
                """,
                ("$id", id));
            if (next is null)
            {
                return null;
            }

            c.Execute("DELETE FROM queue_items WHERE on_stage = 1");
            c.Execute("UPDATE queue_items SET on_stage = 1 WHERE id = $id", ("$id", next));
            return next;
        });
        if (taken is null)
        {
            return null;
        }

        Changed?.Invoke();
        return Find(taken.Value);
    }

    /// <summary>A apresentação acabou: sai da fila de vez.</summary>
    public void FinishOnStage() => Change(c => c.Execute("DELETE FROM queue_items WHERE on_stage = 1") > 0);

    /// <summary>Servidor reiniciado ou apresentação interrompida: volta a ser a próxima.</summary>
    public bool ReturnOnStage() => Change(c =>
    {
        var returned = c.Execute(
            "UPDATE queue_items SET on_stage = 0, position = (SELECT COALESCE(MIN(position), 0) - 1 FROM queue_items WHERE on_stage = 0) WHERE on_stage = 1") > 0;
        Renumber(c);
        return returned;
    });

    private bool Change(Func<SqliteConnection, bool> work)
    {
        var changed = database.Write(work);
        if (changed)
        {
            Changed?.Invoke();
        }

        return changed;
    }

    /// <param name="itemId">O pedido que está sendo alterado; nulo quando é novo.</param>
    private static QueueRequest Validate(SqliteConnection c, QueueRequest request, long? itemId)
    {
        var song = c.Query(
            "SELECT s.available, CASE WHEN r.problem IS NULL THEN COALESCE(r.parts, 0) ELSE 0 END FROM songs s LEFT JOIN song_references r ON r.song_id = s.id WHERE s.id = $id",
            r => (Available: r.Flag(0), Parts: r.GetInt32(1)), ("$id", request.SongId));
        if (song.Count == 0)
        {
            throw new QueueException("Essa música não está mais na biblioteca.");
        }

        if (!song[0].Available)
        {
            throw new QueueException("O arquivo dessa música não foi encontrado no computador.");
        }

        var people = request.Singers.DistinctBy(s => s.ParticipantId).ToList();
        foreach (var person in people)
        {
            if (c.Scalar<int>("SELECT COUNT(*) FROM participants WHERE id = $id AND archived = 0", ("$id", person.ParticipantId)) == 0)
            {
                throw new QueueException("Um dos participantes não está mais no cadastro.");
            }
        }

        switch (request.Mode)
        {
            case SingingMode.Solo when people.Count > 1:
                throw new QueueException("Sozinho é uma pessoa só. Escolha dueto, duelo ou grupo.");
            case SingingMode.Duet or SingingMode.Duel when people.Count != 2:
                throw new QueueException("Escolha duas pessoas.");
            case SingingMode.Group when people.Count is < 2 or > MaxGroup:
                throw new QueueException($"Um grupo tem de 2 a {MaxGroup} pessoas.");
        }

        DuetKind? duet = request.Mode switch
        {
            SingingMode.Duet => request.Duet ?? (song[0].Parts > 1 ? DuetKind.Parts : DuetKind.Together),
            SingingMode.Duel when request.Duet == DuetKind.Turns => DuetKind.Turns,
            _ => null,
        };
        switch (request.Mode, duet)
        {
            case (SingingMode.Duet, DuetKind.Parts) when song[0].Parts == 1:
                throw new QueueException("Essa música tem uma melodia só. Escolha alternar ou cantar juntos.");
            case (SingingMode.Duet, DuetKind.Turns):
                throw new QueueException("Cantar a música inteira um depois do outro é só no duelo.");
        }

        var valid = request with { Singers = people, Duet = duet };
        if (valid.CompetitionId is { } competition)
        {
            CompetitionRepository.RequirePlace(c, competition, valid, itemId);
        }

        return valid;
    }

    private static void SaveSingers(SqliteConnection c, long itemId, IReadOnlyList<SingerRequest> singers)
    {
        for (var slot = 0; slot < singers.Count; slot++)
        {
            c.Execute(
                "INSERT INTO queue_singers (item_id, slot, participant_id, microphone_id) VALUES ($i, $s, $p, $m)",
                ("$i", itemId), ("$s", slot), ("$p", singers[slot].ParticipantId), ("$m", singers[slot].MicrophoneId));
        }
    }

    private static void Renumber(SqliteConnection c)
        => SaveOrder(c, c.Query("SELECT id FROM queue_items WHERE on_stage = 0 ORDER BY position, id", r => r.GetInt64(0)));

    private static void SaveOrder(SqliteConnection c, IReadOnlyList<long> order)
    {
        using var update = c.Command("UPDATE queue_items SET position = $p WHERE id = $id", ("$p", 0), ("$id", 0L));
        for (var i = 0; i < order.Count; i++)
        {
            update.Parameters["$p"].Value = i + 1;
            update.Parameters["$id"].Value = order[i];
            update.ExecuteNonQuery();
        }
    }

    private List<QueueItem> Load(string condition, params ReadOnlySpan<(string, object?)> args)
    {
        using var c = database.Open();
        var singers = c.Query(
                $"""
                SELECT q.item_id, q.microphone_id, {ParticipantRepository.Columns}
                FROM queue_singers q JOIN participants p ON p.id = q.participant_id ORDER BY q.item_id, q.slot
                """,
                r => (Item: r.GetInt64(0), Singer: new Singer(ParticipantRepository.Read(r, 2), r.Text(1))))
            .ToLookup(x => x.Item, x => x.Singer);
        var rows = c.Query(
            $"""
            SELECT i.id, i.song_id, i.mode, i.duet, i.added_by, i.added_by_name, i.added_at, k.id, k.name
            FROM queue_items i LEFT JOIN competitions k ON k.id = i.competition_id AND k.ended_at IS NULL WHERE {condition} ORDER BY i.position
            """,
            r => (Id: r.GetInt64(0), SongId: r.GetInt64(1), Mode: DbEnum.Parse<SingingMode>(r.GetString(2)),
                Duet: r.Text(3) is { } d ? DbEnum.Parse<DuetKind>(d) : (DuetKind?)null, By: r.GetString(4), ByName: r.GetString(5), At: r.Instant(6),
                Competition: r.Long(7) is { } k ? new CompetitionName(k, r.GetString(8)) : null),
            args);
        var catalog = songs.FindMany(c, rows.Select(r => r.SongId));
        return [.. rows.Select(r => new QueueItem
        {
            Id = r.Id,
            Song = catalog[r.SongId],
            Mode = r.Mode,
            Duet = r.Duet,
            Singers = [.. singers[r.Id]],
            Competition = r.Competition,
            AddedBy = r.By,
            AddedByName = r.ByName,
            AddedAt = r.At,
        })];
    }
}
