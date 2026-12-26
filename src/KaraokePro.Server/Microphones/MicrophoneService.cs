using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Microphones;
using KaraokePro.Core.People;
using KaraokePro.Core.Queue;
using KaraokePro.Core.Settings;
using KaraokePro.Core.Time;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Microphones;

/// <summary>O pedido não pode ser atendido; a mensagem é para quem usa.</summary>
public sealed class MicrophoneException(string message) : Exception(message);

/// <summary>Com qual microfone cada um canta a apresentação de agora.</summary>
/// <param name="Microphones">Na ordem dos cantores; nulo para quem ficou sem, ou espera a sua vez. Sem ninguém escalado, um só.</param>
public sealed record StageMicrophones(long Take, IReadOnlyList<string?> Microphones);

/// <summary>
/// Liga os microfones cadastrados ao palco, às caixas e às telas: abre quando alguém vai cantar ou
/// testar, decide quem usa qual, mede o atraso e avisa quando o som de algum está ruim.
/// </summary>
public sealed class MicrophoneService : BackgroundService
{
    private const int MeterMs = 50;
    private const double OpeningMs = 12_000;

    // A música é procurada na voz um pouco antes do atraso medido, para caber o erro da medida.
    private const double EchoMarginMs = 20;

    private static readonly HashSet<string> Editable = new(
        [
            nameof(MicrophoneProfile.Name), nameof(MicrophoneProfile.DeviceId), nameof(MicrophoneProfile.Channel), nameof(MicrophoneProfile.Exclusive),
            nameof(MicrophoneProfile.GainDb), nameof(MicrophoneProfile.Monitor), nameof(MicrophoneProfile.Volume), nameof(MicrophoneProfile.ParticipantId),
            nameof(MicrophoneProfile.Bass), nameof(MicrophoneProfile.Mid), nameof(MicrophoneProfile.Treble), nameof(MicrophoneProfile.Noise), nameof(MicrophoneProfile.Effects),
        ],
        StringComparer.OrdinalIgnoreCase);

    private readonly RealtimeHub _hub;
    private readonly SettingsStore _settings;
    private readonly MicrophoneBank _bank;
    private readonly IAudioBackend _backend;
    private readonly AudioOutput _output;
    private readonly StageService _stage;
    private readonly ParticipantRepository _people;
    private readonly IMonotonicClock _clock;
    private readonly ILogger<MicrophoneService> _log;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Dictionary<string, MicrophoneHealth> _health = [];
    private readonly Lock _applying = new();
    private readonly Lock _following = new();
    private volatile IReadOnlyDictionary<string, string> _warnings = new Dictionary<string, string>();
    private volatile StageMicrophones? _onStage;
    private volatile Calibration? _calibration;
    private IDisposable? _hold;

    public MicrophoneService(
        RealtimeHub hub,
        SettingsStore settings,
        MicrophoneBank bank,
        IAudioBackend backend,
        AudioOutput output,
        VoiceBus voices,
        StageService stage,
        ParticipantRepository people,
        IMonotonicClock clock,
        ILogger<MicrophoneService> log)
    {
        _hub = hub;
        _settings = settings;
        _bank = bank;
        _backend = backend;
        _output = output;
        _stage = stage;
        _people = people;
        _clock = clock;
        _log = log;

        hub.DefineTopic(Topics.Microphones, new AccessRule(DeviceRole.Guest, AllowDisplay: true), State);
        hub.DefineTopic(Topics.Meters, new AccessRule(DeviceRole.Operator, AllowDisplay: false), () => null);

        bank.MicrophoneChanged += (microphone, isNew) =>
        {
            if (isNew)
            {
                voices.Add(microphone.Monitor);
            }
            else
            {
                voices.Remove(microphone.Monitor);
            }
        };
        bank.StatusChanged += () =>
        {
            Follow();
            hub.Publish(Topics.Microphones);
            Wake();
        };
        hub.AudienceChanged += () =>
        {
            Follow();
            Wake();
        };
        stage.StateChanged += () =>
        {
            if (Follow())
            {
                hub.Publish(Topics.Microphones);
            }
        };
        output.StatusChanged += Refresh;
        settings.Changed += section =>
        {
            if (section == MicrophoneSettings.SectionName || section == SoundSettings.SectionName)
            {
                Refresh();
            }
        };
        Refresh();
    }

    /// <summary>Quem canta com qual; nulo com o palco vazio.</summary>
    public StageMicrophones? OnStage => _onStage;

    /// <summary>
    /// Quanto depois da hora marcada para a música soar este microfone a ouve, já descontado o ajuste da
    /// televisão; nulo enquanto não for medido com a saída em uso.
    /// </summary>
    public double? DelayMs(string id)
        => Profiles().FirstOrDefault(p => p.Id == id) is { } profile && Delay(profile) is { } delay ? delay.TotalMs - _settings.Get<SoundSettings>().OutputDelayMs : null;

    /// <summary>Só há um microfone para as duas pessoas?</summary>
    public bool MustShare(QueueItem item) => MicrophonePlan.Assign(item.Mode, item.Singers, Ready()) is [{ } one, { } other] && one == other;

    public object State()
    {
        var statuses = _bank.Statuses;
        return new
        {
            microphones = Profiles().Select(p => View(p, statuses.GetValueOrDefault(p.Id))),
            onStage = _onStage,
            calibrating = _calibration?.MicrophoneId,
        };
    }

    /// <exception cref="MicrophoneException">Já está em uso ou não existe.</exception>
    public MicrophoneProfile Add(string deviceId, int channel, string? name)
    {
        var device = Input(deviceId);
        MicrophoneProfile? added = null;
        _settings.Update<MicrophoneSettings>(s =>
        {
            if (s.Microphones.Count >= MicrophoneSettings.Most)
            {
                throw new MicrophoneException($"O limite é de {MicrophoneSettings.Most} microfones.");
            }

            RequireFree(s.Microphones, deviceId, channel, null);
            added = new MicrophoneProfile { Id = Guid.NewGuid().ToString("N")[..8], Name = Name(s.Microphones, name), DeviceId = device.Id, DeviceName = device.Name, Channel = channel };
            return s with { Microphones = [.. s.Microphones, added] };
        });
        return Profiles().First(p => p.Id == added!.Id);
    }

    /// <summary>Muda só o que veio em <paramref name="change"/>.</summary>
    /// <returns>Nulo se o microfone não existe mais.</returns>
    /// <exception cref="JsonException">Um campo veio com o tipo errado.</exception>
    /// <exception cref="MicrophoneException">O dispositivo não serve ou o canal já está em uso.</exception>
    public MicrophoneProfile? Change(string id, JsonObject change)
    {
        _settings.Update<MicrophoneSettings>(s =>
        {
            if (s.Microphones.FirstOrDefault(p => p.Id == id) is not { } current)
            {
                return s;
            }

            var merged = JsonSerializer.SerializeToNode(current, SettingsStore.Json)!.AsObject();
            foreach (var (name, value) in change.Where(field => Editable.Contains(field.Key) && merged.ContainsKey(field.Key)))
            {
                merged[name] = value?.DeepClone();
            }

            var updated = merged.Deserialize<MicrophoneProfile>(SettingsStore.Json)!;
            if (updated.DeviceId != current.DeviceId)
            {
                // Outro aparelho tem outro atraso.
                updated = updated with { DeviceName = Input(updated.DeviceId).Name, Delays = [] };
            }

            RequireFree(s.Microphones, updated.DeviceId, updated.Channel, id);
            if (updated.ParticipantId is { } owner && _people.Find(owner) is null)
            {
                throw new MicrophoneException("Participante não encontrado.");
            }

            return s with
            {
                // Cada pessoa tem no máximo um microfone próprio.
                Microphones = [.. s.Microphones.Select(p => p.Id == id ? updated
                    : updated.ParticipantId is { } person && p.ParticipantId == person ? p with { ParticipantId = null }
                    : p)],
            };
        });
        return Profiles().FirstOrDefault(p => p.Id == id);
    }

    public bool Remove(string id)
    {
        var existed = false;
        _settings.Update<MicrophoneSettings>(s =>
        {
            existed = s.Microphones.Any(p => p.Id == id);
            return s with { Microphones = [.. s.Microphones.Where(p => p.Id != id)] };
        });
        return existed;
    }

    /// <summary>Toca bipes e mede quanto demoram até este microfone. Leva de cinco a dez segundos, e o palco precisa estar livre.</summary>
    /// <exception cref="MicrophoneException">Não deu para medir; a mensagem diz por quê.</exception>
    public async Task<MeasuredDelay> CalibrateAsync(string id, CancellationToken cancellation)
    {
        if (Profiles().All(p => p.Id != id))
        {
            throw new MicrophoneException("Esse microfone não existe mais.");
        }

        if (_stage.State.Phase != StagePhase.Idle)
        {
            throw new MicrophoneException("Pare a música antes de medir o atraso.");
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var calibration = new Calibration(id, stop);
        if (Interlocked.CompareExchange(ref _calibration, calibration, null) is not null)
        {
            throw new MicrophoneException("Já há uma medição em andamento.");
        }

        try
        {
            Refresh();
            using var hold = _bank.Hold();
            var microphone = await OpenAsync(id, stop.Token);
            var output = _output.Status is { Device: { } device, Problem: null } ? device : throw new MicrophoneException(_output.Status.Problem ?? "A saída de som ainda está abrindo.");
            var measured = await LatencyProbe.MeasureAsync(_output, microphone, WaitAsync, stop.Token);
            if (measured.DelayMs is not { } delay)
            {
                throw new MicrophoneException(measured.Problem ?? "Não foi possível medir.");
            }

            // Guarda contando do que o Windows informa: se o atraso da televisão for ajustado depois, a medida continua valendo.
            var total = delay + _settings.Get<SoundSettings>().OutputDelayMs;
            var result = new MeasuredDelay(output.Id, output.Name, Math.Round(total, 1), Math.Round(measured.SpreadMs, 1), DateTimeOffset.UtcNow);
            _settings.Update<MicrophoneSettings>(s => s with
            {
                Microphones = [.. s.Microphones.Select(p => p.Id == id ? p with { Delays = [result, .. p.Delays.Where(d => d.OutputId != output.Id)] } : p)],
            });
            _log.LogInformation("Atraso de {Microphone} com {Output}: {Delay:0.0} ms, variando {Spread:0.0} ms", id, output.Name, total, measured.SpreadMs);
            return result;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new MicrophoneException("Uma música começou durante a medição. Meça de novo com o palco livre.");
        }
        finally
        {
            _calibration = null;
            Refresh();
        }
    }

    public override void Dispose()
    {
        lock (_following)
        {
            _hold?.Dispose();
            _hold = null;
        }

        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                if (_bank.Statuses.Values.Any(s => s.State == MicrophoneState.Listening))
                {
                    await Task.Delay(MeterMs, stoppingToken);
                }
                else
                {
                    await _wake.Reader.ReadAsync(stoppingToken);
                }

                try
                {
                    Measure();
                }
                catch (Exception error)
                {
                    // Os medidores podem falhar; a festa, não.
                    _log.LogError(error, "Falha nos medidores dos microfones");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento normal.
        }
    }

    /// <summary>Lê todos os medidores: manda para as telas que mostram e procura problemas.</summary>
    private void Measure()
    {
        var statuses = _bank.Statuses;
        var meters = new List<object>();
        var warnings = new Dictionary<string, string>();
        foreach (var microphone in _bank.Microphones)
        {
            var id = microphone.Id;
            if (statuses.GetValueOrDefault(id)?.State != MicrophoneState.Listening)
            {
                _health.Remove(id);
                continue;
            }

            if (!_health.TryGetValue(id, out var health))
            {
                _health[id] = health = new MicrophoneHealth();
            }

            var reading = microphone.Read();
            var howl = microphone.Monitor.Howl.State;
            if (health.Check(reading, howl, microphone.Load, microphone.DroppedBlocks, microphone.Breaks, _clock.NowMs) is { } warning)
            {
                warnings[id] = warning;
            }

            var note = reading.Voice is { HasNote: true } voice ? voice.Note : (float?)null;
            meters.Add(new
            {
                id,
                peakDb = Math.Round(reading.PeakDb, 1),
                levelDb = Math.Round(reading.LevelDb, 1),
                noiseDb = Math.Round(reading.NoiseDb, 1),
                clipped = reading.IsClipped,
                voice = reading.Voice?.IsVoice ?? false,
                note = note is null ? (double?)null : Math.Round(note.Value, 2),
                noteName = note is null ? null : Notes.Name(note.Value),
                // Quanto a nota sustentada balança: é a firmeza da voz.
                wobble = reading.Note is { } held ? Math.Round(held.WobbleCents) : (double?)null,
                load = Math.Round(microphone.Load, 3),
                // As frequências cortadas nas caixas porque apitavam, e o quanto a voz foi abaixada por causa disso.
                cuts = howl.Cuts,
                loweredDb = howl.LoweredDb,
            });
        }

        var before = _warnings;
        if (before.Count != warnings.Count || warnings.Any(w => before.GetValueOrDefault(w.Key) != w.Value))
        {
            _warnings = warnings;
            foreach (var (id, warning) in warnings.Where(w => before.GetValueOrDefault(w.Key) != w.Value))
            {
                _log.LogWarning("Microfone {Id}: {Warning}", id, warning);
            }

            _hub.Publish(Topics.Microphones);
        }

        _hub.PublishLive(Topics.Meters, meters);
    }

    /// <summary>Leva as configurações até os microfones abertos.</summary>
    private void Refresh()
    {
        lock (_applying)
        {
            // Durante a medição os bipes não podem voltar às caixas pelo microfone.
            var isCalibrating = _calibration is not null;
            _bank.Arrange([.. Profiles().Select(p => new MicrophoneSetup(
                p.Id,
                p.DeviceId,
                p.DeviceName,
                p.Channel,
                (float)Math.Pow(10, p.GainDb / 20),
                Math.Max(0, (DelayMs(p.Id) ?? 0) - EchoMarginMs),
                p.Exclusive,
                p.Monitor && !isCalibrating ? new VoiceSound(StageTopics.ToLinear(p.Volume), p.Bass, p.Mid, p.Treble, p.Noise, p.Effects / 100f) : null))]);
        }

        Follow();
        _hub.Publish(Topics.Microphones);
    }

    /// <summary>Acompanha o palco: mantém os microfones abertos enquanto fazem falta e decide quem usa qual.</summary>
    /// <returns>Se mudou quem usa qual.</returns>
    private bool Follow()
    {
        var stage = _stage.State;

        // Com o resultado na tela, o fim da última nota ainda pode estar a caminho.
        var isBusy = stage.Phase != StagePhase.Idle;
        var profiles = Profiles();
        lock (_following)
        {
            if (isBusy)
            {
                _calibration?.Stop();
            }

            var isNeeded = isBusy || _hub.HasSubscribers(Topics.Meters) || profiles.Any(p => p.Monitor);
            if (isNeeded)
            {
                _hold ??= _bank.Hold();
            }
            else
            {
                _hold?.Dispose();
                _hold = null;
            }

            var before = _onStage;
            if (!isBusy || stage.Item is not { } item)
            {
                _onStage = null;
            }
            else if (before?.Take != stage.Take || stage.Phase == StagePhase.Announcing)
            {
                // Depois que a música começa ninguém troca de microfone sozinho: quem perdeu o seu espera ele voltar.
                var chosen = stage.Turn is { } turn ? MicrophonePlan.AssignTurn(turn, item.Singers, Ready()) : MicrophonePlan.Assign(item.Mode, item.Singers, Ready());
                if (before?.Take != stage.Take || !before.Microphones.SequenceEqual(chosen))
                {
                    _onStage = new StageMicrophones(stage.Take, chosen);
                }
            }

            return !ReferenceEquals(before, _onStage);
        }
    }

    private IReadOnlyList<MicrophoneProfile> Profiles() => _settings.Get<MicrophoneSettings>().Microphones;

    /// <summary>Os que podem ser usados agora. Um fechado conta: ele abre quando alguém for cantar.</summary>
    private List<MicrophoneProfile> Ready()
    {
        var statuses = _bank.Statuses;
        return [.. Profiles().Where(p => statuses.GetValueOrDefault(p.Id)?.State is not (MicrophoneState.Missing or MicrophoneState.Failed))];
    }

    private object View(MicrophoneProfile p, MicrophoneStatus? status)
    {
        var delay = Delay(p);
        return new
        {
            id = p.Id,
            name = p.Name,
            deviceId = p.DeviceId,
            deviceName = status?.Device?.Name ?? p.DeviceName,
            connection = status?.Device?.Connection,
            channel = p.Channel,
            channels = status?.Device?.Channels,
            sampleRate = status?.Device?.SampleRate,
            exclusive = p.Exclusive,
            gainDb = p.GainDb,
            monitor = p.Monitor,
            volume = p.Volume,
            bass = p.Bass,
            mid = p.Mid,
            treble = p.Treble,
            noise = p.Noise,
            effects = p.Effects,
            participantId = p.ParticipantId,
            state = status?.State ?? MicrophoneState.Idle,
            problem = status?.Problem ?? _warnings.GetValueOrDefault(p.Id),
            latencyMs = status is { State: MicrophoneState.Listening } ? Math.Round(status.LatencyMs) : (double?)null,
            delay = delay is null ? null : new { ms = Math.Round(delay.TotalMs), spreadMs = delay.SpreadMs, outputName = delay.OutputName, measuredAt = delay.MeasuredAt },
        };
    }

    /// <summary>A medida feita com a saída de som que está em uso.</summary>
    private MeasuredDelay? Delay(MicrophoneProfile profile)
        => _output.Status.Device is { } output ? profile.Delays.FirstOrDefault(d => d.OutputId == output.Id) : null;

    private AudioDevice Input(string id) => _backend.Devices(AudioDirection.Input).FirstOrDefault(d => d.Id == id)
        ?? throw new MicrophoneException("Esse dispositivo não está mais ligado ao computador.");

    private static void RequireFree(IReadOnlyList<MicrophoneProfile> profiles, string deviceId, int channel, string? except)
    {
        if (profiles.FirstOrDefault(p => p.DeviceId == deviceId && p.Channel == channel && p.Id != except) is { } other)
        {
            throw new MicrophoneException($"Esse canal já é o {other.Name}.");
        }
    }

    private static string Name(IReadOnlyList<MicrophoneProfile> profiles, string? wanted)
        => string.IsNullOrWhiteSpace(wanted)
            ? Enumerable.Range(1, MicrophoneSettings.Most).Select(n => $"Microfone {n}").First(n => profiles.All(p => p.Name != n))
            : wanted;

    private async Task<Microphone> OpenAsync(string id, CancellationToken cancellation)
    {
        var limit = _clock.NowMs + OpeningMs;
        while (true)
        {
            var status = _bank.Statuses.GetValueOrDefault(id);
            if (status?.State == MicrophoneState.Listening && _bank[id] is { } microphone)
            {
                return microphone;
            }

            if (status?.State is MicrophoneState.Missing or MicrophoneState.Failed || _clock.NowMs > limit)
            {
                throw new MicrophoneException(status?.Problem ?? "O microfone não abriu.");
            }

            await Task.Delay(20, cancellation);
        }
    }

    private async Task WaitAsync(double ms, CancellationToken cancellation)
    {
        for (var until = _clock.NowMs + ms; _clock.NowMs < until;)
        {
            await Task.Delay(15, cancellation);
        }
    }

    private void Wake() => _wake.Writer.TryWrite(true);

    private sealed class Calibration(string microphoneId, CancellationTokenSource stop)
    {
        public string MicrophoneId => microphoneId;

        public void Stop()
        {
            try
            {
                stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Terminou neste instante.
            }
        }
    }
}
