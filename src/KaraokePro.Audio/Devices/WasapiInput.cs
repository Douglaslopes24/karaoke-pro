using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace KaraokePro.Audio.Devices;

/// <summary>Um microfone, interface ou mesa de som pela WASAPI, com todos os canais que tiver.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WasapiInput : IAudioStream
{
    private const long TicksPerMs = 10_000;

    // Um microfone Bluetooth leva alguns segundos para trocar para o modo de voz.
    private const int FirstPacketMs = 10_000;
    private const int NextPacketMs = 3_000;

    private readonly MMDevice _endpoint;
    private readonly InputRequest _request;
    private readonly CaptureCallback _capture;
    private readonly Action<AudioDeviceException> _failed;
    private readonly IMonotonicClock _clock;
    private readonly ILogger _log;
    private readonly AutoResetEvent _due = new(false);
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private volatile bool _stop;

    public WasapiInput((MMDevice Endpoint, AudioDevice Info) device, InputRequest request, CaptureCallback capture, Action<AudioDeviceException> failed, IMonotonicClock clock, ILogger log)
    {
        (_endpoint, Device) = device;
        _request = request;
        _capture = capture;
        _failed = failed;
        _clock = clock;
        _log = log;
        _thread = AudioThread.Start("Entrada de som", Run);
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

    public AudioDevice Device { get; private set; }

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
            WaveFormat format;
            SampleKind kind;
            (client, format, kind) = Open();
            client.SetEventHandle(_due.SafeWaitHandle.DangerousGetHandle());
            // O som espera, no mínimo, um período do dispositivo antes de ser entregue.
            LatencyMs = (client.StreamLatency + (IsExclusive ? 0 : client.DefaultDevicePeriod)) / (double)TicksPerMs;
            Device = Device with { Channels = format.Channels };
            _opened.SetResult();
            Capture(client, format, kind);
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

    private void Capture(AudioClient client, WaveFormat format, SampleKind kind)
    {
        using var input = client.AudioCaptureClient;
        var converter = new InputConverter(format.SampleRate, format.Channels, _capture);
        var samples = new float[client.BufferSize * format.Channels];
        var isFirst = true;
        client.Start();
        while (!_stop)
        {
            if (!_due.WaitOne(isFirst ? FirstPacketMs : NextPacketMs) && !_stop)
            {
                throw new TimeoutException("O dispositivo parou de mandar áudio.");
            }

            // No modo exclusivo cada aviso traz exatamente um bloco; no compartilhado, zero ou mais.
            while (!_stop && (IsExclusive || input.GetNextPacketSize() > 0))
            {
                var data = input.GetBuffer(out var frames, out var flags, out _, out var qpc);
                if (frames > 0)
                {
                    var block = samples.AsSpan(0, frames * format.Channels);
                    if (flags.HasFlag(AudioClientBufferFlags.Silent))
                    {
                        block.Clear();
                    }
                    else
                    {
                        WasapiFormats.Read(data, block, kind);
                    }

                    var capturedAtMs = qpc != 0 && !flags.HasFlag(AudioClientBufferFlags.TimestampError)
                        ? SystemMonotonicClock.FromQpc100Ns(qpc)
                        : _clock.NowMs - LatencyMs - (frames * 1000.0 / format.SampleRate);
                    // O primeiro bloco sempre vem marcado como descontínuo; os outros, só quando algo se perdeu.
                    converter.Push(block, capturedAtMs, !isFirst && flags.HasFlag(AudioClientBufferFlags.DataDiscontinuity));
                    isFirst = false;
                }

                input.ReleaseBuffer(frames);
                if (IsExclusive)
                {
                    break;
                }
            }
        }
    }

    private (AudioClient Client, WaveFormat Format, SampleKind Kind) Open()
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

        // As "melhorias" do Windows e do driver (supressão de ruído, ganho automático, eco) deformam o
        // canto: primeiro pede o som cru. Nem todo dispositivo sabe entregar assim.
        try
        {
            return OpenShared(AudioClientStreamOptions.Raw);
        }
        catch (COMException error)
        {
            _log.LogDebug(error, "{Device} não entrega o som cru", Device.Name);
            return OpenShared(AudioClientStreamOptions.None);
        }
    }

    private (AudioClient, WaveFormat, SampleKind) OpenShared(AudioClientStreamOptions options)
    {
        var client = _endpoint.CreateAudioClient();
        try
        {
            if (options != AudioClientStreamOptions.None)
            {
                client.SetClientProperties(AudioStreamCategory.Other, options);
            }

            // Os canais são os do dispositivo: juntá-los misturaria dois microfones. Só a frequência é convertida.
            var native = client.MixFormat;
            var mask = (native as WaveFormatExtensible)?.ChannelMask ?? WasapiFormats.Speakers(native.Channels);
            var format = new WaveFormatExtensible(AudioFormat.SampleRate, 32, native.Channels, true, 32, mask);
            client.Initialize(
                AudioClientShareMode.Shared,
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                _request.BufferMs * TicksPerMs,
                0,
                format,
                Guid.Empty);
            return (client, format, SampleKind.Float32);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private (AudioClient, WaveFormat, SampleKind)? OpenExclusive()
    {
        const int BufferNotAligned = unchecked((int)0x88890019);
        var client = _endpoint.CreateAudioClient();
        try
        {
            var native = client.MixFormat;
            var (format, kind) = new[] { AudioFormat.SampleRate, native.SampleRate, Device.SampleRate, 44_100, 96_000, 16_000 }
                .Where(rate => rate > 0)
                .Distinct()
                .SelectMany(rate => WasapiFormats.Exclusive(rate, native.Channels))
                .FirstOrDefault(f => client.IsFormatSupported(AudioClientShareMode.Exclusive, f.Format));
            if (format is null)
            {
                client.Dispose();
                return null;
            }

            var period = Math.Max(client.MinimumDevicePeriod, _request.BufferMs * TicksPerMs / 2);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    client.Initialize(AudioClientShareMode.Exclusive, AudioClientStreamFlags.EventCallback, period, period, format, Guid.Empty);
                    return (client, format, kind);
                }
                catch (COMException error) when (error.HResult == BufferNotAligned && attempt == 0)
                {
                    // O driver diz o tamanho que aceita; é preciso abrir de novo com ele.
                    period = (long)((10_000_000.0 * client.BufferSize / format.SampleRate) + 0.5);
                    client.Dispose();
                    client = _endpoint.CreateAudioClient();
                }
            }
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
