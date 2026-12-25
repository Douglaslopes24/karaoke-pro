using System.Net;
using System.Security.Cryptography;
using System.Text;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;

namespace KaraokePro.Server.Security;

public enum PairingFailure
{
    None,
    WrongPin,
    PinDisabled,
    ExpiredTicket,
    TooManyAttempts,
}

public sealed record PairingOutcome(Device? Device, string? Token, PairingFailure Failure, TimeSpan? RetryAfter = null);

public sealed record PairingRequest(string DeviceName, DeviceKind Kind, string Platform, IPAddress? Address);

/// <summary>
/// Entrada de aparelhos: pelo QR Code (bilhete que troca sozinho), pelo PIN ou por um bilhete
/// interno de uso único, que o próprio PC usa para abrir o painel e a televisão.
/// </summary>
public sealed class PairingService
{
    internal static readonly TimeSpan QrTicketLife = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LocalTicketLife = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan HandoffLife = TimeSpan.FromMinutes(1);

    private readonly SettingsStore _settings;
    private readonly DeviceDirectory _devices;
    private readonly TimeProvider _time;
    private readonly PinThrottle _throttle;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Ticket> _tickets = [];
    private string? _currentQr;
    private DateTimeOffset _currentQrCreated;

    public PairingService(SettingsStore settings, DeviceDirectory devices, TimeProvider time)
    {
        _settings = settings;
        _devices = devices;
        _time = time;
        _throttle = new PinThrottle(time);
        if (_settings.Get<ServerSettings>().Pin.Length == 0)
        {
            RegeneratePin();
        }
    }

    public string Pin => _settings.Get<ServerSettings>().Pin;

    public string RegeneratePin()
    {
        var pin = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        _settings.Update<ServerSettings>(s => s with { Pin = pin });
        return pin;
    }

    /// <summary>
    /// Bilhete que vai no QR Code. Troca na metade da validade, e o anterior ainda vale até vencer:
    /// quem fotografou a tela segundos antes da troca consegue entrar.
    /// </summary>
    public string CurrentQrTicket()
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            if (_currentQr is null || now - _currentQrCreated > QrTicketLife / 2)
            {
                _currentQr = Issue(new Ticket(TicketKind.Qr, now + QrTicketLife));
                _currentQrCreated = now;
            }

            return _currentQr;
        }
    }

    /// <summary>Bilhete de uso único para as janelas do próprio PC.</summary>
    public string CreateLocalTicket(string deviceId, string name, DeviceKind kind, DeviceRole role)
    {
        lock (_lock)
        {
            return Issue(new Ticket(TicketKind.Local, _time.GetUtcNow() + LocalTicketLife)
            {
                DeviceId = deviceId,
                Name = name,
                DeviceKind = kind,
                Role = role,
            });
        }
    }

    /// <summary>
    /// Leva um aparelho já pareado do endereço por IP para o endereço por nome (karaoke.local),
    /// que continua valendo quando o roteador troca o IP do PC.
    /// </summary>
    public string CreateHandoffTicket(string deviceToken)
    {
        lock (_lock)
        {
            return Issue(new Ticket(TicketKind.Handoff, _time.GetUtcNow() + HandoffLife) { DeviceToken = deviceToken });
        }
    }

    public PairingOutcome PairWithPin(string pin, PairingRequest request)
    {
        var settings = _settings.Get<ServerSettings>();
        if (!settings.PinEnabled)
        {
            return new PairingOutcome(null, null, PairingFailure.PinDisabled);
        }

        if (_throttle.BlockedFor(request.Address) is { } wait)
        {
            return new PairingOutcome(null, null, PairingFailure.TooManyAttempts, wait);
        }

        var given = Encoding.UTF8.GetBytes(new string([.. pin.Where(char.IsAsciiDigit)]));
        if (!CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes(settings.Pin)))
        {
            _throttle.RecordFailure(request.Address);
            return new PairingOutcome(null, null, PairingFailure.WrongPin, _throttle.BlockedFor(request.Address));
        }

        _throttle.RecordSuccess(request.Address);
        return Register(null, request, RoleFor(request), "pin");
    }

    public PairingOutcome PairWithTicket(string ticketValue, PairingRequest request)
    {
        Ticket? ticket;
        lock (_lock)
        {
            RemoveExpired();
            if (!_tickets.TryGetValue(ticketValue, out ticket))
            {
                return new PairingOutcome(null, null, PairingFailure.ExpiredTicket);
            }

            if (ticket.Kind != TicketKind.Qr)
            {
                _tickets.Remove(ticketValue);
            }
        }

        switch (ticket.Kind)
        {
            case TicketKind.Handoff:
                var known = _devices.Authenticate(ticket.DeviceToken, request.Address?.ToString());
                return known is null
                    ? new PairingOutcome(null, null, PairingFailure.ExpiredTicket)
                    : new PairingOutcome(known, ticket.DeviceToken, PairingFailure.None);

            case TicketKind.Local:
                return Register(ticket.DeviceId, request with { DeviceName = ticket.Name!, Kind = ticket.DeviceKind }, ticket.Role, "local");

            default:
                return Register(null, request, RoleFor(request), "qr");
        }
    }

    /// <summary>Uma televisão só mostra; não ganha o controle que os outros aparelhos recebem.</summary>
    private DeviceRole RoleFor(PairingRequest request) => request.Kind == DeviceKind.Tv ? DeviceRole.Display : _settings.Get<ServerSettings>().DefaultRole;

    private PairingOutcome Register(string? fixedId, PairingRequest request, DeviceRole role, string pairedBy)
    {
        var (device, token) = _devices.Register(fixedId, request.DeviceName, request.Kind, request.Platform, role, pairedBy, request.Address?.ToString());
        return new PairingOutcome(device, token, PairingFailure.None);
    }

    private string Issue(Ticket ticket)
    {
        RemoveExpired();
        var value = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _tickets[value] = ticket;
        return value;
    }

    private void RemoveExpired()
    {
        var now = _time.GetUtcNow();
        foreach (var expired in _tickets.Where(t => t.Value.ExpiresAt <= now).Select(t => t.Key).ToList())
        {
            _tickets.Remove(expired);
        }
    }

    private enum TicketKind
    {
        Qr,
        Local,
        Handoff,
    }

    private sealed record Ticket(TicketKind Kind, DateTimeOffset ExpiresAt)
    {
        public string? DeviceId { get; init; }

        public string? Name { get; init; }

        public DeviceKind DeviceKind { get; init; }

        public DeviceRole Role { get; init; }

        public string? DeviceToken { get; init; }
    }
}
