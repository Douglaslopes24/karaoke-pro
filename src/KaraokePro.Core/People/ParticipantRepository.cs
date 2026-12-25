using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.People;

/// <summary>Já existe alguém com esse nome (acentos e maiúsculas não contam como diferença).</summary>
public sealed class DuplicateParticipantException(string name) : Exception($"Já existe um participante chamado {name}.");

public sealed class ParticipantRepository(Database database)
{
    private const string Columns = "id, name, color, avatar, created_by";

    public event Action? Changed;

    public IReadOnlyList<Participant> List() => database.Read(c => c.Query($"SELECT {Columns} FROM participants WHERE archived = 0 ORDER BY sort_key", Map));

    /// <summary>Inclui os removidos: o histórico ainda aponta para eles.</summary>
    public Participant? Find(long id) => database.Read(c => c.QueryFirst($"SELECT {Columns} FROM participants WHERE id = $id", Map, ("$id", id)));

    public Participant Add(string name, string createdBy, int? color = null)
    {
        var clean = Clean(name);
        var participant = Unique(clean, () => database.Write(c =>
        {
            // Sem cor escolhida, usa a menos repetida entre os que já estão na lista.
            var ink = color ?? c.Scalar<int>(
                """
                WITH RECURSIVE inks (i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM inks WHERE i + 1 < $n)
                SELECT i FROM inks ORDER BY (SELECT COUNT(*) FROM participants p WHERE p.color = i AND p.archived = 0), i LIMIT 1
                """,
                ("$n", Participant.Colors));
            var id = c.Insert(
                "INSERT INTO participants (name, sort_key, color, created_by, created_at) VALUES ($n, $k, $c, $by, $t)",
                ("$n", clean), ("$k", TextKey.Of(clean)), ("$c", Math.Clamp(ink, 0, Participant.Colors - 1)), ("$by", createdBy), ("$t", DateTimeOffset.UtcNow));
            return new Participant(id, clean, ink, null, createdBy);
        }));
        Changed?.Invoke();
        return participant;
    }

    public Participant? Update(long id, string name, int color)
    {
        var clean = Clean(name);
        var changed = Unique(clean, () => database.Write(c => c.Execute(
            "UPDATE participants SET name = $n, sort_key = $k, color = $c WHERE id = $id AND archived = 0",
            ("$id", id), ("$n", clean), ("$k", TextKey.Of(clean)), ("$c", Math.Clamp(color, 0, Participant.Colors - 1)))));
        if (changed == 0)
        {
            return null;
        }

        Changed?.Invoke();
        return Find(id);
    }

    /// <summary>Troca a foto e devolve o arquivo anterior, para quem chama apagar.</summary>
    public string? SetAvatar(long id, string? avatar)
    {
        var previous = Find(id)?.Avatar;
        database.Write(c => c.Execute("UPDATE participants SET avatar = $a WHERE id = $id", ("$id", id), ("$a", avatar)));
        Changed?.Invoke();
        return previous;
    }

    /// <summary>Tira da lista sem apagar: apresentações e recordes antigos continuam com o nome.</summary>
    public bool Archive(long id)
    {
        var archived = database.Write(c =>
        {
            c.Execute("DELETE FROM queue_singers WHERE participant_id = $id", ("$id", id));
            return c.Execute("UPDATE participants SET archived = 1 WHERE id = $id AND archived = 0", ("$id", id)) > 0;
        });
        if (archived)
        {
            Changed?.Invoke();
        }

        return archived;
    }

    private static T Unique<T>(string name, Func<T> write)
    {
        try
        {
            return write();
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 19)
        {
            throw new DuplicateParticipantException(name);
        }
    }

    private static string Clean(string name)
    {
        var clean = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0)
        {
            throw new ArgumentException("Escreva o nome do participante.");
        }

        return clean.Length <= Participant.MaxName ? clean : clean[..Participant.MaxName].TrimEnd();
    }

    private static Participant Map(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.Text(3), r.GetString(4));
}
