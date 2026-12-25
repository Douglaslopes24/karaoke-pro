using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace KaraokePro.Audio.Devices;

/// <summary>Som do Windows pela WASAPI, em modo compartilhado ou exclusivo.</summary>
[SupportedOSPlatform("windows")]
public sealed class WasapiBackend : IAudioBackend
{
    private static readonly PropertyKey EnumeratorName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);
    private static readonly PropertyKey FormFactor = new(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);
    private static readonly PropertyKey DeviceFormat = new(new Guid("f19f064d-082c-4e27-bc73-6882a1bb8e4c"), 0);

    private readonly IMonotonicClock _clock;
    private readonly ILogger<WasapiBackend> _log;
    private readonly Lock _lock = new();
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly MMDeviceNotificationClient _notifications;
    private readonly Dictionary<AudioDirection, IReadOnlyList<AudioDevice>> _known = [];

    public WasapiBackend(IMonotonicClock clock, ILogger<WasapiBackend> log)
    {
        _clock = clock;
        _log = log;
        _notifications = _enumerator.CreateNotificationClient(false);
        _notifications.DeviceAdded += (_, _) => Refresh();
        _notifications.DeviceRemoved += (_, _) => Refresh();
        _notifications.DeviceStateChanged += (_, _) => Refresh();
        _notifications.DefaultDeviceChanged += (_, e) =>
        {
            // O aviso chega uma vez por papel; só o de multimídia interessa.
            if (e.Role == Role.Multimedia)
            {
                Refresh();
            }
        };
    }

    public event Action? DevicesChanged;

    public IReadOnlyList<AudioDevice> Devices(AudioDirection direction)
    {
        lock (_lock)
        {
            if (_known.TryGetValue(direction, out var known))
            {
                return known;
            }

            return _known[direction] = List(direction);
        }
    }

    public IAudioStream OpenOutput(OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed)
        => new WasapiOutput(Find(request.DeviceId, AudioDirection.Output), request, render, failed, _clock, _log);

    public IAudioStream OpenInput(InputRequest request, CaptureCallback capture, Action<AudioDeviceException> failed)
        => new WasapiInput(Find(request.DeviceId, AudioDirection.Input), request, capture, failed, _clock, _log);

    public void Dispose()
    {
        _notifications.Dispose();
        _enumerator.Dispose();
    }

    internal static AudioDeviceException Explain(Exception error)
    {
        if (error is not COMException)
        {
            return new AudioDeviceException("O dispositivo parou de responder.", error);
        }

        var code = unchecked((uint)error.HResult);
        return new AudioDeviceException(
            code switch
            {
                0x88890004 => "O dispositivo foi desconectado.",
                0x8889000A => "O dispositivo está sendo usado por outro programa em modo exclusivo.",
                0x88890008 => "O dispositivo não aceitou o formato de áudio.",
                0x80070005 => "O Windows bloqueou o acesso ao dispositivo. Confira em Configurações, Privacidade, Microfone.",
                0x88890010 => "O serviço de áudio do Windows está parado.",
                _ => $"O dispositivo não abriu (0x{code:X8}).",
            },
            error);
    }

    private (MMDevice Endpoint, AudioDevice Info) Find(string id, AudioDirection direction)
    {
        var info = Devices(direction).FirstOrDefault(d => d.Id == id) ?? throw new AudioDeviceException("O dispositivo não está conectado.");
        try
        {
            return (_enumerator.GetDevice(id), info);
        }
        catch (COMException error)
        {
            throw Explain(error);
        }
    }

    private List<AudioDevice> List(AudioDirection direction)
    {
        var flow = direction == AudioDirection.Output ? DataFlow.Render : DataFlow.Capture;
        var devices = new List<AudioDevice>();
        try
        {
            var defaultId = "";
            if (_enumerator.TryGetDefaultAudioEndpoint(flow, Role.Multimedia, out var standard))
            {
                defaultId = standard.ID;
                standard.Dispose();
            }

            foreach (var endpoint in _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                using (endpoint)
                {
                    try
                    {
                        devices.Add(Describe(endpoint, direction, defaultId));
                    }
                    catch (COMException error)
                    {
                        // Um dispositivo saindo neste instante não esconde os outros.
                        _log.LogDebug(error, "Dispositivo ignorado");
                    }
                }
            }
        }
        catch (COMException error)
        {
            _log.LogWarning("Não foi possível listar os dispositivos de áudio: {Error}", error.Message);
        }

        return devices;
    }

    private static AudioDevice Describe(MMDevice endpoint, AudioDirection direction, string defaultId)
    {
        var properties = endpoint.Properties;
        var (channels, rate) = properties.TryGetValue(DeviceFormat, out byte[]? format) && format is { Length: >= 16 }
            ? (BitConverter.ToUInt16(format, 2), (int)BitConverter.ToUInt32(format, 4))
            : (0, 0);
        return new AudioDevice
        {
            Id = endpoint.ID,
            Name = endpoint.FriendlyName,
            Direction = direction,
            Channels = channels,
            SampleRate = rate,
            IsDefault = endpoint.ID == defaultId,
            Connection = Connection(
                properties.TryGetValue(EnumeratorName, out string? bus) ? bus ?? "" : "",
                properties.TryGetValue(FormFactor, out uint form) ? form : 10,
                endpoint.FriendlyName),
        };
    }

    internal static AudioConnection Connection(string bus, uint formFactor, string name)
    {
        if (bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) || name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) || name.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase))
        {
            return AudioConnection.Bluetooth;
        }

        if (formFactor == 9 || name.Contains("HDMI", StringComparison.OrdinalIgnoreCase))
        {
            return AudioConnection.Hdmi;
        }

        return bus.ToUpperInvariant() switch
        {
            "USB" => AudioConnection.Usb,
            "HDAUDIO" or "PCI" or "INTELAUDIO" => AudioConnection.Jack,
            "ROOT" or "SWD" => AudioConnection.Virtual,
            _ => name.Contains("USB", StringComparison.OrdinalIgnoreCase) ? AudioConnection.Usb : AudioConnection.Unknown,
        };
    }

    private void Refresh()
    {
        lock (_lock)
        {
            _known.Clear();
        }

        // O aviso vem de dentro do Windows; responder em outra linha evita prendê-lo.
        ThreadPool.QueueUserWorkItem(_ => DevicesChanged?.Invoke());
    }
}

/// <summary>Conversão entre as amostras do programa e as do dispositivo em modo exclusivo.</summary>
internal enum SampleKind
{
    Float32,
    Int32,
    Int24,
    Int16,
}

[SupportedOSPlatform("windows")]
internal static class WasapiFormats
{
    /// <summary>Formatos tentados no modo exclusivo, do melhor para o mais comum.</summary>
    public static IEnumerable<(WaveFormat Format, SampleKind Kind)> Exclusive(int rate, int channels)
    {
        var mask = Speakers(channels);
        yield return (new WaveFormatExtensible(rate, 32, channels, true, 32, mask), SampleKind.Float32);
        yield return (new WaveFormatExtensible(rate, 32, channels, false, 32, mask), SampleKind.Int32);
        yield return (new WaveFormatExtensible(rate, 32, channels, false, 24, mask), SampleKind.Int32);
        yield return (new WaveFormatExtensible(rate, 24, channels, false, 24, mask), SampleKind.Int24);
        yield return (new WaveFormatExtensible(rate, 16, channels, false, 16, mask), SampleKind.Int16);
        yield return (new WaveFormat(rate, 16, channels), SampleKind.Int16);
    }

    public static WaveFormat Shared(int rate, int channels) => new WaveFormatExtensible(rate, 32, channels, true, 32, Speakers(channels));

    /// <summary>Um canal é o do centro, dois são esquerdo e direito; acima disso não são caixas, são entradas de uma mesa.</summary>
    public static int Speakers(int channels) => channels switch
    {
        1 => 4,
        2 => 3,
        _ => 0,
    };

    public static unsafe void Read(nint source, Span<float> samples, SampleKind kind)
    {
        switch (kind)
        {
            case SampleKind.Float32:
                new ReadOnlySpan<float>((void*)source, samples.Length).CopyTo(samples);
                break;
            case SampleKind.Int32:
                var wide = new ReadOnlySpan<int>((void*)source, samples.Length);
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = wide[i] / 2147483648f;
                }

                break;
            case SampleKind.Int24:
                var bytes = new ReadOnlySpan<byte>((void*)source, samples.Length * 3);
                for (var i = 0; i < samples.Length; i++)
                {
                    // Os três bytes vão para a parte alta de um inteiro, que já traz o sinal.
                    samples[i] = ((bytes[i * 3] << 8) | (bytes[(i * 3) + 1] << 16) | (bytes[(i * 3) + 2] << 24)) / 2147483648f;
                }

                break;
            default:
                var narrow = new ReadOnlySpan<short>((void*)source, samples.Length);
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = narrow[i] / 32768f;
                }

                break;
        }
    }

    public static unsafe void Write(ReadOnlySpan<float> samples, nint target, SampleKind kind)
    {
        switch (kind)
        {
            case SampleKind.Float32:
                samples.CopyTo(new Span<float>((void*)target, samples.Length));
                break;
            case SampleKind.Int32:
                var wide = new Span<int>((void*)target, samples.Length);
                for (var i = 0; i < samples.Length; i++)
                {
                    wide[i] = (int)Math.Clamp(samples[i] * 2147483647.0, int.MinValue, int.MaxValue);
                }

                break;
            case SampleKind.Int24:
                var bytes = new Span<byte>((void*)target, samples.Length * 3);
                for (var i = 0; i < samples.Length; i++)
                {
                    var value = (int)(Math.Clamp(samples[i], -1f, 1f) * 8388607);
                    bytes[i * 3] = (byte)value;
                    bytes[(i * 3) + 1] = (byte)(value >> 8);
                    bytes[(i * 3) + 2] = (byte)(value >> 16);
                }

                break;
            default:
                var narrow = new Span<short>((void*)target, samples.Length);
                for (var i = 0; i < samples.Length; i++)
                {
                    narrow[i] = (short)(Math.Clamp(samples[i], -1f, 1f) * 32767);
                }

                break;
        }
    }
}

[SupportedOSPlatform("windows")]
internal sealed class WasapiOutput : IAudioStream
{
    private const int Channels = 2;
    private const long TicksPerMs = 10_000;

    private readonly MMDevice _endpoint;
    private readonly OutputRequest _request;
    private readonly RenderCallback _render;
    private readonly Action<AudioDeviceException> _failed;
    private readonly IMonotonicClock _clock;
    private readonly ILogger _log;
    private readonly AutoResetEvent _due = new(false);
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private volatile bool _stop;

    public WasapiOutput((MMDevice Endpoint, AudioDevice Info) device, OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed, IMonotonicClock clock, ILogger log)
    {
        (_endpoint, Device) = device;
        _request = request;
        _render = render;
        _failed = failed;
        _clock = clock;
        _log = log;
        // Tudo acontece na mesma linha de execução: abrir, tocar e fechar.
        _thread = AudioThread.Start("Saída de som", Run);
        try
        {
            _opened.Task.GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or ArgumentException)
        {
            _thread.Join();
            throw WasapiBackend.Explain(error);
        }
    }

    public AudioDevice Device { get; }

    public bool IsExclusive { get; private set; }

    public double LatencyMs { get; private set; }

    public void Dispose()
    {
        _stop = true;
        _due.Set();
        if (_thread != Thread.CurrentThread)
        {
            _thread.Join();
        }
    }

    private void Run()
    {
        AudioClient? client = null;
        try
        {
            SampleKind kind;
            (client, kind) = Open();
            var bufferFrames = client.BufferSize;
            LatencyMs = (client.StreamLatency / (double)TicksPerMs) + (bufferFrames / AudioFormat.FramesPerMs);
            _opened.SetResult();
            Play(client, kind, bufferFrames);
            client.Stop();
        }
        catch (Exception error)
        {
            if (!_opened.TrySetException(error) && !_stop)
            {
                _failed(WasapiBackend.Explain(error));
            }
        }
        finally
        {
            client?.Dispose();
            _endpoint.Dispose();
        }
    }

    private void Play(AudioClient client, SampleKind kind, int bufferFrames)
    {
        using var output = client.AudioRenderClient;
        using var position = client.AudioClockClient;
        var frequency = (double)position.Frequency;
        var timeline = new StreamTimeline(AudioFormat.SampleRate);
        var block = new float[bufferFrames * Channels];
        var written = 0L;
        var isStarted = false;
        while (!_stop)
        {
            // No modo exclusivo cada aviso troca o buffer inteiro; no compartilhado, completa o que falta.
            var frames = IsExclusive ? bufferFrames : bufferFrames - client.CurrentPadding;
            if (frames > 0)
            {
                var samples = block.AsSpan(0, frames * Channels);
                _render(samples, timeline.Next(PlaysAt(position, frequency, written, isStarted), frames));
                WasapiFormats.Write(samples, output.GetBuffer(frames), kind);
                output.ReleaseBuffer(frames, AudioClientBufferFlags.None);
                written += frames;
            }

            if (!isStarted)
            {
                client.Start();
                isStarted = true;
            }

            if (!_due.WaitOne(3000) && !_stop)
            {
                throw new TimeoutException("O dispositivo parou de pedir áudio.");
            }
        }
    }

    /// <summary>Quando o próximo quadro sairá, pelo contador da própria placa.</summary>
    private double PlaysAt(AudioClockClient position, double frequency, long written, bool isStarted)
    {
        var estimate = _clock.NowMs + LatencyMs;
        if (!isStarted || !position.GetPosition(out var played, out var qpc) || qpc == 0)
        {
            return estimate;
        }

        var measured = SystemMonotonicClock.FromQpc100Ns((long)qpc) + (((written / (double)AudioFormat.SampleRate) - (played / frequency)) * 1000);
        // Alguns drivers informam posições absurdas; nesse caso vale a conta pelo tamanho do buffer.
        return Math.Abs(measured - estimate) < 500 ? measured : estimate;
    }

    private (AudioClient Client, SampleKind Kind) Open()
    {
        if (_request.Exclusive)
        {
            try
            {
                if (OpenExclusive() is { } exclusive)
                {
                    IsExclusive = true;
                    return exclusive;
                }
            }
            catch (COMException error)
            {
                _log.LogWarning("Modo exclusivo recusado por {Device}: {Error}", Device.Name, WasapiBackend.Explain(error).Message);
            }
        }

        var client = _endpoint.CreateAudioClient();
        try
        {
            if (client.SupportsAudioClient2)
            {
                client.SetClientProperties(AudioStreamCategory.Media);
            }

            client.Initialize(
                AudioClientShareMode.Shared,
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                _request.BufferMs * TicksPerMs,
                0,
                WasapiFormats.Shared(AudioFormat.SampleRate, Channels),
                Guid.Empty);
            client.SetEventHandle(_due.SafeWaitHandle.DangerousGetHandle());
            return (client, SampleKind.Float32);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private (AudioClient, SampleKind)? OpenExclusive()
    {
        const int BufferNotAligned = unchecked((int)0x88890019);
        var probe = _endpoint.CreateAudioClient();
        var period = Math.Max(probe.MinimumDevicePeriod, _request.BufferMs * TicksPerMs / 2);
        var (format, kind) = WasapiFormats.Exclusive(AudioFormat.SampleRate, Channels).FirstOrDefault(f => probe.IsFormatSupported(AudioClientShareMode.Exclusive, f.Format));
        if (format is null)
        {
            probe.Dispose();
            return null;
        }

        var client = probe;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                client.Initialize(AudioClientShareMode.Exclusive, AudioClientStreamFlags.EventCallback, period, period, format, Guid.Empty);
                client.SetEventHandle(_due.SafeWaitHandle.DangerousGetHandle());
                return (client, kind);
            }
            catch (COMException error) when (error.HResult == BufferNotAligned && attempt == 0)
            {
                // O driver diz o tamanho que aceita; é preciso abrir de novo com ele.
                period = (long)((10_000_000.0 * client.BufferSize / AudioFormat.SampleRate) + 0.5);
                client.Dispose();
                client = _endpoint.CreateAudioClient();
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }
    }
}
