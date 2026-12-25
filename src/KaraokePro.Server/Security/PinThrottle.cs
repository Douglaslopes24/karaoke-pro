using System.Net;
using System.Net.Sockets;

namespace KaraokePro.Server.Security;

/// <summary>
/// Limita tentativas de PIN. Cada endereço tem poucas chances antes de esperar, e a espera dobra.
/// Um limite geral cobre quem troca de endereço para continuar tentando.
/// </summary>
internal sealed class PinThrottle(TimeProvider time)
{
    internal const int FreeAttempts = 5;
    internal const int GlobalLimit = 60;

    private static readonly TimeSpan FirstBlock = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LongestBlock = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Forgive = TimeSpan.FromHours(1);
    private static readonly TimeSpan GlobalWindow = TimeSpan.FromMinutes(10);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _entries = [];
    private readonly Queue<DateTimeOffset> _recentFailures = new();

    public TimeSpan? BlockedFor(IPAddress? address)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            while (_recentFailures.TryPeek(out var oldest) && now - oldest > GlobalWindow)
            {
                _recentFailures.Dequeue();
            }

            if (_recentFailures.Count >= GlobalLimit)
            {
                return GlobalWindow - (now - _recentFailures.Peek());
            }

            return _entries.TryGetValue(Key(address), out var entry) && entry.BlockedUntil > now
                ? entry.BlockedUntil - now
                : null;
        }
    }

    public void RecordFailure(IPAddress? address)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            foreach (var stale in _entries.Where(e => now - e.Value.LastFailure > Forgive).Select(e => e.Key).ToList())
            {
                _entries.Remove(stale);
            }

            var key = Key(address);
            var entry = _entries.GetValueOrDefault(key) ?? new Entry();
            entry.Failures++;
            entry.LastFailure = now;
            if (entry.Failures >= FreeAttempts)
            {
                var block = FirstBlock * Math.Pow(2, Math.Min(entry.Failures - FreeAttempts, 10));
                entry.BlockedUntil = now + (block > LongestBlock ? LongestBlock : block);
            }

            _entries[key] = entry;
            _recentFailures.Enqueue(now);
        }
    }

    public void RecordSuccess(IPAddress? address)
    {
        lock (_lock)
        {
            _entries.Remove(Key(address));
        }
    }

    /// <summary>Em IPv6 um único aparelho dispõe de um bloco /64 inteiro; por isso ele conta como um só.</summary>
    private static string Key(IPAddress? address)
    {
        if (address is null)
        {
            return "?";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8))
            : address.ToString();
    }

    private sealed class Entry
    {
        public int Failures { get; set; }

        public DateTimeOffset LastFailure { get; set; }

        public DateTimeOffset BlockedUntil { get; set; }
    }
}
