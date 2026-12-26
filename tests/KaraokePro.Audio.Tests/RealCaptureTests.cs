using System.Diagnostics.CodeAnalysis;
using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Core.Time;
using KaraokePro.Tests;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;

namespace KaraokePro.Audio.Tests;

[Trait("Category", RealSound.Category)]
[Collection(RealSound.Cable)]
[SuppressMessage("Interoperability", "CA1416", Justification = "Só roda no Windows; veja RealSound.")]
public sealed class RealCaptureTests(ITestOutputHelper log)
{
    private static readonly SystemMonotonicClock Clock = SystemMonotonicClock.Instance;

    [RealSoundTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Voz_que_sai_na_caixa_entra_pelo_microfone_e_cada_nota_e_reconhecida(bool exclusive)
    {
        using var backend = new WasapiBackend(Clock, NullLogger<WasapiBackend>.Instance);
        var speaker = backend.Devices(AudioDirection.Output).First(d => d.Name.Contains(RealSound.Output!, StringComparison.OrdinalIgnoreCase));
        var input = backend.Devices(AudioDirection.Input).First(d => d.Name.Contains(RealSound.Input!, StringComparison.OrdinalIgnoreCase));
        using var output = new AudioOutput(backend, new OutputChoice(speaker.Id), NullLogger<AudioOutput>.Instance);
        using var bank = new MicrophoneBank(backend, Clock, null, NullLogger<MicrophoneBank>.Instance);
        var frames = new List<VoiceFrame>();
        bank.Arrange([new MicrophoneSetup("m1", input.Id, input.Name, Exclusive: exclusive)]);
        var microphone = bank["m1"]!;
        microphone.FrameReady += frame =>
        {
            lock (frames)
            {
                frames.Add(frame);
            }
        };
        using var hold = bank.Hold();
        await UntilAsync(() => output.Status.Device is not null && Status()?.State == MicrophoneState.Listening, () => $"{output.Status} {Status()}");
        log.WriteLine($"{Status()}");

        var delay = await LatencyProbe.MeasureAsync(output, microphone, (ms, token) => Task.Delay((int)ms, token));
        log.WriteLine($"{delay}");
        Assert.Null(delay.Problem);
        Assert.InRange(delay.DelayMs!.Value, -10, 200);
        Assert.InRange(delay.SpreadMs, 0, 4);

        // Uma linha com notas graves, agudas, ligadas e com pausas.
        var voice = SungVoice.Scale(Clock.NowMs + 400, 350, 60, 45, 52, 57, 60, 64, 69, 72, 67);
        var singer = new Singer(voice);
        output.Attach(singer);
        await Task.Delay((int)(voice.Notes[^1].EndMs - Clock.NowMs + 600));
        output.Detach(singer);

        List<VoiceFrame> heard;
        lock (frames)
        {
            heard = [.. frames];
        }

        // A voz soa no passo da placa, e as virtuais às vezes andam bem fora do passo do computador.
        var pace = (heard[^1].TimeMs - heard[0].TimeMs) / ((heard.Count - 1) * EchoCanceller.Block * 1000.0 / VoiceAnalyzer.SampleRate);
        var begins = voice.Notes[0].StartMs;
        var sung = heard.Select(f => (Frame: f, Wanted: voice.NoteAt(begins + ((f.TimeMs - delay.DelayMs.Value - begins) / pace), 60))).Where(p => p.Wanted is not null).ToList();
        var errors = sung.Where(p => p.Frame.HasNote).Select(p => 100 * Math.Abs(p.Frame.Note - p.Wanted!.Value)).Order().ToList();
        log.WriteLine($"placa {1e6 * (pace - 1):+0;-0} partes por milhão fora do relógio; {sung.Count} quadros cantados, {errors.Count} com nota; erro do meio {errors.ElementAtOrDefault(errors.Count / 2):0.0} centésimos; carga {microphone.Load:P1}; falhas {microphone.Breaks}; perdidos {microphone.DroppedBlocks}");
        Assert.InRange(sung.Count, 150, 400);
        Assert.InRange(errors.Count(e => e < 30) / (double)sung.Count, 0.95, 1);
        Assert.InRange(errors[errors.Count / 2], 0, 6);
        Assert.Equal(0, microphone.DroppedBlocks);

        // Nulo por um instante: quem cuida dos microfones ainda não olhou para este.
        MicrophoneStatus? Status() => bank.Statuses.GetValueOrDefault("m1");
    }

    [RealAsioFact]
    public async Task Driver_ASIO_toca_e_ouve_na_mesma_sessao()
    {
        using var backend = new AsioBackend(Clock, NullLogger<AsioBackend>.Instance);
        var speaker = Assert.Single(backend.Devices(AudioDirection.Output), d => d.Name.Contains(RealSound.Asio!, StringComparison.OrdinalIgnoreCase));
        var input = Assert.Single(backend.Devices(AudioDirection.Input), d => d.Name == speaker.Name);
        Assert.True(AsioBackend.Owns(input.Id));

        // Abrir e fechar mais de uma vez: o driver precisa ser devolvido inteiro.
        for (var round = 0; round < 2; round++)
        {
            var heard = new List<float>();
            AudioDeviceException? failure = null;
            var phase = 0L;
            using (var listening = backend.OpenInput(new InputRequest(input.Id), Capture, error => failure = error))
            using (var playing = backend.OpenOutput(new OutputRequest(speaker.Id), Render, error => failure = error))
            {
                log.WriteLine($"Entrada {listening.Device}, {listening.LatencyMs:0.0} ms; saída {playing.Device}, {playing.LatencyMs:0.0} ms");
                Assert.InRange(listening.Device.Channels, 1, 64);
                Assert.InRange(listening.Device.SampleRate, 8000, 384_000);
                await Task.Delay(2500);
            }

            Assert.Null(failure);
            float[] recorded;
            lock (heard)
            {
                recorded = [.. heard];
            }

            var middle = recorded.AsSpan(recorded.Length / 2, 24_000);
            log.WriteLine($"{recorded.Length} amostras; força {Signal.Rms(middle):0.000}; {Signal.Frequency(middle):0.0} Hz");
            Assert.InRange(recorded.Length, 80_000, 150_000);
            Assert.InRange(Signal.Rms(middle), 0.1, 0.4);
            Assert.Equal(1000, Signal.Frequency(middle), 5.0);

            void Capture(ReadOnlySpan<float> interleaved, int channels, double capturedAtMs, bool afterBreak)
            {
                lock (heard)
                {
                    for (var i = 0; i < interleaved.Length; i += channels)
                    {
                        heard.Add(interleaved[i]);
                    }
                }
            }

            void Render(Span<float> stereo, double playsAtMs)
            {
                for (var i = 0; i < stereo.Length; i += 2)
                {
                    stereo[i] = stereo[i + 1] = (float)(0.3 * Math.Sin(Math.Tau * 1000 * phase++ / AudioFormat.SampleRate));
                }
            }
        }
    }

    private static async Task UntilAsync(Func<bool> condition, Func<string> state)
    {
        for (var i = 0; i < 150 && !condition(); i++)
        {
            await Task.Delay(100);
        }

        Assert.True(condition(), state());
    }

    /// <summary>
    /// Toca uma voz pronta, na hora marcada e sem emendas, como o programa toca as músicas. Acertar a hora a cada
    /// bloco mudaria a altura da voz numa placa que anda fora do passo do computador.
    /// </summary>
    private sealed class Singer(SungVoice voice) : IMixerInput
    {
        private readonly float[] _samples = VoiceTests.Block(voice.At, voice.Notes[0].StartMs, (int)(voice.Notes[^1].EndMs - voice.Notes[0].StartMs));

        private int? _next;

        public void Mix(Span<float> stereo, double playsAtMs)
        {
            var first = _next ?? (int)Math.Round((playsAtMs - voice.Notes[0].StartMs) * AudioFormat.FramesPerMs);
            _next = first + (stereo.Length / 2);
            for (var i = 0; i < stereo.Length / 2; i++)
            {
                if (first + i >= 0 && first + i < _samples.Length)
                {
                    stereo[i * 2] += _samples[first + i];
                    stereo[(i * 2) + 1] += _samples[first + i];
                }
            }
        }
    }
}
