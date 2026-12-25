using System.Runtime.Versioning;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging;
using NAudio.Wave;

namespace KaraokePro.Audio.Devices;

/// <summary>
/// Interfaces de áudio com driver ASIO: o caminho mais curto entre o microfone e a caixa. Aparecem
/// ao lado dos dispositivos do Windows e nunca são escolhidas sozinhas.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AsioBackend(IMonotonicClock clock, ILogger<AsioBackend> log) : IAudioBackend
{
    private const string Prefix = "asio:";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, AsioSession> _sessions = [];

    // Um driver ASIO não avisa quando aparece ou some; a lista vem do registro do Windows.
    public event Action? DevicesChanged
    {
        add { }
        remove { }
    }

    public static bool Owns(string deviceId) => deviceId.StartsWith(Prefix, StringComparison.Ordinal);

    public IReadOnlyList<AudioDevice> Devices(AudioDirection direction)
    {
        try
        {
            // Canais e frequência só se sabem com o driver aberto, e abrir todos para olhar poderia travar outro programa.
            return [.. AsioDevice.GetDriverNames().Select(name => new AudioDevice { Id = Prefix + name, Name = name, Direction = direction, Connection = AudioConnection.Asio })];
        }
        catch (Exception error)
        {
            log.LogWarning("Não foi possível listar os drivers ASIO: {Error}", error.Message);
            return [];
        }
    }

    public IAudioStream OpenOutput(OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed)
        => Join(request.DeviceId, AudioDirection.Output, session => session.Play(render, failed));

    public IAudioStream OpenInput(InputRequest request, CaptureCallback capture, Action<AudioDeviceException> failed)
        => Join(request.DeviceId, AudioDirection.Input, session => session.Capture(capture, failed));

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var session in _sessions.Values)
            {
                session.Close();
            }

            _sessions.Clear();
        }
    }

    private Stream Join(string id, AudioDirection direction, Func<AsioSession, IDisposable> attach)
    {
        var name = id[Prefix.Length..];
        lock (_lock)
        {
            if (!_sessions.TryGetValue(name, out var session) || session.HasFailed)
            {
                session?.Close();
                session = _sessions[name] = new AsioSession(name, clock, log);
            }

            if (direction == AudioDirection.Input ? session.Inputs == 0 : session.Outputs == 0)
            {
                Release(session);
                throw new AudioDeviceException(direction == AudioDirection.Input ? "Este driver ASIO não tem entradas." : "Este driver ASIO não tem saídas.");
            }

            var part = attach(session);
            return new Stream(
                new AudioDevice
                {
                    Id = id,
                    Name = name,
                    Direction = direction,
                    Connection = AudioConnection.Asio,
                    Channels = direction == AudioDirection.Input ? session.Inputs : session.Outputs,
                    SampleRate = session.SampleRate,
                },
                direction == AudioDirection.Input ? session.InputLatencyMs : session.OutputLatencyMs,
                () =>
                {
                    lock (_lock)
                    {
                        part.Dispose();
                        Release(session);
                    }
                });
        }
    }

    /// <summary>O driver é devolvido quando ninguém mais o usa.</summary>
    private void Release(AsioSession session)
    {
        if (session.IsInUse)
        {
            return;
        }

        session.Close();
        if (_sessions.GetValueOrDefault(session.Name) == session)
        {
            _sessions.Remove(session.Name);
        }
    }

    private sealed class Stream(AudioDevice device, double latencyMs, Action close) : IAudioStream
    {
        private Action? _close = close;

        public AudioDevice Device => device;

        public bool IsExclusive => true;

        public double LatencyMs => latencyMs;

        public void Dispose() => Interlocked.Exchange(ref _close, null)?.Invoke();
    }
}

/// <summary>
/// Um driver ASIO aberto. O driver só aceita um dono e entrega entrada e saída na mesma chamada,
/// então as duas direções dividem esta sessão. Ele é aberto e fechado sempre na mesma linha de execução.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class AsioSession
{
    private readonly IMonotonicClock _clock;
    private readonly ILogger _log;
    private readonly ManualResetEventSlim _closing = new(false);
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private readonly StreamTimeline _outputTime = new(AudioFormat.SampleRate);
    private volatile PlayPart? _play;
    private volatile CapturePart? _capture;
    private volatile bool _failed;
    private float[] _stereo = [];
    private float[] _captured = [];

    public AsioSession(string name, IMonotonicClock clock, ILogger log)
    {
        Name = name;
        _clock = clock;
        _log = log;
        _thread = new Thread(Run) { Name = $"ASIO {name}", IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        try
        {
            _opened.Task.GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            _thread.Join();
            throw new AudioDeviceException($"O driver ASIO {name} não abriu. Outro programa pode estar com ele.", error);
        }
    }

    public string Name { get; }

    public int Inputs { get; private set; }

    public int Outputs { get; private set; }

    public int SampleRate { get; private set; }

    public double InputLatencyMs { get; private set; }

    public double OutputLatencyMs { get; private set; }

    public bool HasFailed => _failed;

    public bool IsInUse => _play is not null || _capture is not null;

    public IDisposable Play(RenderCallback render, Action<AudioDeviceException> failed)
    {
        if (_play is not null)
        {
            throw new AudioDeviceException("Esta saída ASIO já está em uso.");
        }

        return _play = new PlayPart(this, SampleRate == AudioFormat.SampleRate ? render : new OutputConverter(SampleRate, render).Fill, failed);
    }

    public IDisposable Capture(CaptureCallback capture, Action<AudioDeviceException> failed)
    {
        if (_capture is not null)
        {
            throw new AudioDeviceException("Esta entrada ASIO já está em uso.");
        }

        return _capture = new CapturePart(this, new InputConverter(SampleRate, Inputs, capture), failed);
    }

    public void Close()
    {
        _closing.Set();
        if (_thread != Thread.CurrentThread)
        {
            _thread.Join();
        }
    }

    private void Run()
    {
        AsioDevice? device = null;
        try
        {
            device = AsioDevice.Open(Name);
            var (inputs, outputs) = (device.Capabilities.AllInputChannels, device.Capabilities.AllOutputChannels);
            int? rate = device.IsSampleRateSupported(AudioFormat.SampleRate) ? AudioFormat.SampleRate : null;
            device.Stopped += (_, e) => Fail(e.Exception?.Message ?? "O driver ASIO parou.", e.Exception);
            // As configurações do driver mudaram: quem usa abre de novo, já com as novas.
            device.DriverResetRequest += (_, _) => Fail("O driver ASIO pediu para recomeçar.", null);
            if (outputs.Length > 0)
            {
                device.InitDuplex(new AsioDuplexOptions { InputChannels = inputs, OutputChannels = [.. outputs.Take(2)], SampleRate = rate, Processor = Process });
            }
            else
            {
                device.InitRecording(new AsioRecordingOptions { InputChannels = inputs, SampleRate = rate });
                device.AudioCaptured += (_, e) => Receive(e);
            }

            (Inputs, Outputs, SampleRate) = (inputs.Length, Math.Min(2, outputs.Length), device.CurrentSampleRate);
            InputLatencyMs = device.InputLatencySamples * 1000.0 / SampleRate;
            OutputLatencyMs = device.OutputLatencySamples * 1000.0 / SampleRate;
            _stereo = new float[device.FramesPerBuffer * 2];
            _captured = new float[device.FramesPerBuffer * Math.Max(1, Inputs)];
            device.Start();
            _log.LogInformation("Driver ASIO {Name} aberto: {Inputs} entradas, {Outputs} saídas, {Rate} Hz, {Frames} quadros", Name, Inputs, Outputs, SampleRate, device.FramesPerBuffer);
            _opened.SetResult();
            _closing.Wait();
        }
        catch (Exception error)
        {
            _failed = true;
            _opened.TrySetException(error);
        }
        finally
        {
            try
            {
                device?.Dispose();
            }
            catch (Exception error)
            {
                _log.LogWarning(error, "O driver ASIO {Name} não fechou direito", Name);
            }
        }
    }

    private void Process(in AsioProcessBuffers buffers)
    {
        var now = _clock.NowMs;
        if (_capture is { } capture)
        {
            for (var channel = 0; channel < Inputs; channel++)
            {
                Interleave(buffers.GetInput(channel), channel);
            }

            capture.Converter.Push(_captured.AsSpan(0, buffers.Frames * Inputs), now - InputLatencyMs, afterBreak: false);
        }

        if (_play is { } play)
        {
            var stereo = _stereo.AsSpan(0, buffers.Frames * 2);
            play.Fill(stereo, _outputTime.Next(now + OutputLatencyMs, (int)(buffers.Frames * (double)AudioFormat.SampleRate / SampleRate)));
            for (var channel = 0; channel < Outputs; channel++)
            {
                var output = buffers.GetOutput(channel);
                for (var i = 0; i < output.Length; i++)
                {
                    // Uma saída só recebe os dois lados somados.
                    output[i] = Outputs == 1 ? (stereo[i * 2] + stereo[(i * 2) + 1]) / 2 : stereo[(i * 2) + channel];
                }
            }
        }
    }

    private void Receive(AsioAudioCapturedEventArgs e)
    {
        if (_capture is { } capture)
        {
            for (var channel = 0; channel < Inputs; channel++)
            {
                Interleave(e.GetChannel(channel), channel);
            }

            capture.Converter.Push(_captured.AsSpan(0, e.Frames * Inputs), _clock.NowMs - InputLatencyMs, afterBreak: false);
        }
    }

    private void Interleave(ReadOnlySpan<float> samples, int channel)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            _captured[(i * Inputs) + channel] = samples[i];
        }
    }

    private void Fail(string message, Exception? error)
    {
        if (_failed || _closing.IsSet)
        {
            return;
        }

        _failed = true;
        var problem = new AudioDeviceException(message, error);
        _play?.Failed(problem);
        _capture?.Failed(problem);
    }

    private sealed record PlayPart(AsioSession Session, RenderCallback Fill, Action<AudioDeviceException> Failed) : IDisposable
    {
        public void Dispose() => Session._play = null;
    }

    private sealed record CapturePart(AsioSession Session, InputConverter Converter, Action<AudioDeviceException> Failed) : IDisposable
    {
        public void Dispose() => Session._capture = null;
    }
}
