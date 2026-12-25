using System.Net.WebSockets;
using System.Threading.Channels;
using KaraokePro.Core.Devices;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Realtime;

/// <summary>
/// Um aparelho conectado. A saída guarda só o estado mais novo de cada tópico: se o Wi-Fi do
/// tablet engasga, as versões antigas são descartadas em vez de se acumularem, e o servidor
/// nunca espera por ninguém.
/// </summary>
internal sealed class ClientConnection(long id, WebSocket socket, DeviceIdentity device) : IDisposable
{
    private const int MaxPendingEvents = 256;
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, ReadOnlyMemory<byte>> _latestState = [];
    private readonly Dictionary<string, long> _lastRevision = [];
    private readonly Queue<string> _stateOrder = new();
    private readonly Queue<ReadOnlyMemory<byte>> _events = new();
    private readonly HashSet<string> _topics = [];

    // Um lugar basta para acordar o envio. Quem publica pode chegar aqui depois que o aparelho
    // saiu, e escrever num canal parado não é erro.
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public long Id { get; } = id;

    public WebSocket Socket { get; } = socket;

    public DeviceIdentity Device { get; } = device;

    public CancellationTokenSource Closing { get; } = new();

    public bool IsSubscribed(string topic)
    {
        lock (_lock)
        {
            return _topics.Contains(topic);
        }
    }

    /// <summary>Assina um tópico. Devolve falso se já assinava.</summary>
    public bool Subscribe(string topic)
    {
        lock (_lock)
        {
            return _topics.Add(topic);
        }
    }

    public void Unsubscribe(string topic)
    {
        lock (_lock)
        {
            _topics.Remove(topic);
            _latestState.Remove(topic);
            _lastRevision.Remove(topic);
        }
    }

    public void EnqueueState(string topic, long revision, ReadOnlyMemory<byte> message)
    {
        lock (_lock)
        {
            if (_lastRevision.TryGetValue(topic, out var last) && revision < last)
            {
                return;
            }

            _lastRevision[topic] = revision;
            if (!_latestState.ContainsKey(topic))
            {
                _stateOrder.Enqueue(topic);
            }

            _latestState[topic] = message;
        }

        _signal.Writer.TryWrite(true);
    }

    public void EnqueueEvent(ReadOnlyMemory<byte> message)
    {
        lock (_lock)
        {
            if (_events.Count >= MaxPendingEvents)
            {
                _events.Dequeue();
            }

            _events.Enqueue(message);
        }

        _signal.Writer.TryWrite(true);
    }

    public async Task SendLoopAsync()
    {
        var closing = Closing.Token;
        await foreach (var _ in _signal.Reader.ReadAllAsync(closing))
        {
            while (TryTakeNext(out var message))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(closing);
                timeout.CancelAfter(SendTimeout);
                await Socket.SendAsync(message, WebSocketMessageType.Text, endOfMessage: true, timeout.Token);
            }
        }
    }

    public void Dispose() => Closing.Dispose();

    public bool CanSee(AccessRule rule) => rule.Permits(Device) || Device.Role == DeviceRole.Admin;

    private bool TryTakeNext(out ReadOnlyMemory<byte> message)
    {
        lock (_lock)
        {
            if (_events.TryDequeue(out message))
            {
                return true;
            }

            while (_stateOrder.TryDequeue(out var topic))
            {
                if (_latestState.Remove(topic, out message))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
