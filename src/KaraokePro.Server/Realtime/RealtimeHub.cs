using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using KaraokePro.Core.Settings;
using KaraokePro.Core.Time;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Realtime;

/// <summary>
/// Distribui o estado do karaokê para tablets, celulares, painel e televisão.
///
/// Cada assunto é um tópico (fila, reprodução, aparelhos...) cujo estado completo é enviado a
/// cada mudança, com número de revisão. Quem se conecta, ou volta depois de uma queda, recebe o
/// estado inteiro de novo; não existe histórico de mudanças para perder.
/// </summary>
public sealed class RealtimeHub(IMonotonicClock clock, ILogger<RealtimeHub> log)
{
    private const int MaxIncomingMessage = 16 * 1024;

    /// <summary>Uma tela manda poucas mensagens por segundo. Quem passa disto espera, e não tira o lugar dos outros.</summary>
    private const int MostPerSecond = 100;

    private readonly ConcurrentDictionary<long, ClientConnection> _clients = new();
    private readonly ConcurrentDictionary<string, Topic> _topics = new();
    private long _nextClientId;

    /// <summary>Muda a cada vez que o servidor inicia; avisa os clientes de que as revisões recomeçaram.</summary>
    public string Epoch { get; } = Guid.NewGuid().ToString("N")[..12];

    /// <summary>Um aparelho conectou ou desconectou.</summary>
    public event Action<DeviceIdentity>? PresenceChanged;

    /// <summary>Alguém passou a ouvir, ou deixou de ouvir, algum tópico.</summary>
    public event Action? AudienceChanged;

    public int ConnectionCount => _clients.Count;

    public bool IsOnline(string deviceId) => _clients.Values.Any(c => c.Device.Id == deviceId);

    public IReadOnlyCollection<string> OnlineDeviceIds() => _clients.Values.Select(c => c.Device.Id).ToHashSet();

    /// <summary>Existe alguém ouvindo este tópico? Evita calcular o que ninguém vai receber.</summary>
    public bool HasSubscribers(string topic) => _clients.Values.Any(c => c.IsSubscribed(topic));

    public void DefineTopic(string name, AccessRule rule, Func<object?> snapshot)
    {
        if (!_topics.TryAdd(name, new Topic(name, rule, snapshot)))
        {
            throw new InvalidOperationException($"O tópico {name} já existe.");
        }
    }

    /// <summary>
    /// Relê o estado do tópico e envia a quem assina. A revisão é tirada antes da leitura e
    /// nenhuma trava fica presa durante ela, então quem chama pode estar com as próprias travas.
    /// A mensagem de maior revisão sempre contém a última mudança.
    /// </summary>
    public void Publish(string name)
    {
        var topic = _topics[name];
        var revision = topic.NextRevision();
        var audience = Audience(topic);
        if (audience.Count > 0)
        {
            Send(topic, revision, topic.Snapshot(), audience);
        }
    }

    /// <summary>Estado de alta frequência (medidores, pontuação ao vivo): envia o valor dado, sem reler o tópico.</summary>
    public void PublishLive(string name, object data)
    {
        var topic = _topics[name];
        var audience = Audience(topic);
        if (audience.Count > 0)
        {
            Send(topic, topic.NextRevision(), data, audience);
        }
    }

    /// <summary>Aviso pontual, entregue em ordem a quem assina o tópico.</summary>
    public void Notify(string topicName, string name, object? data = null)
    {
        var message = Serialize(new { t = "event", topic = topicName, name, data });
        foreach (var client in Audience(_topics[topicName]))
        {
            client.EnqueueEvent(message);
        }
    }

    /// <summary>Encerra as conexões de um aparelho que perdeu o acesso ou mudou de papel.</summary>
    public void Disconnect(string deviceId)
    {
        foreach (var client in _clients.Values.Where(c => c.Device.Id == deviceId))
        {
            client.EnqueueEvent(Serialize(new { t = "access-changed" }));
            _ = Task.Run(async () =>
            {
                // Tempo para o aviso sair antes de cortar.
                await Task.Delay(150);
                TryCancel(client);
            });
        }
    }

    public async Task HandleAsync(WebSocket socket, DeviceIdentity device, CancellationToken aborted)
    {
        var client = new ClientConnection(Interlocked.Increment(ref _nextClientId), socket, device);
        using var registration = aborted.Register(() => TryCancel(client));
        client.EnqueueEvent(Serialize(new
        {
            t = "hello",
            epoch = Epoch,
            now = clock.NowMs,
            device = new { id = device.Id, name = device.Name, role = device.Role, kind = device.Kind },
        }));
        _clients[client.Id] = client;
        log.LogInformation("{Device} conectou ({Role})", device.Name, device.Role);
        PresenceChanged?.Invoke(device);

        var sending = Task.CompletedTask;
        try
        {
            sending = Task.Run(client.SendLoopAsync, CancellationToken.None);
            var receiving = ReceiveLoopAsync(client);
            await Task.WhenAny(sending, receiving);
        }
        finally
        {
            _clients.TryRemove(client.Id, out _);
            TryCancel(client);
            await CloseQuietlyAsync(socket);
            await IgnoreErrors(sending);
            client.Dispose();
            log.LogInformation("{Device} desconectou", device.Name);
            PresenceChanged?.Invoke(device);
            AudienceChanged?.Invoke();
        }
    }

    private async Task ReceiveLoopAsync(ClientConnection client)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaxIncomingMessage);
        var second = Stopwatch.StartNew();
        var heard = 0;
        try
        {
            while (client.Socket.State == WebSocketState.Open)
            {
                if (heard == MostPerSecond)
                {
                    var rest = TimeSpan.FromSeconds(1) - second.Elapsed;
                    if (rest > TimeSpan.Zero)
                    {
                        await Task.Delay(rest, client.Closing.Token);
                    }

                    second.Restart();
                    heard = 0;
                }

                var length = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    if (length == MaxIncomingMessage)
                    {
                        log.LogWarning("{Device} mandou uma mensagem grande demais e foi desconectado", client.Device.Name);
                        return;
                    }

                    part = await client.Socket.ReceiveAsync(buffer.AsMemory(length, MaxIncomingMessage - length), client.Closing.Token);
                    if (part.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    length += part.Count;
                }
                while (!part.EndOfMessage);

                heard++;
                HandleMessage(client, buffer.AsMemory(0, length));
            }
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or ObjectDisposedException)
        {
            // Queda de rede ou encerramento: o cliente reconecta sozinho.
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void HandleMessage(ClientConnection client, ReadOnlyMemory<byte> message)
    {
        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            switch (root.GetProperty("t").GetString())
            {
                case "ping":
                    // Resposta imediata: é com ela que o cliente mede a diferença entre os relógios.
                    client.EnqueueEvent(Serialize(new { t = "pong", c = root.GetProperty("c").GetDouble(), s = clock.NowMs }));
                    break;

                case "subscribe":
                    foreach (var name in root.GetProperty("topics").EnumerateArray())
                    {
                        Subscribe(client, name.GetString() ?? "");
                    }

                    AudienceChanged?.Invoke();
                    break;

                case "unsubscribe":
                    foreach (var name in root.GetProperty("topics").EnumerateArray())
                    {
                        client.Unsubscribe(name.GetString() ?? "");
                    }

                    AudienceChanged?.Invoke();
                    break;
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            log.LogDebug(error, "Mensagem inválida de {Device} ignorada", client.Device.Name);
        }
    }

    private void Subscribe(ClientConnection client, string name)
    {
        if (!_topics.TryGetValue(name, out var topic) || !client.CanSee(topic.Rule))
        {
            client.EnqueueEvent(Serialize(new { t = "denied", topic = name }));
            return;
        }

        // Assina antes de ler: uma mudança que aconteça no meio chega com revisão maior.
        client.Subscribe(name);
        Send(topic, topic.Revision, topic.Snapshot(), [client]);
    }

    private static void Send(Topic topic, long revision, object? data, List<ClientConnection> audience)
    {
        var message = Serialize(new { t = "state", topic = topic.Name, rev = revision, data });
        foreach (var client in audience)
        {
            client.EnqueueState(topic.Name, revision, message);
        }
    }

    private List<ClientConnection> Audience(Topic topic) => [.. _clients.Values.Where(c => c.IsSubscribed(topic.Name))];

    private static ReadOnlyMemory<byte> Serialize<T>(T message) => JsonSerializer.SerializeToUtf8Bytes(message, SettingsStore.Json);

    private static void TryCancel(ClientConnection client)
    {
        try
        {
            client.Closing.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Já encerrada.
        }
    }

    private static async Task CloseQuietlyAsync(WebSocket socket)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await IgnoreErrors(socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token));
    }

    private static async Task IgnoreErrors(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or ObjectDisposedException or IOException)
        {
            // Encerrando de qualquer forma.
        }
    }

    private sealed class Topic(string name, AccessRule rule, Func<object?> snapshot)
    {
        public string Name { get; } = name;

        public AccessRule Rule { get; } = rule;

        public Func<object?> Snapshot { get; } = snapshot;

        public long Revision => Interlocked.Read(ref _revision);

        private long _revision;

        public long NextRevision() => Interlocked.Increment(ref _revision);
    }
}
