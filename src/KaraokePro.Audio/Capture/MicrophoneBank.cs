using System.Text.RegularExpressions;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Voice;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging;

namespace KaraokePro.Audio.Capture;

/// <summary>Um microfone escolhido por alguém: qual canal de qual dispositivo, e como usá-lo.</summary>
/// <param name="Channel">A partir de zero.</param>
/// <param name="Gain">Amplificação linear.</param>
/// <param name="EchoDelayMs">Atraso da música até o microfone, medido na calibração.</param>
/// <param name="Speakers">Como a voz sai nas caixas; nulo se não sai.</param>
public sealed record MicrophoneSetup(
    string Id,
    string DeviceId,
    string DeviceName,
    int Channel = 0,
    float Gain = 1,
    double EchoDelayMs = 0,
    bool Exclusive = false,
    VoiceSound? Speakers = null);

public enum MicrophoneState
{
    /// <summary>Conectado, mas fechado: ninguém precisa dele agora.</summary>
    Idle,
    Listening,

    /// <summary>O dispositivo não está ligado ao computador.</summary>
    Missing,
    Failed,
}

/// <param name="Device">O dispositivo encontrado, com o formato em uso se está aberto.</param>
/// <param name="LatencyMs">Atraso da entrada, segundo o driver.</param>
/// <param name="Problem">O que está errado, pronto para mostrar.</param>
public sealed record MicrophoneStatus(MicrophoneState State, AudioDevice? Device = null, bool IsExclusive = false, double LatencyMs = 0, string? Problem = null);

/// <summary>
/// Todos os microfones em uso. Abre cada dispositivo uma vez e entrega a cada microfone o seu canal;
/// se um some, os outros e a música seguem, e ele volta sozinho quando reaparece.
/// </summary>
public sealed partial class MicrophoneBank : IDisposable
{
    private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(30);

    private readonly IAudioBackend _backend;
    private readonly IMonotonicClock _clock;
    private readonly EchoReference? _music;
    private readonly ILogger<MicrophoneBank> _log;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Microphone> _microphones = [];
    private readonly Dictionary<string, OpenDevice> _open = [];
    private readonly Thread _supervisor;
    private volatile IReadOnlyList<MicrophoneSetup> _setups = [];
    private volatile IReadOnlyDictionary<string, MicrophoneStatus> _statuses = new Dictionary<string, MicrophoneStatus>();
    private volatile bool _stop;
    private int _holders;
    private long _releasedAt = long.MinValue;

    /// <param name="music">O que as caixas tocam, para a análise descontar.</param>
    public MicrophoneBank(IAudioBackend backend, IMonotonicClock clock, EchoReference? music, ILogger<MicrophoneBank> log)
    {
        _backend = backend;
        _clock = clock;
        _music = music;
        _log = log;
        backend.DevicesChanged += Wake;
        _supervisor = new Thread(Supervise) { Name = "Supervisor dos microfones", IsBackground = true };
        _supervisor.Start();
    }

    public event Action? StatusChanged;

    /// <summary>Um microfone passou a existir ou deixou de existir; quem liga o retorno à saída precisa saber.</summary>
    public event Action<Microphone, bool>? MicrophoneChanged;

    /// <summary>Quanto tempo os dispositivos continuam abertos depois que ninguém mais precisa deles.</summary>
    public TimeSpan CloseAfter { get; init; } = TimeSpan.FromSeconds(30);

    public IReadOnlyDictionary<string, MicrophoneStatus> Statuses => _statuses;

    public IReadOnlyList<Microphone> Microphones
    {
        get
        {
            lock (_lock)
            {
                return [.. _microphones.Values];
            }
        }
    }

    public Microphone? this[string id]
    {
        get
        {
            lock (_lock)
            {
                return _microphones.GetValueOrDefault(id);
            }
        }
    }

    /// <summary>Troca o conjunto de microfones. Os que continuam não param de ouvir.</summary>
    public void Arrange(IReadOnlyList<MicrophoneSetup> setups)
    {
        List<Microphone> added = [], removed = [];
        lock (_lock)
        {
            foreach (var setup in setups)
            {
                if (!_microphones.TryGetValue(setup.Id, out var microphone))
                {
                    _microphones[setup.Id] = microphone = new Microphone(setup.Id, _clock, _music, _log);
                    added.Add(microphone);
                }

                microphone.Gain = setup.Gain;
                microphone.Monitor.Sound = setup.Speakers ?? new VoiceSound();
                microphone.EchoDelayMs = setup.EchoDelayMs;
            }

            foreach (var id in _microphones.Keys.Except(setups.Select(s => s.Id)).ToList())
            {
                _microphones.Remove(id, out var gone);
                removed.Add(gone!);
            }

            _setups = [.. setups];
        }

        added.ForEach(m => MicrophoneChanged?.Invoke(m, true));
        removed.ForEach(m => MicrophoneChanged?.Invoke(m, false));

        lock (_lock)
        {
            foreach (var device in _open.Values)
            {
                device.Routes = [.. device.Routes.Where(r => !removed.Contains(r.Microphone))];
            }
        }

        foreach (var microphone in removed)
        {
            microphone.Dispose();
        }

        Wake();
    }

    /// <summary>Mantém os microfones abertos até o objeto devolvido ser descartado.</summary>
    public IDisposable Hold()
    {
        Interlocked.Increment(ref _holders);
        Wake();
        return new Holding(this);
    }

    public void Dispose()
    {
        _backend.DevicesChanged -= Wake;
        _stop = true;
        _wake.Set();
        _supervisor.Join();
        foreach (var microphone in _microphones.Values)
        {
            microphone.Dispose();
        }
    }

    /// <summary>
    /// Encontra o dispositivo de cada microfone. Ao trocar de porta USB o Windows dá outra identidade
    /// ao mesmo aparelho; ele é reconhecido pelo nome, mas só quando não há dúvida de qual é qual.
    /// </summary>
    internal static Dictionary<string, AudioDevice?> Match(IReadOnlyList<MicrophoneSetup> setups, IReadOnlyList<AudioDevice> devices)
    {
        var known = devices.ToDictionary(d => d.Id);
        var lost = setups.Where(s => !known.ContainsKey(s.DeviceId)).Select(s => (s.DeviceId, Name: PlainName(s.DeviceName))).Distinct().ToList();
        var free = devices.Where(d => setups.All(s => s.DeviceId != d.Id)).ToList();
        return setups.ToDictionary(s => s.Id, s =>
        {
            if (known.TryGetValue(s.DeviceId, out var device))
            {
                return device;
            }

            var name = PlainName(s.DeviceName);
            var candidates = free.Where(d => PlainName(d.Name) == name).ToList();
            return candidates.Count == 1 && lost.Count(l => l.Name == name) == 1 ? candidates[0] : null;
        });
    }

    /// <summary>O Windows numera aparelhos repetidos: "Microfone (2- USB Audio)" é o mesmo modelo de "Microfone (USB Audio)".</summary>
    private static string PlainName(string name) => Numbering().Replace(name, "(").Trim();

    [GeneratedRegex(@"\(\d+- ")]
    private static partial Regex Numbering();

    private void Supervise()
    {
        while (!_stop)
        {
            var wait = CheckEvery;
            try
            {
                wait = Adjust();
            }
            catch (Exception error)
            {
                // A supervisão não pode morrer: sem ela os microfones não voltariam.
                _log.LogError(error, "Falha ao cuidar dos microfones");
                wait = RetryEvery;
            }

            _wake.WaitOne(wait);
        }

        foreach (var id in _open.Keys.ToList())
        {
            Close(id);
        }
    }

    private TimeSpan Adjust()
    {
        var setups = _setups;
        var devices = _backend.Devices(AudioDirection.Input);
        var matches = Match(setups, devices);
        var (isWanted, closeIn) = Wanted();
        var requests = !isWanted ? [] : setups
            .Where(s => matches[s.Id] is not null)
            .GroupBy(s => matches[s.Id]!.Id)
            .ToDictionary(g => g.Key, g => new InputRequest(g.Key, g.Any(s => s.Exclusive)));

        foreach (var (id, open) in _open.ToList())
        {
            if (open.HasFailed || requests.GetValueOrDefault(id) != open.Request)
            {
                Close(id);
            }
        }

        var problems = new Dictionary<string, string>();
        // Um Bluetooth pode levar segundos para abrir: os outros não esperam por ele.
        foreach (var device in devices.Where(d => requests.ContainsKey(d.Id)).OrderBy(d => d.Connection == AudioConnection.Bluetooth))
        {
            if (!_open.ContainsKey(device.Id) && Open(device, requests[device.Id]) is { } problem)
            {
                problems[device.Id] = problem;
            }

            Connect(device.Id, setups.Where(s => matches[s.Id]?.Id == device.Id));

            // Quem já abriu aparece como aberto enquanto os outros ainda tentam.
            Report(setups, matches, problems);
        }

        Report(setups, matches, problems);
        var next = problems.Count > 0 ? RetryEvery : CheckEvery;
        return closeIn is { } soon && soon < next ? soon : next;
    }

    private (bool IsWanted, TimeSpan? CloseIn) Wanted()
    {
        if (Volatile.Read(ref _holders) > 0)
        {
            return (true, null);
        }

        if (Interlocked.Read(ref _releasedAt) is var released and not long.MinValue)
        {
            var left = CloseAfter - TimeSpan.FromMilliseconds(Environment.TickCount64 - released);
            return left > TimeSpan.Zero ? (true, left + TimeSpan.FromMilliseconds(20)) : (false, null);
        }

        return (false, null);
    }

    private string? Open(AudioDevice device, InputRequest request)
    {
        var open = new OpenDevice(request);
        try
        {
            open.Stream = _backend.OpenInput(request, open.Receive, error =>
            {
                _log.LogWarning(error, "O microfone {Device} parou: {Error}", device.Name, error.Message);
                open.HasFailed = true;
                Wake();
            });
        }
        catch (AudioDeviceException error)
        {
            _log.LogWarning(error, "O microfone {Device} não abriu", device.Name);
            return error.Message;
        }

        _log.LogInformation(
            "Ouvindo {Device}: {Channels} canais, {Mode}, {Latency:0} ms",
            device.Name,
            open.Stream.Device.Channels,
            open.Stream.IsExclusive ? "exclusivo" : "compartilhado",
            open.Stream.LatencyMs);
        lock (_lock)
        {
            _open[device.Id] = open;
        }

        return null;
    }

    private void Connect(string deviceId, IEnumerable<MicrophoneSetup> setups)
    {
        lock (_lock)
        {
            if (!_open.TryGetValue(deviceId, out var open))
            {
                return;
            }

            Route[] routes = [.. setups
                .Where(s => s.Channel < open.Stream!.Device.Channels && _microphones.ContainsKey(s.Id))
                .Select(s => new Route(_microphones[s.Id], s.Channel))];
            foreach (var route in routes.Except(open.Routes))
            {
                route.Microphone.Reopen();
            }

            open.Routes = routes;
        }
    }

    private void Close(string deviceId)
    {
        OpenDevice? open;
        lock (_lock)
        {
            if (!_open.Remove(deviceId, out open))
            {
                return;
            }
        }

        open.Stream?.Dispose();
    }

    private void Report(IReadOnlyList<MicrophoneSetup> setups, Dictionary<string, AudioDevice?> matches, Dictionary<string, string> problems)
    {
        var statuses = setups.ToDictionary(s => s.Id, s => Describe(s, matches[s.Id], problems));
        var before = _statuses;
        if (before.Count == statuses.Count && statuses.All(s => before.TryGetValue(s.Key, out var old) && old == s.Value))
        {
            return;
        }

        _statuses = statuses;
        StatusChanged?.Invoke();
    }

    private MicrophoneStatus Describe(MicrophoneSetup setup, AudioDevice? device, Dictionary<string, string> problems)
    {
        if (device is null)
        {
            return new MicrophoneStatus(MicrophoneState.Missing, Problem: $"{setup.DeviceName} não está conectado.");
        }

        if (problems.TryGetValue(device.Id, out var problem))
        {
            return new MicrophoneStatus(MicrophoneState.Failed, device, Problem: problem);
        }

        if (!_open.TryGetValue(device.Id, out var open))
        {
            return new MicrophoneStatus(MicrophoneState.Idle, device);
        }

        var stream = open.Stream!;
        return setup.Channel < stream.Device.Channels
            ? new MicrophoneStatus(MicrophoneState.Listening, stream.Device, stream.IsExclusive, stream.LatencyMs, setup.Exclusive && !stream.IsExclusive ? "O dispositivo não aceitou o modo exclusivo; usando o compartilhado." : null)
            : new MicrophoneStatus(MicrophoneState.Failed, stream.Device, Problem: $"Este dispositivo só tem {stream.Device.Channels} {(stream.Device.Channels == 1 ? "canal" : "canais")}; escolha outro canal.");
    }

    private void Wake()
    {
        if (!_stop)
        {
            _wake.Set();
        }
    }

    private sealed record Route(Microphone Microphone, int Channel);

    private sealed class OpenDevice(InputRequest request)
    {
        private volatile Route[] _routes = [];
        private volatile bool _hasFailed;

        public InputRequest Request => request;

        public IAudioStream? Stream { get; set; }

        public Route[] Routes
        {
            get => _routes;
            set => _routes = value;
        }

        public bool HasFailed
        {
            get => _hasFailed;
            set => _hasFailed = value;
        }

        /// <summary>Linha da captura: cada microfone recebe só o próprio canal.</summary>
        public void Receive(ReadOnlySpan<float> interleaved, int channels, double capturedAtMs, bool afterBreak)
        {
            foreach (var route in _routes)
            {
                if (route.Channel < channels)
                {
                    route.Microphone.Hear(interleaved, channels, route.Channel, capturedAtMs, afterBreak);
                }
            }
        }
    }

    private sealed class Holding(MicrophoneBank owner) : IDisposable
    {
        private MicrophoneBank? _owner = owner;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owner, null) is { } bank)
            {
                Interlocked.Exchange(ref bank._releasedAt, Environment.TickCount64);
                Interlocked.Decrement(ref bank._holders);
                bank.Wake();
            }
        }
    }
}
