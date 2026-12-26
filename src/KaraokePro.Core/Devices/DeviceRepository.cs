using KaraokePro.Core.Data;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Devices;

public sealed class DeviceRepository(Database database)
{
    private const string Columns = "id, name, kind, platform, role, paired_by, created_at, last_seen_at, last_address";

    public IReadOnlyList<Device> List()
        => database.Read(c => c.Query($"SELECT {Columns} FROM devices ORDER BY last_seen_at DESC", Map));

    public Device? Find(string id)
        => database.Read(c => c.QueryFirst($"SELECT {Columns} FROM devices WHERE id = $id", Map, ("$id", id)));

    public Device? FindByTokenHash(byte[] tokenHash)
        => database.Read(c => c.QueryFirst($"SELECT {Columns} FROM devices WHERE token_hash = $h", Map, ("$h", tokenHash)));

    /// <summary>Grava o aparelho. Se o identificador já existe, troca o token: o anterior deixa de valer.</summary>
    public void Save(Device device, byte[] tokenHash) => database.Write(c => c.Execute(
        """
        INSERT INTO devices (id, name, kind, platform, role, token_hash, paired_by, created_at, last_seen_at, last_address)
        VALUES ($id, $name, $kind, $platform, $role, $hash, $by, $created, $seen, $address)
        ON CONFLICT (id) DO UPDATE SET
            name = excluded.name, kind = excluded.kind, platform = excluded.platform, role = excluded.role,
            token_hash = excluded.token_hash, paired_by = excluded.paired_by,
            last_seen_at = excluded.last_seen_at, last_address = excluded.last_address
        """,
        ("$id", device.Id), ("$name", device.Name), ("$kind", device.Kind.ToString()), ("$platform", device.Platform),
        ("$role", device.Role.ToString()), ("$hash", tokenHash), ("$by", device.PairedBy),
        ("$created", device.CreatedAt), ("$seen", device.LastSeenAt), ("$address", device.LastAddress)));

    public bool Update(string id, string name, DeviceRole role) => database.Write(c => c.Execute(
        "UPDATE devices SET name = $name, role = $role WHERE id = $id",
        ("$id", id), ("$name", name), ("$role", role.ToString()))) > 0;

    public void Touch(IReadOnlyCollection<KeyValuePair<string, DeviceVisit>> visits)
    {
        if (visits.Count == 0)
        {
            return;
        }

        database.Write(c =>
        {
            foreach (var (id, visit) in visits)
            {
                c.Execute(
                    "UPDATE devices SET last_seen_at = $t, last_address = COALESCE($a, last_address) WHERE id = $id",
                    ("$id", id), ("$t", visit.At), ("$a", visit.Address));
            }
        });
    }

    public bool Delete(string id) => database.Write(c => c.Execute("DELETE FROM devices WHERE id = $id", ("$id", id))) > 0;

    private static Device Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        Kind = Enum.Parse<DeviceKind>(r.GetString(2)),
        Platform = r.GetString(3),
        Role = Enum.Parse<DeviceRole>(r.GetString(4)),
        PairedBy = r.GetString(5),
        CreatedAt = r.Instant(6),
        LastSeenAt = r.Instant(7),
        LastAddress = r.Text(8),
    };
}
