using System.Net;
using System.Net.Sockets;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Diagnostics;

namespace KaraokePro.Server.Discovery;

/// <summary>
/// Anuncia o servidor na rede local por mDNS/DNS-SD: responde pelo nome "karaoke.local" e
/// publica o serviço "_karaokepro._tcp". Funciona sem internet e sem configurar o roteador.
/// </summary>
public sealed class MdnsResponder(ServerAddresses addresses, SettingsStore settings, ILogger<MdnsResponder> log) : LastingService(log)
{
    internal const string ServiceType = "_karaokepro._tcp.local";
    private const string WebServiceType = "_http._tcp.local";
    private const string ServiceBrowser = "_services._dns-sd._udp.local";
    private const int MdnsPort = 5353;
    private const uint HostTtl = 120;
    private const uint ServiceTtl = 4500;
    private const uint LegacyTtl = 10;

    private static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
    private static readonly IPEndPoint GroupEndPoint = new(Group, MdnsPort);

    private readonly SemaphoreSlim _networkChanged = new(0, 1);
    private volatile bool _probing;
    private volatile bool _conflict;
    private volatile string _probedName = "";

    /// <summary>De quanto em quanto tempo olha de novo quando a rede não ajuda.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Verdadeiro quando o nome está anunciado. O painel mostra um aviso quando não está.</summary>
    public bool IsActive { get; private set; }

    public event Action? StatusChanged;

    protected override async Task RunAsync(CancellationToken stopping)
    {
        void Wake()
        {
            if (_networkChanged.CurrentCount == 0)
            {
                _networkChanged.Release();
            }
        }

        addresses.Changed += Wake;
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stopping);
                }
                catch (SocketException error)
                {
                    SetActive(false);
                    Log.LogWarning(error, "Não foi possível anunciar {Name} na rede. O acesso por IP e QR Code continua funcionando", addresses.LocalName);
                    // Tenta de novo quando a rede mudar ou depois de um tempo.
                    await _networkChanged.WaitAsync(Patience, stopping);
                }
            }
        }
        finally
        {
            addresses.Changed -= Wake;
            SetActive(false);
        }
    }

    private async Task RunOnceAsync(CancellationToken stopping)
    {
        var lan = addresses.Lan;
        if (lan.Count == 0)
        {
            SetActive(false);
            // O aviso do Windows pode não vir, e sem endereço nenhum aparelho entra.
            if (!await _networkChanged.WaitAsync(Patience, stopping))
            {
                addresses.Refresh();
            }

            return;
        }

        using var receiver = OpenReceiver(lan);
        var senders = lan.ToDictionary(a => a, OpenSender);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var receiving = ReceiveAsync(receiver, senders, session.Token);
        try
        {
            await ClaimNameAsync(senders, session.Token);
            foreach (var _ in Enumerable.Range(0, 2))
            {
                Announce(senders, goodbye: false);
                await Task.Delay(1000, session.Token);
            }

            SetActive(true);
            Log.LogInformation("Servidor anunciado como {Name} em {Count} interface(s)", addresses.LocalName, lan.Count);

            var changed = _networkChanged.WaitAsync(session.Token);
            await await Task.WhenAny(receiving, changed);
        }
        finally
        {
            // Avisa que o nome deixou de valer, para ninguém guardar um endereço velho.
            if (IsActive)
            {
                Announce(senders, goodbye: true);
            }

            await session.CancelAsync();
            await receiving.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            foreach (var sender in senders.Values)
            {
                sender.Dispose();
            }
        }
    }

    /// <summary>Pergunta à rede se o nome já tem dono antes de usá-lo (RFC 6762, seção 8.1).</summary>
    private async Task ClaimNameAsync(Dictionary<LanAddress, Socket> senders, CancellationToken cancellation)
    {
        for (var suffix = 1; suffix <= 9; suffix++)
        {
            var name = suffix == 1 ? $"{addresses.HostLabel}.local" : $"{addresses.HostLabel}-{suffix}.local";
            _conflict = false;
            _probing = true;
            _probedName = name;
            for (var attempt = 0; attempt < 3 && !_conflict; attempt++)
            {
                foreach (var (lan, socket) in senders)
                {
                    var probe = new DnsMessage
                    {
                        Questions = { new DnsQuestion(name, DnsType.Any, UnicastResponse: true) },
                        Authorities = { DnsRecord.Address(name, lan.Address, HostTtl) },
                    };
                    TrySend(socket, probe.ToBytes(), GroupEndPoint);
                }

                await Task.Delay(250, cancellation);
            }

            _probing = false;
            if (!_conflict)
            {
                addresses.LocalName = name;
                // A própria troca de nome dispara "Changed"; não é mudança de rede.
                _networkChanged.Wait(0, cancellation);
                return;
            }

            Log.LogWarning("O nome {Name} já está em uso na rede; tentando o próximo", name);
        }
    }

    private async Task ReceiveAsync(Socket receiver, Dictionary<LanAddress, Socket> senders, CancellationToken cancellation)
    {
        var buffer = new byte[9000];
        while (!cancellation.IsCancellationRequested)
        {
            var received = await receiver.ReceiveMessageFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), cancellation);
            var source = (IPEndPoint)received.RemoteEndPoint;
            var message = DnsMessage.TryParse(buffer.AsSpan(0, received.ReceivedBytes));
            if (message is null)
            {
                continue;
            }

            var lan = senders.Keys.FirstOrDefault(a => a.InterfaceIndex == received.PacketInformation.Interface) ?? senders.Keys.First();
            if (message.IsResponse)
            {
                DetectConflict(message, senders.Keys);
                continue;
            }

            if (!_probing)
            {
                Answer(message, source, lan, senders[lan]);
            }
        }
    }

    private void DetectConflict(DnsMessage response, IEnumerable<LanAddress> own)
    {
        if (!_probing)
        {
            return;
        }

        var ours = own.Select(a => a.Address).ToHashSet();
        if (response.Answers.Concat(response.Additionals).Any(r =>
                r.Type == DnsType.A && r.Ttl > 0 && Same(r.Name, _probedName) && r.Data.Length == 4 && !ours.Contains(new IPAddress(r.Data))))
        {
            _conflict = true;
        }
    }

    private void Answer(DnsMessage query, IPEndPoint source, LanAddress lan, Socket sender)
    {
        // Quem pergunta por uma porta comum não é um cliente mDNS completo e espera resposta direta.
        var isLegacy = source.Port != MdnsPort;
        var response = BuildResponse(query, lan.Address, isLegacy);
        if (response is null)
        {
            return;
        }

        var unicast = isLegacy || query.Questions.All(q => q.UnicastResponse);
        TrySend(sender, response.ToBytes(), unicast ? source : GroupEndPoint);
    }

    internal DnsMessage? BuildResponse(DnsMessage query, IPAddress address, bool isLegacy)
    {
        var host = addresses.LocalName;
        var instance = InstanceName(ServiceType);
        var webInstance = InstanceName(WebServiceType);
        var hostTtl = isLegacy ? LegacyTtl : HostTtl;
        var serviceTtl = isLegacy ? LegacyTtl : ServiceTtl;
        var answers = new List<DnsRecord>();
        var extras = new List<DnsRecord>();

        foreach (var question in query.Questions)
        {
            bool Asks(string name, DnsType type) => Same(question.Name, name) && (question.Type == type || question.Type == DnsType.Any);

            if (Asks(host, DnsType.A))
            {
                answers.Add(DnsRecord.Address(host, address, hostTtl));
                extras.Add(DnsRecord.OnlyHasAddress(host, hostTtl));
            }
            else if (Same(question.Name, host) && question.Type == DnsType.Aaaa)
            {
                answers.Add(DnsRecord.OnlyHasAddress(host, hostTtl));
                extras.Add(DnsRecord.Address(host, address, hostTtl));
            }

            foreach (var (type, name) in new[] { (ServiceType, instance), (WebServiceType, webInstance) })
            {
                if (Asks(type, DnsType.Ptr))
                {
                    answers.Add(DnsRecord.Pointer(type, name, serviceTtl));
                    extras.AddRange([DnsRecord.Service(name, host, addresses.HttpPort, hostTtl), TextRecord(name, serviceTtl), DnsRecord.Address(host, address, hostTtl)]);
                }

                if (Asks(name, DnsType.Srv))
                {
                    answers.Add(DnsRecord.Service(name, host, addresses.HttpPort, hostTtl));
                    extras.Add(DnsRecord.Address(host, address, hostTtl));
                }

                if (Asks(name, DnsType.Txt))
                {
                    answers.Add(TextRecord(name, serviceTtl));
                }

                if (Asks(ServiceBrowser, DnsType.Ptr))
                {
                    answers.Add(DnsRecord.Pointer(ServiceBrowser, type, serviceTtl));
                }
            }
        }

        if (answers.Count == 0)
        {
            return null;
        }

        var response = new DnsMessage { Id = isLegacy ? query.Id : (ushort)0, IsResponse = true };
        if (isLegacy)
        {
            response.Questions.AddRange(query.Questions);
        }

        response.Answers.AddRange(isLegacy ? answers.Select(a => a with { CacheFlush = false }) : answers);
        response.Additionals.AddRange(isLegacy ? extras.Select(a => a with { CacheFlush = false }) : extras);
        return response;
    }

    private void Announce(Dictionary<LanAddress, Socket> senders, bool goodbye)
    {
        var host = addresses.LocalName;
        var hostTtl = goodbye ? 0 : HostTtl;
        var serviceTtl = goodbye ? 0 : ServiceTtl;
        foreach (var (lan, socket) in senders)
        {
            var message = new DnsMessage { IsResponse = true };
            message.Answers.Add(DnsRecord.Address(host, lan.Address, hostTtl));
            foreach (var type in new[] { ServiceType, WebServiceType })
            {
                var name = InstanceName(type);
                message.Answers.Add(DnsRecord.Pointer(type, name, serviceTtl));
                message.Answers.Add(DnsRecord.Service(name, host, addresses.HttpPort, hostTtl));
                message.Answers.Add(TextRecord(name, serviceTtl));
            }

            TrySend(socket, message.ToBytes(), GroupEndPoint);
        }
    }

    private string InstanceName(string type) => $"{settings.Get<ServerSettings>().Name.Replace("\\", "", StringComparison.Ordinal).Replace(".", "\\.", StringComparison.Ordinal)}.{type}";

    private static DnsRecord TextRecord(string name, uint ttl) => DnsRecord.Text(name, ttl, "app=karaoke-pro", "path=/");

    private static Socket OpenReceiver(IReadOnlyList<LanAddress> lan)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ExclusiveAddressUse = false };
        try
        {
            // O próprio Windows usa a porta 5353; compartilhar é o comportamento previsto do mDNS.
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
            foreach (var address in lan.DistinctBy(a => a.InterfaceIndex))
            {
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, address.Address));
            }

            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static Socket OpenSender(LanAddress lan)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ExclusiveAddressUse = false };
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, lan.Address.GetAddressBytes());
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            socket.Bind(new IPEndPoint(lan.Address, MdnsPort));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private void TrySend(Socket socket, byte[] packet, IPEndPoint target)
    {
        try
        {
            socket.SendTo(packet, target);
        }
        catch (Exception error) when (error is SocketException or ObjectDisposedException)
        {
            Log.LogDebug(error, "Falha ao enviar mDNS para {Target}", target);
        }
    }

    private void SetActive(bool active)
    {
        if (IsActive != active)
        {
            IsActive = active;
            StatusChanged?.Invoke();
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
