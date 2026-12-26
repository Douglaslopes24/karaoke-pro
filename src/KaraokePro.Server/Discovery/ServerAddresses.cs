using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Server.Discovery;

public sealed record LanAddress(string Interface, int InterfaceIndex, IPAddress Address, bool HasGateway);

/// <summary>Endereços deste PC na rede local e os nomes pelos quais o servidor atende.</summary>
public sealed class ServerAddresses : IDisposable
{
    /// <summary>Adaptadores de máquina virtual e VPN: existem, mas os celulares não chegam por eles.</summary>
    private static readonly string[] VirtualHints = ["vethernet", "virtualbox", "vmware", "hyper-v", "docker", "br-", "veth", "wsl", "tailscale", "zerotier", "wireguard", "tap-", "loopback"];

    private readonly ILogger _log;
    private readonly Func<NetworkInterface[]> _adapters;
    private volatile IReadOnlyList<LanAddress> _lan = [];
    private volatile string _localName;
    private volatile bool _isUnreadable;

    public ServerAddresses(string hostLabel = "karaoke", ILogger? log = null)
        : this(hostLabel, log, NetworkInterface.GetAllNetworkInterfaces)
    {
    }

    internal ServerAddresses(string hostLabel, ILogger? log, Func<NetworkInterface[]> adapters)
    {
        HostLabel = hostLabel;
        _localName = $"{hostLabel}.local";
        _log = log ?? NullLogger.Instance;
        _adapters = adapters;
        Refresh();
        try
        {
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        }
        catch (Exception error) when (error is NetworkInformationException or SocketException)
        {
            _log.LogWarning(error, "O Windows não vai avisar quando a rede mudar. Se o endereço deste PC trocar, abra o programa de novo");
        }
    }

    public event Action? Changed;

    public string HostLabel { get; }

    public int HttpPort { get; internal set; }

    public int? HttpsPort { get; internal set; }

    /// <summary>Nome anunciado na rede. Vira "karaoke-2.local" se já houver outro servidor na casa.</summary>
    public string LocalName
    {
        get => _localName;
        internal set
        {
            if (_localName != value)
            {
                _localName = value;
                Changed?.Invoke();
            }
        }
    }

    public IReadOnlyList<LanAddress> Lan => _lan;

    /// <summary>O endereço que vai no QR Code. IP funciona em qualquer celular; ".local", não.</summary>
    public IPAddress? Primary => _lan.Count > 0 ? _lan[0].Address : null;

    public string UrlFor(string host, bool https = false)
    {
        var port = https ? HttpsPort ?? 443 : HttpPort;
        var isDefault = port == (https ? 443 : 80);
        return $"{(https ? "https" : "http")}://{host}{(isDefault ? "" : $":{port}")}";
    }

    public string PrimaryUrl => UrlFor(Primary?.ToString() ?? "localhost");

    /// <summary>
    /// Só atende por endereço IP ou por nomes do próprio PC. Um site que aponte o domínio dele
    /// para este IP chega com o nome dele no cabeçalho Host e é recusado.
    /// </summary>
    public bool IsOwnHost(string host)
    {
        if (host.Length == 0)
        {
            return false;
        }

        if (IPAddress.TryParse(host.Trim('[', ']'), out _))
        {
            return true;
        }

        var name = host.TrimEnd('.');
        var machine = Environment.MachineName;
        return Same(name, "localhost")
            || Same(name, _localName)
            || Same(name, $"{HostLabel}.local")
            || Same(name, HostLabel)
            || Same(name, machine)
            || Same(name, $"{machine}.local")
            || Same(name, $"{machine}.lan")
            || Same(name, $"{machine}.home");
    }

    public void Dispose() => NetworkChange.NetworkAddressChanged -= OnNetworkChanged;

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void OnNetworkChanged(object? sender, EventArgs e) => Refresh();

    /// <summary>Lê os endereços outra vez. Se o Windows não souber dizer, valem os de antes: o PC e a televisão não dependem da rede.</summary>
    internal void Refresh()
    {
        List<LanAddress> updated;
        try
        {
            updated = Read(_adapters());
        }
        catch (NetworkInformationException error)
        {
            if (!_isUnreadable)
            {
                _isUnreadable = true;
                _log.LogWarning(error, "O Windows não informou os endereços de rede deste PC");
            }

            return;
        }

        _isUnreadable = false;
        if (!updated.SequenceEqual(_lan))
        {
            _lan = updated;
            Changed?.Invoke();
        }
    }

    private static List<LanAddress> Read(NetworkInterface[] adapters)
    {
        var found = new List<(LanAddress Address, int Rank)>();
        foreach (var adapter in adapters)
        {
            if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            try
            {
                var properties = adapter.GetIPProperties();
                var hasGateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                var isVirtual = VirtualHints.Any(hint => adapter.Name.Contains(hint, StringComparison.OrdinalIgnoreCase) || adapter.Description.Contains(hint, StringComparison.OrdinalIgnoreCase));
                var index = properties.GetIPv4Properties()?.Index ?? 0;
                foreach (var unicast in properties.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork))
                {
                    var isLinkLocal = unicast.Address.GetAddressBytes() is [169, 254, ..];
                    var rank = (hasGateway ? 0 : 4) + (isVirtual ? 8 : 0) + (isLinkLocal ? 2 : 0);
                    found.Add((new LanAddress(adapter.Name, index, unicast.Address, hasGateway), rank));
                }
            }
            catch (NetworkInformationException)
            {
                // Adaptador sumindo no meio da leitura ou sem IPv4.
            }
        }

        return [.. found.OrderBy(f => f.Rank).Select(f => f.Address)];
    }
}
