using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Devices;

/// <summary>Leva a captação de um dispositivo, na frequência que ele tiver, para 48 kHz, com o instante de cada bloco.</summary>
internal sealed class InputConverter
{
    private const int Part = 1024;

    private readonly CaptureCallback _capture;
    private readonly int _channels;
    private readonly double _framesPerMs;
    private readonly StreamTimeline _timeline;
    private readonly Resampler[] _resamplers = [];
    private readonly float[] _single = new float[Part];
    private readonly float[] _converted = [];
    private readonly float[] _interleaved = [];

    public InputConverter(int sampleRate, int channels, CaptureCallback capture)
    {
        _capture = capture;
        _channels = channels;
        _framesPerMs = sampleRate / 1000.0;
        _timeline = new StreamTimeline(sampleRate);
        if (sampleRate != AudioFormat.SampleRate)
        {
            _resamplers = [.. Enumerable.Range(0, channels).Select(_ => new Resampler(sampleRate, AudioFormat.SampleRate))];
            _converted = new float[_resamplers[0].MaxOutput(Part)];
            _interleaved = new float[_converted.Length * channels];
        }
    }

    /// <param name="measuredMs">Quando o primeiro quadro entrou, segundo o driver.</param>
    public void Push(ReadOnlySpan<float> interleaved, double measuredMs, bool afterBreak)
    {
        if (afterBreak)
        {
            _timeline.Reset();
            Array.ForEach(_resamplers, r => r.Reset());
        }

        var frames = interleaved.Length / _channels;
        var startsAtMs = _timeline.Next(measuredMs, frames);
        if (_resamplers.Length == 0)
        {
            _capture(interleaved, _channels, startsAtMs, afterBreak);
            return;
        }

        for (var done = 0; done < frames; done += Part)
        {
            var part = interleaved.Slice(done * _channels, Math.Min(Part, frames - done) * _channels);
            var (produced, firstAt) = (0, 0.0);
            for (var channel = 0; channel < _channels; channel++)
            {
                for (var i = 0; i < part.Length / _channels; i++)
                {
                    _single[i] = part[(i * _channels) + channel];
                }

                produced = _resamplers[channel].Process(_single.AsSpan(0, part.Length / _channels), _converted, out firstAt);
                for (var i = 0; i < produced; i++)
                {
                    _interleaved[(i * _channels) + channel] = _converted[i];
                }
            }

            _capture(_interleaved.AsSpan(0, produced * _channels), _channels, startsAtMs + ((done + firstAt) / _framesPerMs), afterBreak && done == 0);
        }
    }
}

/// <summary>Alimenta um dispositivo que não corre a 48 kHz.</summary>
internal sealed class OutputConverter
{
    private const int Part = 240;

    private readonly RenderCallback _render;
    private readonly Resampler[] _resamplers;
    private readonly double _framesPerMs;
    private readonly float[] _part = new float[Part * 2];
    private readonly float[] _single = new float[Part];
    private readonly float[] _converted;
    private readonly float[] _ready;
    private double _lead;
    private int _waiting;

    public OutputConverter(int sampleRate, RenderCallback render)
    {
        _render = render;
        _framesPerMs = sampleRate / 1000.0;
        _resamplers = [new Resampler(AudioFormat.SampleRate, sampleRate), new Resampler(AudioFormat.SampleRate, sampleRate)];
        _converted = new float[_resamplers[0].MaxOutput(Part)];
        _ready = new float[_converted.Length * 2];
    }

    /// <param name="playsAtMs">Quando o primeiro quadro sairá, na frequência do dispositivo.</param>
    public void Fill(Span<float> stereo, double playsAtMs)
    {
        for (var done = 0; done < stereo.Length / 2;)
        {
            if (_waiting == 0)
            {
                // O filtro segura um pouco do que recebe: o que se pede agora soa depois disso.
                _render(_part, playsAtMs + (done / _framesPerMs) + _lead);
                Convert();
                continue;
            }

            var count = Math.Min(_waiting, (stereo.Length / 2) - done);
            _ready.AsSpan(0, count * 2).CopyTo(stereo[(done * 2)..]);
            _ready.AsSpan(count * 2, (_waiting - count) * 2).CopyTo(_ready);
            _waiting -= count;
            done += count;
        }
    }

    private void Convert()
    {
        for (var channel = 0; channel < 2; channel++)
        {
            for (var i = 0; i < Part; i++)
            {
                _single[i] = _part[(i * 2) + channel];
            }

            _waiting = _resamplers[channel].Process(_single, _converted, out var firstAt);
            _lead = -firstAt / AudioFormat.FramesPerMs;
            for (var i = 0; i < _waiting; i++)
            {
                _ready[(i * 2) + channel] = _converted[i];
            }
        }
    }
}
