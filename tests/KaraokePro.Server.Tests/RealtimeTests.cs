using System.Net.WebSockets;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Tests;

public sealed class RealtimeTests
{
    [Fact]
    public async Task Conectar_sem_parear_e_recusado()
    {
        await using var server = await TestServer.StartAsync();
        using var stranger = server.Client();
        await Assert.ThrowsAsync<WebSocketException>(() => stranger.ConnectAsync());
    }

    [Fact]
    public async Task Mudanca_chega_a_todos_os_aparelhos()
    {
        await using var server = await TestServer.StartAsync();
        using var tablet = await server.PairAsync();
        using var phone = await server.PairAsync(DeviceRole.Guest, "Celular", DeviceKind.Phone);
        await using var tabletSocket = await tablet.ConnectAsync(Topics.Server);
        await using var phoneSocket = await phone.ConnectAsync(Topics.Server);
        await tabletSocket.StateAsync(Topics.Server);
        await phoneSocket.StateAsync(Topics.Server);

        server.Get<SettingsStore>().Update<ServerSettings>(s => s with { Name = "Festa da Bia" });

        await tabletSocket.StateAsync(Topics.Server, s => s.GetProperty("name").GetString() == "Festa da Bia");
        await phoneSocket.StateAsync(Topics.Server, s => s.GetProperty("name").GetString() == "Festa da Bia");
    }

    [Fact]
    public async Task Quem_volta_depois_de_cair_recebe_o_estado_atual()
    {
        await using var server = await TestServer.StartAsync();
        using var tablet = await server.PairAsync();
        await using (var before = await tablet.ConnectAsync(Topics.Server))
        {
            await before.StateAsync(Topics.Server);
        }

        server.Get<SettingsStore>().Update<ServerSettings>(s => s with { Name = "Mudou enquanto estava fora" });

        await using var after = await tablet.ConnectAsync(Topics.Server);
        var state = await after.StateAsync(Topics.Server);
        Assert.Equal("Mudou enquanto estava fora", state.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Aparelho_que_sai_no_meio_de_um_aviso_nao_atrapalha_quem_avisa()
    {
        await using var server = await TestServer.StartAsync();
        using var tablet = await server.PairAsync();
        var hub = server.Get<RealtimeHub>();
        // O estado é lido depois de escolher quem recebe: é aí que o aparelho sai.
        Action leave = () => { };
        hub.DefineTopic("demorado", new AccessRule(DeviceRole.Guest, false), () =>
        {
            leave();
            return new { };
        });
        var socket = await tablet.ConnectAsync("demorado");
        await socket.StateAsync("demorado");
        using var gone = new ManualResetEventSlim();
        hub.PresenceChanged += _ => gone.Set();
        leave = () =>
        {
            _ = socket.DisposeAsync().AsTask();
            Assert.True(gone.Wait(5000), "O servidor não percebeu a saída.");
        };

        hub.Publish("demorado");
    }

    [Fact]
    public async Task Convidado_nao_assina_topico_de_administrador()
    {
        await using var server = await TestServer.StartAsync();
        using var guest = await server.PairAsync(DeviceRole.Guest);
        await using var socket = await guest.ConnectAsync(Topics.Devices, Topics.Pairing);
        await socket.MessageAsync("denied");
        await Task.Delay(100);
        Assert.DoesNotContain(socket.Received, m => m.GetProperty("t").GetString() == "state");
    }

    [Fact]
    public async Task Aparelho_removido_e_desconectado_na_hora()
    {
        await using var server = await TestServer.StartAsync();
        using var admin = await server.PairAsync(DeviceRole.Admin, "Notebook", DeviceKind.Computer);
        using var phone = server.Client();
        var session = await phone.PostAsync("/api/session", new { ticket = server.Get<PairingService>().CurrentQrTicket(), name = "Celular" });
        await using var socket = await phone.ConnectAsync(Topics.Server);
        await socket.StateAsync(Topics.Server);

        await admin.DeleteAsync($"/api/devices/{session.GetProperty("device").GetProperty("id").GetString()}");

        await socket.MessageAsync("access-changed");
        await socket.Closed.WaitAsync(TimeSpan.FromSeconds(5));
        await phone.SendAsync(HttpMethod.Get, "/api/settings/server", expect: System.Net.HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Lista_mostra_quem_esta_conectado()
    {
        await using var server = await TestServer.StartAsync();
        using var admin = await server.PairAsync(DeviceRole.Admin, "Notebook", DeviceKind.Computer);
        await using var adminSocket = await admin.ConnectAsync(Topics.Devices);
        using var tablet = await server.PairAsync(name: "Tablet da varanda");

        static bool Online(System.Text.Json.JsonElement list, bool expected)
            => list.EnumerateArray().Any(d => d.GetProperty("name").GetString() == "Tablet da varanda" && d.GetProperty("online").GetBoolean() == expected);

        await using (await tablet.ConnectAsync(Topics.Server))
        {
            await adminSocket.StateAsync(Topics.Devices, s => Online(s, true));
            adminSocket.Forget();
        }

        await adminSocket.StateAsync(Topics.Devices, s => Online(s, false));
    }

    [Fact]
    public async Task Ping_devolve_o_relogio_do_servidor()
    {
        await using var server = await TestServer.StartAsync();
        using var tablet = await server.PairAsync();
        await using var socket = await tablet.ConnectAsync();
        var before = Core.Time.SystemMonotonicClock.Instance.NowMs;
        await socket.SendAsync(new { t = "ping", c = 123.5 });
        var pong = await socket.MessageAsync("pong");
        Assert.Equal(123.5, pong.GetProperty("c").GetDouble());
        Assert.InRange(pong.GetProperty("s").GetDouble(), before, Core.Time.SystemMonotonicClock.Instance.NowMs);
    }

    [Theory]
    [InlineData("{quebrado")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"t\":\"subscribe\",\"topics\":5}")]
    [InlineData("{\"t\":\"ping\",\"c\":\"texto\"}")]
    public async Task Mensagem_invalida_nao_derruba_a_conexao(string text)
    {
        await using var server = await TestServer.StartAsync();
        using var tablet = await server.PairAsync();
        await using var socket = await tablet.ConnectAsync();
        await socket.SendTextAsync(text);
        await socket.SendAsync(new { t = "ping", c = 1 });
        await socket.MessageAsync("pong");
    }

    [Fact]
    public async Task Aparelho_lento_recebe_so_o_estado_mais_novo_e_nao_segura_o_servidor()
    {
        var identity = new DeviceIdentity("x", "Lento", DeviceRole.Operator, DeviceKind.Tablet, false);
        using var stuck = new StuckSocket();
        using var client = new ClientConnection(1, stuck, identity);
        client.Subscribe("fila");
        var sending = Task.Run(client.SendLoopAsync);

        client.EnqueueState("fila", 1, "v1"u8.ToArray());
        await stuck.FirstSendStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var revision = 2; revision <= 5000; revision++)
        {
            client.EnqueueState("fila", revision, System.Text.Encoding.UTF8.GetBytes($"v{revision}"));
        }

        Assert.True(watch.ElapsedMilliseconds < 1000, "Publicar não pode esperar o aparelho.");
        client.EnqueueState("fila", 10, "atrasada"u8.ToArray());

        stuck.Release.SetResult();
        await stuck.WaitForCountAsync(2);
        await Task.Delay(100);
        Assert.Equal(["v1", "v5000"], stuck.Sent);

        await client.Closing.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
    }

    [Fact]
    public async Task Enxurrada_de_um_aparelho_espera_a_vez_e_nao_atrasa_os_outros()
    {
        await using var server = await TestServer.StartAsync();
        using var noisy = await server.PairAsync(name: "Barulhento");
        using var calm = await server.PairAsync(name: "Calmo");
        await using var flood = await noisy.ConnectAsync();
        await using var other = await calm.ConnectAsync();
        await flood.MessageAsync("hello");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 250; i++)
        {
            await flood.SendAsync(new { t = "ping", c = i });
        }

        await other.SendAsync(new { t = "ping", c = 7 });
        await other.MessageAsync("pong");
        Assert.InRange(flood.Received.Count(m => m.GetProperty("t").GetString() == "pong"), 0, 249);

        await server.UntilAsync(() => flood.Received.Count(m => m.GetProperty("t").GetString() == "pong") == 250, "todas as respostas");
        Assert.InRange(watch.ElapsedMilliseconds, 1900, 10_000);
    }

    private sealed class StuckSocket : WebSocket
    {
        private readonly List<string> _sent = [];

        public TaskCompletionSource FirstSendStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<string> Sent
        {
            get
            {
                lock (_sent)
                {
                    return [.. _sent];
                }
            }
        }

        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => WebSocketState.Open;

        public override string? SubProtocol => null;

        public async Task WaitForCountAsync(int count)
        {
            var limit = DateTime.UtcNow.AddSeconds(5);
            while (Sent.Count < count && DateTime.UtcNow < limit)
            {
                await Task.Delay(10);
            }
        }

        public override async ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            FirstSendStarted.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            lock (_sent)
            {
                _sent.Add(System.Text.Encoding.UTF8.GetString(buffer.Span));
            }
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) => throw new NotSupportedException();

        public override void Abort()
        {
        }

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public override void Dispose()
        {
        }
    }
}
