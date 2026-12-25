using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using KaraokePro.Audio.Devices;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Xunit.Abstractions;

namespace KaraokePro.Audio.Tests;

[Trait("Category", RealSound.Category)]
[Collection(RealSound.Cable)]
[SuppressMessage("Interoperability", "CA1416", Justification = "Só roda no Windows; veja RealSound.")]
public sealed class WasapiTests(ITestOutputHelper log)
{
    private const double Tone = 1000;
    private const double ToneMs = 1500;

    [RealSoundFact]
    public void Os_dispositivos_do_Windows_sao_listados_com_formato_e_padrao()
    {
        using var backend = new WasapiBackend(SystemMonotonicClock.Instance, NullLogger<WasapiBackend>.Instance);

        foreach (var direction in Enum.GetValues<AudioDirection>())
        {
            var devices = backend.Devices(direction);
            foreach (var device in devices)
            {
                log.WriteLine(device.ToString());
            }

            Assert.Contains(devices, d => d.IsDefault);
            Assert.All(devices, d => Assert.True(d.Channels > 0 && d.SampleRate >= 8000));
        }
    }

    [RealSoundTheory]
    [InlineData(false, 30)]
    [InlineData(false, 80)]
    [InlineData(true, 30)]
    public async Task O_som_sai_sem_falhas_e_no_instante_previsto(bool exclusive, int bufferMs)
    {
        var clock = SystemMonotonicClock.Instance;
        using var backend = new WasapiBackend(clock, NullLogger<WasapiBackend>.Instance);
        var device = backend.Devices(AudioDirection.Output).First(d => d.Name.Contains(RealSound.Output!, StringComparison.OrdinalIgnoreCase));
        using var recorder = new Recorder(RealSound.Input!);
        AudioDeviceException? failure = null;
        var toneAt = double.PositiveInfinity;

        using (var output = backend.OpenOutput(new OutputRequest(device.Id, exclusive, bufferMs), Render, error => failure = error))
        {
            log.WriteLine($"Exclusivo: {output.IsExclusive}; atraso {output.LatencyMs:0.0} ms");
            await Task.Delay(700);
            Volatile.Write(ref toneAt, clock.NowMs + 500);
            await Task.Delay((int)(500 + ToneMs + 700));
        }

        Assert.Null(failure);
        var (startsAt, samples) = recorder.Stop();
        var level = Envelope(samples);
        var loudest = level.Max();
        var first = Array.FindIndex(level, v => v > loudest / 2);
        var last = Array.FindLastIndex(level, v => v > loudest / 2);
        var heardAt = startsAt + first;
        log.WriteLine($"Carimbos da captura: {recorder.Spread}");
        log.WriteLine($"Pico {loudest:0.000}; previsto {toneAt:0.0}, ouvido {heardAt:0.0} (diferença {heardAt - toneAt:0.0} ms); durou {last - first + 1} ms");

        Assert.True(loudest > 0.05, "O tom não chegou à entrada.");
        Assert.InRange(last - first + 1, ToneMs - 6, ToneMs + 6);
        Assert.All(level[(first + 5)..(last - 5)], v => Assert.InRange(v, loudest * 0.7, loudest * 1.05));
        // O cabo virtual tem o próprio atraso e conta o tempo em blocos de 10 ms.
        Assert.InRange(heardAt - toneAt, -10, 200);

        void Render(Span<float> stereo, double playsAtMs)
        {
            var from = Volatile.Read(ref toneAt);
            for (var i = 0; i < stereo.Length; i += 2)
            {
                var since = playsAtMs + (i / 2 / AudioFormat.FramesPerMs) - from;
                stereo[i] = stereo[i + 1] = since is >= 0 and < ToneMs ? (float)(0.5 * Math.Sin(2 * Math.PI * Tone * since / 1000)) : 0;
            }
        }
    }

    /// <summary>Amplitude a cada milissegundo: um ciclo inteiro do tom.</summary>
    private static double[] Envelope(float[] samples)
        => [.. samples.Chunk(48).Where(c => c.Length == 48).Select(c => Math.Sqrt(2 * c.Average(v => (double)v * v)))];

    private sealed class Recorder : IDisposable
    {
        private readonly AudioClient _client;
        private readonly AutoResetEvent _ready = new(false);
        private readonly List<float> _samples = [];
        private readonly Thread _thread;
        // Um carimbo sozinho pode errar um bloco inteiro; o do meio, entre centenas, não.
        private readonly List<double> _starts = [];
        private volatile bool _stop;

        public Recorder(string name)
        {
            using var enumerator = new MMDeviceEnumerator();
            var endpoint = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).First(d => d.FriendlyName.Contains(name, StringComparison.OrdinalIgnoreCase));
            _client = endpoint.CreateAudioClient();
            _client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality, 500_000, 0, WaveFormat.CreateIeeeFloatWaveFormat(48_000, 1), Guid.Empty);
            _client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle());
            _thread = new Thread(Run) { IsBackground = true };
            _thread.Start();
        }

        public (double StartsAt, float[] Samples) Stop()
        {
            _stop = true;
            _ready.Set();
            _thread.Join();
            return (_starts.Order().ElementAtOrDefault(_starts.Count / 2), [.. _samples]);
        }

        public string Spread => $"{_starts.Count}, de {_starts.Min() - _starts[0]:0.0} a {_starts.Max() - _starts[0]:0.0} ms em volta do primeiro";

        public void Dispose()
        {
            Stop();
            _client.Dispose();
        }

        private unsafe void Run()
        {
            using var capture = _client.AudioCaptureClient;
            _client.Start();
            while (!_stop)
            {
                _ready.WaitOne(1000);
                while (capture.GetNextPacketSize() > 0)
                {
                    var data = capture.GetBuffer(out var frames, out var flags, out _, out var qpc);
                    if (!flags.HasFlag(AudioClientBufferFlags.TimestampError))
                    {
                        _starts.Add(SystemMonotonicClock.FromQpc100Ns(qpc) - (_samples.Count / AudioFormat.FramesPerMs));
                    }

                    _samples.AddRange(flags.HasFlag(AudioClientBufferFlags.Silent) ? new float[frames] : new ReadOnlySpan<float>((void*)data, frames).ToArray());
                    capture.ReleaseBuffer(frames);
                }
            }

            _client.Stop();
        }
    }
}
