using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Voice;

/// <summary>
/// A análise de um microfone: corta os graves de manuseio, desconta a música das caixas, abaixa o
/// ruído, decide se há voz e encontra a nota. Cada microfone tem a própria; nenhum sinal se mistura.
/// </summary>
public sealed class VoiceAnalyzer
{
    /// <summary>A voz inteira cabe aqui, e a conta cai pela metade.</summary>
    public const int SampleRate = 24_000;

    private const int Block = EchoCanceller.Block;
    private const double LowCutHertz = 75;

    // Do começo do bloco recém-chegado até o meio do trecho de onde sai a nota.
    private const double LookBackMs = (NoiseReducer.Delay + PitchDetector.Frame - PitchDetector.Center - Block) * 1000.0 / SampleRate;
    private const int NoteDelayBlocks = 4;

    private readonly Action<VoiceFrame> _frameReady;
    private readonly EchoReference.Reader? _music;
    private readonly Resampler _halve = new(AudioFormat.SampleRate, SampleRate);
    private readonly EchoCanceller _echo = new();
    private readonly NoiseReducer _noise = new(SampleRate);
    private readonly PitchDetector _pitch = new(SampleRate);
    private readonly float[] _filtered = new float[2048];
    private readonly float[] _halved = new float[1026];
    private readonly float[] _block = new float[Block];
    private readonly float[] _playing = new float[Block];
    private readonly float[] _voice = new float[PitchDetector.Frame];
    private readonly (double Snr, double Music)[] _recent = new (double, double)[NoteDelayBlocks + 1];
    private Biquad _lowCut = new(BiquadCoefficients.HighPass(AudioFormat.SampleRate, LowCutHertz, 0.54));
    private Biquad _lowCutToo = new(BiquadCoefficients.HighPass(AudioFormat.SampleRate, LowCutHertz, 1.31));
    private int _filled;
    private double _blockAtMs;
    private double _echoDelayMs;
    private uint _clipped;
    private int _blocks;
    private bool _isVoice;
    private bool _afterBreak;
    private float _gain = 1;

    /// <param name="music">O que as caixas estão tocando; nulo se não há o que descontar.</param>
    public VoiceAnalyzer(Action<VoiceFrame> frameReady, EchoReference? music = null)
    {
        _frameReady = frameReady;
        _music = music is null ? null : new EchoReference.Reader(music);
    }

    /// <summary>Atraso conhecido entre a música sair e chegar ao microfone, medido na calibração.</summary>
    public double EchoDelayMs { get; set; }

    /// <summary>Quanto da entrada era música das caixas no último bloco, de 0 a 1.</summary>
    public double MusicShare => _echo.MusicShare;

    /// <summary>Nível do ruído de fundo, em decibéis abaixo do máximo.</summary>
    public double NoiseDb => _noise.NoiseDb;

    /// <param name="samples">Um canal, a 48 kHz.</param>
    /// <param name="startsAtMs">Quando a primeira amostra foi captada.</param>
    /// <param name="afterBreak">Faltou áudio antes deste bloco.</param>
    /// <param name="isClipped">A entrada estourou neste bloco, ou o que chegou não é só a voz.</param>
    /// <param name="gain">O ganho que as amostras já trazem: quando ele muda, o que se aprendeu muda na mesma medida.</param>
    public void Process(ReadOnlySpan<float> samples, double startsAtMs, bool afterBreak = false, bool isClipped = false, float gain = 1)
    {
        if (gain != _gain)
        {
            Rescale(gain);
        }

        if (afterBreak)
        {
            Restart();
        }

        _clipped |= isClipped ? 1u : 0;
        for (var done = 0; done < samples.Length; done += _filtered.Length)
        {
            var part = samples[done..Math.Min(samples.Length, done + _filtered.Length)];
            for (var i = 0; i < part.Length; i++)
            {
                _filtered[i] = (float)_lowCutToo.Process(_lowCut.Process(part[i]));
            }

            var produced = _halve.Process(_filtered.AsSpan(0, part.Length), _halved, out var firstAt);
            for (var i = 0; i < produced; i++)
            {
                if (_filled == 0)
                {
                    _blockAtMs = startsAtMs + ((done + firstAt + (i * 2)) / AudioFormat.FramesPerMs);
                }

                _block[_filled++] = _halved[i];
                if (_filled == Block)
                {
                    _filled = 0;
                    Analyze();
                }
            }
        }
    }

    /// <summary>Recomeça depois de uma falha: o que veio antes não se emenda com o que vem agora.</summary>
    private void Restart()
    {
        _halve.Reset();
        _lowCut.Reset();
        _lowCutToo.Reset();
        _noise.Restart();
        Array.Clear(_voice);
        _filled = 0;
        _blocks = 0;
        _clipped = 0;
        _isVoice = false;
        _afterBreak = true;
    }

    private void Rescale(float gain)
    {
        if (gain > 0 && _gain > 0)
        {
            var ratio = gain / _gain;
            _echo.Rescale(ratio);
            _noise.Rescale(ratio);
            Scale(_block.AsSpan(0, _filled), ratio);
            Scale(_voice, ratio);
        }

        _gain = gain;
    }

    private static void Scale(Span<float> samples, float ratio)
    {
        foreach (ref var sample in samples)
        {
            sample *= ratio;
        }
    }

    private void Analyze()
    {
        if (_music is not null)
        {
            if (_echoDelayMs != EchoDelayMs)
            {
                // Com outro atraso, o caminho aprendido não vale mais.
                _echoDelayMs = EchoDelayMs;
                _echo.Reset();
            }

            _music.Read(_blockAtMs - _echoDelayMs, _playing);
            _echo.Process(_block, _playing, _block);
        }

        _voice.AsSpan(Block).CopyTo(_voice);
        _noise.Process(_block, _music is null ? [] : _echo.Residue, _isVoice, _voice.AsSpan(_voice.Length - Block));
        _recent.AsSpan(1).CopyTo(_recent);
        _recent[^1] = (_noise.SignalToNoiseDb, _echo.MusicShare);
        var clipped = (_clipped & 0b1_1111_1000) != 0;
        _clipped <<= 1;

        // Os primeiros blocos ainda não encheram as janelas.
        if (++_blocks <= (PitchDetector.Frame + NoiseReducer.Delay) / Block)
        {
            return;
        }

        var (snr, share) = _recent[0];
        var level = Level(_voice.AsSpan(128, 1024));
        var pitch = level > -70 ? _pitch.Detect(_voice) : default;
        var isStrong = level > -50 && snr > 6 && pitch.Clarity > 0.75;
        var isEnough = level > -58 && snr > 1 && pitch.Clarity > 0.55;
        _isVoice = isStrong || (_isVoice && isEnough);

        var flags = (_isVoice ? VoiceFlags.Voice : 0)
            | (clipped ? VoiceFlags.Clipped : 0)
            | (_afterBreak ? VoiceFlags.AfterBreak : 0)
            | (!_isVoice && share > 0.5 ? VoiceFlags.Music : 0);
        _afterBreak = false;
        _frameReady(new VoiceFrame(_blockAtMs - LookBackMs, (float)level, _isVoice ? (float)pitch.Note : 0, (float)pitch.Clarity, flags));
    }

    private static double Level(ReadOnlySpan<float> samples)
    {
        var sum = 1e-12;
        foreach (var sample in samples)
        {
            sum += sample * (double)sample;
        }

        return 10 * Math.Log10(2 * sum / samples.Length);
    }
}
