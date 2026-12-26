using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Core.Microphones;

namespace KaraokePro.Audio.Capture;

/// <summary>Como uma voz sai nas caixas.</summary>
/// <param name="Volume">Linear; zero cala.</param>
/// <param name="Effects">Quanto dela vai para o eco e o reverb, de 0 a 1.</param>
public sealed record VoiceSound(
    float Volume = 0,
    double BassDb = 0,
    double MidDb = 0,
    double TrebleDb = 0,
    NoiseReduction Noise = NoiseReduction.Off,
    float Effects = 1);

/// <summary>
/// A voz do microfone nas caixas, com o menor atraso que os dispositivos permitem: nenhum tratamento
/// espera pelo som que ainda vem. A análise recebe a voz antes daqui, então nada disto muda a nota.
/// Microfone e caixa têm relógios próprios: a voz é esticada ou encolhida imperceptivelmente para nunca
/// faltar nem acumular.
/// </summary>
public sealed class VoiceMonitor
{
    private const double MostStretch = 0.004;
    private const int Slack = AudioFormat.SampleRate / 200;
    private const int TooMuch = AudioFormat.SampleRate / 20;
    private const float Inaudible = 1e-4f;

    // Um fio de som muito abaixo do que se ouve. Num microfone mudo, os filtros ficariam com restos
    // minúsculos, e o processador faz essas contas dezenas de vezes mais devagar.
    private const double Whisper = 1e-9;

    private const double BassHertz = 200;
    private const double MidHertz = 1500;
    private const double TrebleHertz = 5000;

    private readonly SampleRing _ring = new(AudioFormat.SampleRate / 2);
    private readonly Resampler _stretch = new(AudioFormat.SampleRate, AudioFormat.SampleRate, sideLobes: 6);
    private readonly float[] _treated = new float[BlockQueue.BlockSize];
    private readonly float[] _stretched;
    private readonly float[] _block = new float[1024];
    private readonly NoiseGate _gate = new();
    private readonly ToneBand _bass = ToneBand.LowShelf(BassHertz, channels: 1);
    private readonly ToneBand _mid = ToneBand.Peak(MidHertz, 0.7, channels: 1);
    private readonly ToneBand _treble = ToneBand.HighShelf(TrebleHertz, channels: 1);
    private readonly Leveler _leveler = new();
    private Biquad _lowCut = new(BiquadCoefficients.HighPass(AudioFormat.SampleRate, 80));
    private volatile VoiceSound _sound = new();
    private float _applied;
    private float _effects;
    private bool _isFlowing;
    private int _largestIn = AudioFormat.SampleRate / 100;
    private double _fill = double.NaN;

    /// <param name="music">O que as caixas tocam, para uma nota dela não ser confundida com microfonia.</param>
    public VoiceMonitor(EchoReference? music = null)
    {
        _stretched = new float[_stretch.MaxOutput(BlockQueue.BlockSize) + 4];
        Howl = new HowlGuard(music);
    }

    /// <summary>O que apita quando esta voz sai alta demais nas caixas.</summary>
    public HowlGuard Howl { get; }

    public VoiceSound Sound
    {
        get => _sound;
        set
        {
            if (value.Volume != _sound.Volume)
            {
                Howl.Forgive();
            }

            _sound = value;
            _gate.DepthDb = value.Noise switch { NoiseReduction.Light => 10, NoiseReduction.Strong => 24, _ => 0 };
            (_bass.GainDb, _mid.GainDb, _treble.GainDb) = (value.BassDb, value.MidDb, value.TrebleDb);
        }
    }

    /// <summary>Quanto a voz espera entre a captura e a saída, sem contar os dispositivos.</summary>
    public double WaitMs => double.IsNaN(Volatile.Read(ref _fill)) ? 0 : _fill / AudioFormat.FramesPerMs;

    /// <summary>Linha da captura: um pedaço de até <see cref="BlockQueue.BlockSize"/> amostras.</summary>
    /// <param name="startsAtMs">Quando a primeira amostra foi captada.</param>
    /// <param name="deviceBlock">Tamanho do bloco do dispositivo, de que este pedaço faz parte.</param>
    public void Push(ReadOnlySpan<float> samples, double startsAtMs, int deviceBlock)
    {
        _largestIn = Math.Max(deviceBlock, _largestIn - 1);
        if (_sound.Volume == 0 && Volatile.Read(ref _applied) < Inaudible)
        {
            // Ninguém ouve esta voz nas caixas: não há o que tratar.
            return;
        }

        var treated = _treated.AsSpan(0, samples.Length);
        for (var i = 0; i < samples.Length; i++)
        {
            treated[i] = (float)_lowCut.Process(samples[i] + ((i & 1) == 0 ? Whisper : -Whisper));
        }

        // O apito é procurado antes de tudo, na voz como ela chega.
        Howl.Process(treated, startsAtMs);
        _gate.Process(treated);
        _bass.Process(treated);
        _mid.Process(treated);
        _treble.Process(treated);
        _leveler.Process(treated);

        var fill = Volatile.Read(ref _fill);
        _stretch.Step = double.IsNaN(fill) ? 1 : 1 + Math.Clamp((fill - Target(0)) / AudioFormat.SampleRate, -MostStretch, MostStretch);
        var count = _stretch.Process(treated, _stretched, out _);
        _ring.Write(_stretched.AsSpan(0, count));
    }

    /// <summary>Linha da saída: soma a voz a <paramref name="voices"/> e a parte que ganha efeitos a <paramref name="sent"/>.</summary>
    public void Mix(Span<float> voices, Span<float> sent)
    {
        if (!_isFlowing)
        {
            // Espera juntar o bastante: começar antes seria falhar em seguida.
            if (_ring.Available < Target(voices.Length))
            {
                return;
            }

            _isFlowing = true;
            Volatile.Write(ref _applied, 0);
            Skip(_ring.Available - Target(voices.Length));
            Volatile.Write(ref _fill, double.NaN);
        }

        var sound = _sound;
        for (var done = 0; done < voices.Length;)
        {
            var got = _ring.Read(_block.AsSpan(0, Math.Min(_block.Length, voices.Length - done)));
            if (got == 0)
            {
                // O microfone parou de mandar: silêncio até ele voltar com folga.
                _isFlowing = false;
                Volatile.Write(ref _applied, 0);
                return;
            }

            var applied = _applied;
            for (var i = 0; i < got; i++)
            {
                applied += (sound.Volume - applied) * 0.002f;
                _effects += (sound.Effects - _effects) * 0.002f;
                var sample = _block[i] * applied;
                voices[done + i] += sample;
                sent[done + i] += sample * _effects;
            }

            Volatile.Write(ref _applied, applied);
            done += got;
        }

        var left = _ring.Available;
        if (left > Target(0) + TooMuch)
        {
            Skip(left - Target(0));
            left = Target(0);
        }

        Volatile.Write(ref _fill, double.IsNaN(_fill) ? left : _fill + ((left - _fill) * 0.05));
    }

    /// <summary>Amostras guardadas para nunca faltar: um bloco inteiro do microfone, mais uma folga.</summary>
    private int Target(int renderFrames) => Volatile.Read(ref _largestIn) + Slack + renderFrames;

    private void Skip(int samples)
    {
        while (samples > 0 && _ring.Read(_block.AsSpan(0, Math.Min(_block.Length, samples))) is > 0 and var got)
        {
            samples -= got;
        }
    }
}
