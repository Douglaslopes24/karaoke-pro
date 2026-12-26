using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using KaraokePro.Core.Devices;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Server.Security;

/// <summary>
/// Aparelhos pareados. O token fica só no aparelho; aqui e no banco existe apenas o hash dele,
/// então uma cópia do banco não serve para entrar no servidor.
/// </summary>
public sealed class DeviceDirectory(DeviceRepository repository, TimeProvider time) : IDisposable
{
    private readonly ConcurrentDictionary<string, Device> _byTokenHash = new();

    /// <summary>
    /// Quando cada um apareceu, enquanto não vai para o banco. Todo pedido passa por aqui, e nenhum pode esperar
    /// o disco, ou ser recusado por ele, só para a lista dizer "visto ontem".
    /// </summary>
    private readonly ConcurrentDictionary<string, DeviceVisit> _visits = new();

    /// <summary>O aparelho perdeu o acesso ou mudou de papel: as conexões dele precisam ser refeitas.</summary>
    public event Action<string>? AccessChanged;

    public event Action? ListChanged;

    public IReadOnlyList<Device> List() => [.. repository.List().Select(Latest).OrderByDescending(d => d.LastSeenAt)];

    public Device? Find(string id) => repository.Find(id) is { } device ? Latest(device) : null;

    public Device? Authenticate(string? token, string? address)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 128)
        {
            return null;
        }

        var hash = Hash(token);
        var key = Convert.ToHexString(hash);
        if (!_byTokenHash.TryGetValue(key, out var device))
        {
            device = repository.FindByTokenHash(hash);
            if (device is null)
            {
                return null;
            }

            _byTokenHash[key] = device;
        }

        See(device.Id, address);
        return device;
    }

    /// <summary>O aparelho está aqui agora: fez um pedido, ou a conexão dele abriu ou caiu neste instante.</summary>
    public void See(string id, string? address = null) => _visits.AddOrUpdate(
        id,
        _ => new DeviceVisit(time.GetUtcNow(), address),
        (_, visit) => new DeviceVisit(time.GetUtcNow(), address ?? visit.Address));

    /// <summary>Registra um aparelho e devolve o token dele. Só existe neste momento em texto claro.</summary>
    public (Device Device, string Token) Register(string? fixedId, string name, DeviceKind kind, string platform, DeviceRole role, string pairedBy, string? address)
    {
        var now = time.GetUtcNow();
        var device = new Device
        {
            Id = fixedId ?? Guid.NewGuid().ToString("N"),
            Name = CleanName(name, platform),
            Kind = kind,
            Platform = platform,
            Role = role,
            PairedBy = pairedBy,
            CreatedAt = now,
            LastSeenAt = now,
            LastAddress = address,
        };
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        Forget(device.Id);
        repository.Save(device, Hash(token));
        _visits.TryRemove(device.Id, out _);
        ListChanged?.Invoke();
        return (device, token);
    }

    public Device? Update(string id, string name, DeviceRole role)
    {
        var current = repository.Find(id);
        if (current is null)
        {
            return null;
        }

        repository.Update(id, CleanName(name, current.Platform), role);
        Forget(id);
        if (current.Role != role)
        {
            AccessChanged?.Invoke(id);
        }

        ListChanged?.Invoke();
        return Find(id);
    }

    public bool Remove(string id)
    {
        var removed = repository.Delete(id);
        Forget(id);
        if (removed)
        {
            AccessChanged?.Invoke(id);
            ListChanged?.Invoke();
        }

        return removed;
    }

    /// <summary>Leva para o banco quando cada um apareceu.</summary>
    public void SaveVisits()
    {
        var visits = _visits.ToArray();
        repository.Touch(visits);
        foreach (var visit in visits)
        {
            // Quem apareceu de novo durante a gravação fica para a próxima.
            _visits.TryRemove(visit);
        }
    }

    public void Dispose()
    {
        try
        {
            SaveVisits();
        }
        catch (SqliteException)
        {
            // Fica no banco a última vez que deu para gravar.
        }
    }

    private Device Latest(Device device) => _visits.TryGetValue(device.Id, out var visit)
        ? device with { LastSeenAt = visit.At, LastAddress = visit.Address ?? device.LastAddress }
        : device;

    private void Forget(string deviceId)
    {
        foreach (var entry in _byTokenHash.Where(e => e.Value.Id == deviceId).ToList())
        {
            _byTokenHash.TryRemove(entry.Key, out _);
        }
    }

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static string CleanName(string name, string platform)
    {
        var clean = new string([.. name.Where(ch => !char.IsControl(ch))]).Trim();
        if (clean.Length == 0)
        {
            clean = platform;
        }

        return clean.Length > 40 ? clean[..40].TrimEnd() : clean;
    }
}
