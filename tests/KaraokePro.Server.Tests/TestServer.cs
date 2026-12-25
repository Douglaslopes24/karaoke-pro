using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Library;
using KaraokePro.Server.Security;
using Microsoft.Extensions.DependencyInjection;

namespace KaraokePro.Server.Tests;

/// <summary>Servidor de verdade, numa porta livre e com uma pasta de dados temporária.</summary>
public sealed class TestServer : IAsyncDisposable
{
    private readonly bool _ownsFolder;

    private TestServer(KaraokeServer server, string folder, bool ownsFolder)
    {
        Server = server;
        Folder = folder;
        _ownsFolder = ownsFolder;
    }

    public KaraokeServer Server { get; }

    public string Folder { get; }

    public Uri Url => new(Server.LocalUrl);

    public static async Task<TestServer> StartAsync(string? folder = null, int port = 0, Action<IServiceCollection>? configure = null, Func<KaraokeServerOptions, KaraokeServerOptions>? options = null)
    {
        var data = folder ?? Directory.CreateTempSubdirectory("karaokepro-srv-").FullName;
        var baseOptions = new KaraokeServerOptions
        {
            DataDirectory = data,
            HttpPort = port,
            EnableHttps = false,
            EnableDiscovery = false,
            MusicFolder = Path.Combine(data, "musicas"),
            DemoFolder = null,
            SilentSound = true,
            ConfigureServices = configure,
        };
        var server = await KaraokeServer.StartAsync(options?.Invoke(baseOptions) ?? baseOptions);
        var test = new TestServer(server, data, folder is null);
        // Músicas postas direto no banco não podem ser dadas como sumidas pela varredura de abertura.
        await test.UntilAsync(() => test.Get<LibraryService>().State.FinishedAt is not null, "a varredura de abertura");
        return test;
    }

    /// <summary>Pasta que a biblioteca acompanha.</summary>
    public string Music => Path.Combine(Folder, "musicas");

    public async Task UntilAsync(Func<bool> condition, string description, int timeoutMs = 10_000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.ElapsedMilliseconds < timeoutMs, $"Não aconteceu a tempo: {description}.");
            await Task.Delay(5);
        }
    }

    public T Get<T>()
        where T : notnull => Server.Services.GetRequiredService<T>();

    public TestClient Client() => new(Url);

    /// <summary>Um aparelho já pareado com o papel pedido.</summary>
    public async Task<TestClient> PairAsync(DeviceRole role = DeviceRole.Operator, string name = "Tablet", DeviceKind kind = DeviceKind.Tablet)
    {
        var client = Client();
        var ticket = Get<PairingService>().CreateLocalTicket(Guid.NewGuid().ToString("N"), name, kind, role);
        var response = await client.Http.PostAsJsonAsync("/api/session", new { ticket });
        response.EnsureSuccessStatusCode();
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        if (_ownsFolder)
        {
            // Se algo ficar aberto, a exclusão falha no Windows e o teste acusa.
            Directory.Delete(Folder, recursive: true);
        }
    }
}

/// <summary>Um aparelho: cookies próprios, API e WebSocket.</summary>
public sealed class TestClient : IDisposable
{
    private readonly CookieContainer _cookies = new();

    public TestClient(Uri url)
    {
        Url = url;
        Http = new HttpClient(new SocketsHttpHandler { CookieContainer = _cookies, UseProxy = false }) { BaseAddress = url, Timeout = TimeSpan.FromSeconds(20) };
    }

    public Uri Url { get; }

    public HttpClient Http { get; }

    public async Task<TestSocket> ConnectAsync(params string[] topics)
    {
        var socket = new ClientWebSocket();
        socket.Options.Cookies = _cookies;
        socket.Options.Proxy = null;
        await socket.ConnectAsync(new UriBuilder(Url) { Scheme = "ws", Path = "/ws" }.Uri, CancellationToken.None);
        var wrapper = new TestSocket(socket);
        if (topics.Length > 0)
        {
            await wrapper.SubscribeAsync(topics);
        }

        return wrapper;
    }

    public async Task<JsonElement> GetJsonAsync(string path)
    {
        using var response = await Http.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"GET {path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body = null, HttpStatusCode? expect = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: SettingsStore.Json);
        }

        using var response = await Http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (expect is null)
        {
            Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {text}");
        }
        else
        {
            Assert.True(expect == response.StatusCode, $"{method} {path}: esperado {expect}, veio {(int)response.StatusCode} {text}");
        }

        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    public Task<JsonElement> PostAsync(string path, object? body = null, HttpStatusCode? expect = null) => SendAsync(HttpMethod.Post, path, body ?? new { }, expect);

    public Task<JsonElement> PutAsync(string path, object body, HttpStatusCode? expect = null) => SendAsync(HttpMethod.Put, path, body, expect);

    public Task<JsonElement> PatchAsync(string path, object body, HttpStatusCode? expect = null) => SendAsync(HttpMethod.Patch, path, body, expect);

    public Task<JsonElement> DeleteAsync(string path, HttpStatusCode? expect = null) => SendAsync(HttpMethod.Delete, path, null, expect);

    public void Dispose() => Http.Dispose();
}

public sealed class TestSocket : IAsyncDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly ClientWebSocket _socket;
    private readonly ConcurrentQueue<JsonElement> _messages = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _arrived = new(0);

    public TestSocket(ClientWebSocket socket)
    {
        _socket = socket;
        Closed = Task.Run(ReceiveAsync);
    }

    /// <summary>Termina quando o servidor encerra a conexão ou ela cai.</summary>
    public Task Closed { get; }

    public IReadOnlyCollection<JsonElement> Received => _messages;

    public Task SubscribeAsync(params string[] topics) => SendAsync(new { t = "subscribe", topics });

    public Task SendAsync(object message)
        => _socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, SettingsStore.Json), WebSocketMessageType.Text, true, CancellationToken.None);

    public Task SendTextAsync(string text)
        => _socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>Espera um estado do tópico que satisfaça a condição, contando os que já chegaram.</summary>
    public Task<JsonElement> StateAsync(string topic, Func<JsonElement, bool>? condition = null, TimeSpan? timeout = null)
        => WaitAsync(m => Is(m, "state") && m.GetProperty("topic").GetString() == topic && (condition?.Invoke(m.GetProperty("data")) ?? true), $"estado de {topic}", timeout)
            .ContinueWith(t => t.Result.GetProperty("data"), TaskScheduler.Default);

    public Task<JsonElement> MessageAsync(string type, TimeSpan? timeout = null) => WaitAsync(m => Is(m, type), type, timeout);

    public Task<JsonElement> EventAsync(string name, TimeSpan? timeout = null)
        => WaitAsync(m => Is(m, "event") && m.GetProperty("name").GetString() == name, $"evento {name}", timeout);

    public void Forget() => _messages.Clear();

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _socket.Dispose();
        await Closed;
    }

    private static bool Is(JsonElement message, string type) => message.GetProperty("t").GetString() == type;

    private async Task<JsonElement> WaitAsync(Func<JsonElement, bool> condition, string description, TimeSpan? timeout)
    {
        using var limit = new CancellationTokenSource(timeout ?? DefaultTimeout);
        while (true)
        {
            // Do mais novo para o mais antigo: interessa o último estado.
            foreach (var message in _messages.Reverse())
            {
                if (condition(message))
                {
                    return message;
                }
            }

            try
            {
                await _arrived.WaitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                var seen = string.Join(Environment.NewLine, _messages.TakeLast(6).Select(m => m.ToString()[..Math.Min(400, m.ToString().Length)]));
                throw new TimeoutException($"Não chegou: {description}. Últimas mensagens:{Environment.NewLine}{seen}");
            }
        }
    }

    private async Task ReceiveAsync()
    {
        var buffer = new byte[64 * 1024];
        using var assembled = new MemoryStream();
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var part = await _socket.ReceiveAsync(buffer.AsMemory(), _stop.Token);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                assembled.Write(buffer, 0, part.Count);
                if (part.EndOfMessage)
                {
                    _messages.Enqueue(JsonDocument.Parse(assembled.ToArray()).RootElement.Clone());
                    assembled.SetLength(0);
                    _arrived.Release();
                }
            }
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or ObjectDisposedException)
        {
            // Conexão encerrada.
        }
    }
}
