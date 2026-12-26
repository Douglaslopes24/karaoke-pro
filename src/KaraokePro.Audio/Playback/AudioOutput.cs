using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using Microsoft.Extensions.Logging;

namespace KaraokePro.Audio.Playback;

/// <param name="Device">Por onde o som está saindo agora; nulo se não há saída.</param>
/// <param name="Problem">O que está errado, pronto para mostrar.</param>
public sealed record OutputStatus(AudioDevice? Device, bool IsExclusive, double LatencyMs, string? Problem);

/// <summary>O nível do que saiu nas caixas, em decibéis.</summary>
/// <param name="PeakDb">Maior pico; zero é o máximo da placa.</param>
/// <param name="HeldDb">Quanto a proteção precisou abaixar para nada estourar.</param>
public readonly record struct OutputLevel(double PeakDb, double HeldDb);

/// <param name="DeviceId">Nulo usa a saída padrão do Windows e acompanha quando ela muda.</param>
/// <param name="DelayMs">Atraso depois da placa (televisão, caixa Bluetooth), medido ou ajustado à mão.</param>
public sealed record OutputChoice(string? DeviceId = null, string? DeviceName = null, bool Exclusive = false, int BufferMs = 30, double DelayMs = 0);

/// <summary>
/// A saída de som do karaokê. Soma as fontes, protege contra picos e mantém um dispositivo aberto:
/// se ele some, passa para outro em instantes, e volta quando o escolhido reaparece.
/// </summary>
public sealed class AudioOutput : IDisposable
{
    private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(30);

    private readonly IAudioBackend _backend;
    private readonly ILogger<AudioOutput> _log;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Limiter _limiter = new();
    private readonly Lock _inputsLock = new();
    private readonly Thread _supervisor;
    private volatile IMixerInput[] _inputs = [];
    private volatile OutputChoice _choice;
    private volatile OutputStatus _status = new(null, false, 0, null);
    private volatile bool _stop;
    private volatile bool _failed;
    private float _peak;
    private float _held = 1;

    public AudioOutput(IAudioBackend backend, OutputChoice choice, ILogger<AudioOutput> log)
    {
        _backend = backend;
        _choice = choice;
        _log = log;
        backend.DevicesChanged += Wake;
        _supervisor = new Thread(Supervise) { Name = "Supervisor da saída", IsBackground = true };
        _supervisor.Start();
    }

    public event Action? StatusChanged;

    public OutputStatus Status => _status;

    /// <summary>O que saiu desde a última leitura, para o medidor.</summary>
    public OutputLevel TakeLevel() => new(Decibels(Interlocked.Exchange(ref _peak, 0)), -Decibels(Interlocked.Exchange(ref _held, 1)));

    public void Choose(OutputChoice choice)
    {
        _choice = choice;
        Wake();
    }

    public void Attach(IMixerInput input)
    {
        lock (_inputsLock)
        {
            _inputs = [.. _inputs, input];
        }
    }

    public void Detach(IMixerInput input)
    {
        lock (_inputsLock)
        {
            _inputs = [.. _inputs.Where(i => i != input)];
        }
    }

    public void Dispose()
    {
        _backend.DevicesChanged -= Wake;
        _stop = true;
        _wake.Set();
        _supervisor.Join();
    }

    private void Render(Span<float> stereo, double playsAtMs)
    {
        stereo.Clear();
        var heardAt = playsAtMs + Limiter.DelayMs + _choice.DelayMs;
        foreach (var input in _inputs)
        {
            input.Mix(stereo, heardAt);
        }

        _limiter.Process(stereo);
        var peak = 0f;
        foreach (var sample in stereo)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        if (peak > Volatile.Read(ref _peak))
        {
            Volatile.Write(ref _peak, peak);
        }

        if (_limiter.TakeReduction() is var held && held < Volatile.Read(ref _held))
        {
            Volatile.Write(ref _held, held);
        }
    }

    private static double Decibels(double level) => Math.Max(-100, 20 * Math.Log10(level + 1e-9));

    private void Supervise()
    {
        IAudioStream? stream = null;
        OutputRequest? opened = null;
        while (!_stop)
        {
            try
            {
                (stream, opened) = Adjust(stream, opened);
            }
            catch (Exception error)
            {
                // A supervisão não pode morrer: sem ela o som não voltaria.
                _log.LogError(error, "Falha ao cuidar da saída de som");
                stream?.Dispose();
                (stream, opened) = (null, null);
                Report(new OutputStatus(null, false, 0, "A saída de som falhou; tentando de novo."));
            }

            // Com tudo bem, só acorda quando algo muda.
            _wake.WaitOne(stream is null ? RetryEvery : CheckEvery);
        }

        stream?.Dispose();
    }

    private (IAudioStream? Stream, OutputRequest? Request) Adjust(IAudioStream? stream, OutputRequest? opened)
    {
        var choice = _choice;
        var devices = _backend.Devices(AudioDirection.Output);
        var wanted = choice.DeviceId is { } id ? devices.FirstOrDefault(d => d.Id == id) : null;
        var target = wanted ?? devices.FirstOrDefault(d => d.IsDefault) ?? devices.FirstOrDefault();
        var note = choice.DeviceId is not null && wanted is null && target is not null
            ? $"A saída escolhida ({choice.DeviceName ?? "dispositivo removido"}) não está conectada. O som está saindo em {target.Name}."
            : null;

        var request = target is null ? null : new OutputRequest(target.Id, choice.Exclusive, choice.BufferMs);
        if (stream is not null && !_failed && request == opened)
        {
            Report(new OutputStatus(stream.Device, stream.IsExclusive, stream.LatencyMs, note));
            return (stream, opened);
        }

        stream?.Dispose();
        _failed = false;
        if (request is null)
        {
            Report(new OutputStatus(null, false, 0, "Nenhuma saída de som encontrada. Ligue uma caixa ou a televisão."));
            return (null, null);
        }

        try
        {
            var fresh = _backend.OpenOutput(request, Render, error =>
            {
                _log.LogWarning(error, "A saída {Device} parou: {Error}", target!.Name, error.Message);
                _failed = true;
                Wake();
            });
            _log.LogInformation("Som saindo em {Device} ({Mode}, {Latency:0} ms)", target!.Name, fresh.IsExclusive ? "exclusivo" : "compartilhado", fresh.LatencyMs);
            Report(new OutputStatus(fresh.Device, fresh.IsExclusive, fresh.LatencyMs, note ?? (choice.Exclusive && !fresh.IsExclusive ? "O dispositivo não aceitou o modo exclusivo; usando o compartilhado." : null)));
            return (fresh, request);
        }
        catch (AudioDeviceException error)
        {
            if (_status.Problem != error.Message)
            {
                _log.LogWarning(error, "A saída {Device} não abriu", target!.Name);
            }

            Report(new OutputStatus(null, false, 0, error.Message));
            return (null, null);
        }
    }

    private void Report(OutputStatus status)
    {
        if (_status == status)
        {
            return;
        }

        _status = status;
        StatusChanged?.Invoke();
    }

    private void Wake()
    {
        if (!_stop)
        {
            _wake.Set();
        }
    }
}
