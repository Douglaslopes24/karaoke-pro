using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Dsp;

/// <summary>
/// O eco clássico do karaokê: a voz volta, volta de novo e vai sumindo. Cada repetição perde um pouco
/// de grave e de agudo, então elas ficam atrás da voz em vez de brigar com ela.
/// </summary>
public sealed class Echo
{
    public const double LongestMs = 800;

    private const double LowCutHertz = 180;
    private const double HighCutHertz = 3800;
    private const int FadeFrames = AudioFormat.SampleRate * 60 / 1000;
    private const float Glide = 0.0008f;
    private const float Inaudible = 1e-5f;

    private readonly float[] _line = new float[1 << 16];
    private Biquad _lowCut = new(BiquadCoefficients.HighPass(AudioFormat.SampleRate, LowCutHertz, 0.5));
    private Biquad _highCut = new(BiquadCoefficients.LowPass(AudioFormat.SampleRate, HighCutHertz, 0.5));
    private int _write;
    private int _delay;
    private int _nextDelay;
    private int _fading;
    private bool _isRunning;
    private float _level;
    private float _repeats;
    private double _wantedMs = 240;
    private float _wantedLevel;
    private float _wantedRepeats;

    /// <param name="ms">Tempo entre uma repetição e a seguinte.</param>
    /// <param name="level">Força da primeira repetição, linear.</param>
    /// <param name="repeats">Quanto sobra de uma repetição para a seguinte, de 0 a 1.</param>
    public void Set(double ms, float level, float repeats)
    {
        Volatile.Write(ref _wantedMs, Math.Clamp(ms, 20, LongestMs));
        Volatile.Write(ref _wantedLevel, level);
        Volatile.Write(ref _wantedRepeats, Math.Clamp(repeats, 0, 0.9f));
    }

    /// <summary>Linha do áudio: soma as repetições de <paramref name="input"/> a <paramref name="output"/>. Com nível zero não custa nada.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output)
    {
        var mask = _line.Length - 1;
        var (level, repeats) = (Volatile.Read(ref _wantedLevel), Volatile.Read(ref _wantedRepeats));
        if (level == 0 && _level < Inaudible)
        {
            if (_isRunning)
            {
                Clear();
                (_isRunning, _level) = (false, 0);
            }

            return;
        }

        _isRunning = true;
        var delay = (int)(Volatile.Read(ref _wantedMs) * AudioFormat.FramesPerMs);
        _delay = _delay == 0 ? delay : _delay;
        for (var i = 0; i < input.Length; i++)
        {
            if (_fading == 0 && _delay != delay)
            {
                (_nextDelay, _fading) = (delay, FadeFrames);
            }

            var heard = _line[(_write - _delay) & mask];
            if (_fading > 0)
            {
                // Outro tempo entra por cima do anterior: deslizar entre os dois desafinaria as repetições.
                var next = _line[(_write - _nextDelay) & mask];
                heard += (next - heard) * (1 - (_fading / (float)FadeFrames));
                if (--_fading == 0)
                {
                    _delay = _nextDelay;
                }
            }

            _level += (level - _level) * Glide;
            _repeats += (repeats - _repeats) * Glide;
            var farther = (float)_highCut.Process(_lowCut.Process(heard));
            _line[_write & mask] = input[i] + (farther * _repeats);
            _write++;
            output[i] += farther * _level;
        }
    }

    private void Clear()
    {
        Array.Clear(_line);
        _lowCut.Reset();
        _highCut.Reset();
    }
}
