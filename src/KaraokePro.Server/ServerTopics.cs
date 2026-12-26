using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Diagnostics;
using KaraokePro.Server.Discovery;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;
using KaraokePro.Server.Shell;
using QRCoder;

namespace KaraokePro.Server;

/// <summary>Publica os tópicos do próprio servidor: endereços, pareamento, aparelhos e janelas.</summary>
public sealed class ServerTopics : LastingService
{
    private readonly RealtimeHub _hub;
    private readonly SettingsStore _settings;
    private readonly ServerAddresses _addresses;
    private readonly ServerIdentity _identity;
    private readonly PairingService _pairing;
    private readonly DeviceDirectory _devices;
    private readonly MdnsResponder _discovery;
    private readonly KaraokeServerOptions _options;
    private string _publishedTicket = "";

    public ServerTopics(RealtimeHub hub, SettingsStore settings, ServerAddresses addresses, ServerIdentity identity, PairingService pairing, DeviceDirectory devices, MdnsResponder discovery, IDesktopShell shell, KaraokeServerOptions options, ILogger<ServerTopics> log)
        : base(log)
    {
        _hub = hub;
        _settings = settings;
        _addresses = addresses;
        _identity = identity;
        _pairing = pairing;
        _devices = devices;
        _discovery = discovery;
        _options = options;

        var anyone = new AccessRule(DeviceRole.Guest, AllowDisplay: true);
        hub.DefineTopic(Topics.Server, anyone, Server);
        hub.DefineTopic(Topics.Pairing, new AccessRule(DeviceRole.Operator, AllowDisplay: true), Pairing);
        hub.DefineTopic(Topics.Devices, new AccessRule(DeviceRole.Admin, AllowDisplay: false), Devices);
        hub.DefineTopic(Topics.Shell, new AccessRule(DeviceRole.Admin, AllowDisplay: false), () => shell.State);

        settings.Changed += section =>
        {
            if (section == ServerSettings.SectionName)
            {
                hub.Publish(Topics.Server);
                hub.Publish(Topics.Pairing);
            }
        };
        addresses.Changed += () =>
        {
            hub.Publish(Topics.Server);
            hub.Publish(Topics.Pairing);
        };
        discovery.StatusChanged += () => hub.Publish(Topics.Server);
        devices.ListChanged += () => hub.Publish(Topics.Devices);
        devices.AccessChanged += hub.Disconnect;
        hub.PresenceChanged += device =>
        {
            // Um celular passa horas só acompanhando a fila: ao sair, foi visto agora, e não no último toque.
            devices.See(device.Id);
            hub.Publish(Topics.Devices);
        };
        shell.StateChanged += () => hub.Publish(Topics.Shell);
    }

    public object Server()
    {
        var settings = _settings.Get<ServerSettings>();
        return new
        {
            id = _identity.Id,
            name = settings.Name,
            version = _identity.Version,
            url = _addresses.PrimaryUrl,
            localName = _addresses.LocalName,
            localUrl = _addresses.UrlFor(_addresses.LocalName),
            secureUrl = _addresses.HttpsPort is null ? null : _addresses.UrlFor(_addresses.LocalName, https: true),
            addresses = _addresses.Lan.Select(a => new { name = a.Interface, address = a.Address.ToString(), url = _addresses.UrlFor(a.Address.ToString()) }),
            httpPort = _addresses.HttpPort,
            // A porta configurada estava ocupada e o servidor abriu em outra.
            portBusy = _options.HttpPort is null && _addresses.HttpPort != settings.HttpPort ? settings.HttpPort : (int?)null,
            discovery = _discovery.IsActive,
        };
    }

    public object Pairing()
    {
        var settings = _settings.Get<ServerSettings>();
        var ticket = _pairing.CurrentQrTicket();
        _publishedTicket = ticket;
        var url = $"{_addresses.PrimaryUrl}/?t={ticket}";
        return new
        {
            url,
            address = _addresses.PrimaryUrl.Replace("http://", "", StringComparison.Ordinal),
            localAddress = _addresses.UrlFor(_addresses.LocalName).Replace("http://", "", StringComparison.Ordinal),
            pin = settings.PinEnabled ? settings.Pin : null,
            showOnTv = settings.ShowPairingOnTv,
            online = _addresses.Lan.Count > 0,
            qr = QrPath(url),
        };
    }

    public object Devices()
    {
        var online = _hub.OnlineDeviceIds();
        return _devices.List().Select(d => new
        {
            id = d.Id,
            name = d.Name,
            kind = d.Kind,
            platform = d.Platform,
            role = d.Role,
            isInternal = d.IsInternal,
            pairedBy = d.PairedBy,
            createdAt = d.CreatedAt,
            lastSeenAt = d.LastSeenAt,
            address = d.LastAddress,
            online = online.Contains(d.Id),
        });
    }

    protected override async Task RunAsync(CancellationToken stopping)
    {
        // O bilhete do QR troca com o tempo; republica quando a tela está mostrando um antigo.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stopping))
        {
            if (_hub.HasSubscribers(Topics.Pairing) && _pairing.CurrentQrTicket() != _publishedTicket)
            {
                _hub.Publish(Topics.Pairing);
            }
        }
    }

    /// <summary>O QR Code como caminho SVG, um quadrado por módulo; quem desenha escolhe as cores.</summary>
    private static object QrPath(string content)
    {
        using var data = QRCodeGenerator.GenerateQrCode(content, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;
        // A biblioteca inclui a margem de 4 módulos exigida pelo padrão.
        var path = new System.Text.StringBuilder();
        for (var y = 0; y < matrix.Count; y++)
        {
            for (var x = 0; x < matrix[y].Count; x++)
            {
                if (!matrix[y][x])
                {
                    continue;
                }

                var start = x;
                while (x + 1 < matrix[y].Count && matrix[y][x + 1])
                {
                    x++;
                }

                path.Append(System.Globalization.CultureInfo.InvariantCulture, $"M{start} {y}h{x - start + 1}v1h-{x - start + 1}z");
            }
        }

        return new { size = matrix.Count, path = path.ToString() };
    }
}
