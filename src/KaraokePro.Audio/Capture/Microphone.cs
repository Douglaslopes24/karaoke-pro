using System.Diagnostics;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Core.Time;
using Microsoft.Extensions.Logging;

namespace KaraokePro.Audio.Capture;

/// <summary>O que o medidor mostra. Níveis em decibéis abaixo do máximo, já com o ganho.</summary>
/// <param name="PeakDb">Maior pico desde a leitura anterior.</param>
/// <param name="IsClipped">A entrada estourou desde a leitura anterior.</param>
/// <param name="IsMute">Só chega silêncio absoluto: botão de mudo, cabo solto ou microfone bloqueado no Windows.</param>
/// <param name="Voice">O último quadro da análise; nulo se não há um recente.</param>
/// <param name="Note">A nota que está sendo sustentada, com a firmeza dela.</param>
public readonly record struct MicrophoneReading(double PeakDb, double LevelDb, double NoiseDb, bool IsClipped, bool IsMute, VoiceFrame? Voice, SungNote? Note);

/// <summary>Um canal de entrada: ganho, medidores, retorno nas caixas e análise própria.</summary>
/// <remarks>
/// A linha da captura só mede, copia e segue; a análise corre em outra. Se ela se atrasar, perde-se
/// análise, nunca música nem captura.
/// </remarks>
public sealed class Microphone : IDisposable
{
    // Dez segundos de som: o computador pode engasgar por um tempo, que a análise alcança depois sem perder nada.
    private const int QueueBlocks = 1024;
    private const float FullScale = 0.997f;
    private const double GapMs = 20;
    private const double MuteAfterMs = 4000;
    private const double VoiceFreshMs = 400;

    private readonly IMonotonicClock _clock;
    private readonly EchoReference? _music;
    private readonly ILogger _log;
    private readonly BlockQueue _queue = new(QueueBlocks);
    private readonly AutoResetEvent _due = new(false);
    private readonly Lock _hearing = new();
    private readonly NoteTracker _notes = new();
    private readonly float[] _block = new float[BlockQueue.BlockSize];
    private readonly Thread _thread;
    private VoiceAnalyzer _analyzer;
    private volatile bool _stop;
    private volatile float _gain = 1;
    private volatile RawListener? _listener;
    private volatile Latest? _latest;
    private float _peak;
    private float _power;
    private int _clipped;
    private double _expectedMs = double.NaN;
    private double _lastSoundMs;
    private double _analyzedUntilMs = double.NegativeInfinity;
    private double _echoDelayMs;
    private double _load;
    private long _droppedBlocks;
    private long _breaks;
    private long _failures;

    /// <param name="music">O que as caixas tocam, para descontar; nulo se nada deve ser descontado.</param>
    public Microphone(string id, IMonotonicClock clock, EchoReference? music, ILogger log)
    {
        Id = id;
        _clock = clock;
        _music = music;
        _log = log;
        _lastSoundMs = clock.NowMs;
        _analyzer = new VoiceAnalyzer(Publish, music);
        Monitor = new VoiceMonitor(music);
        _thread = new Thread(Analyze) { Name = "Análise da voz", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>O som como chega, já com o ganho, para quem precisa medir a própria onda. Chamado na linha da análise.</summary>
    public delegate void RawListener(ReadOnlySpan<float> samples, double startsAtMs, bool afterBreak);

    /// <summary>Um quadro da voz ficou pronto. Chamado na linha da análise deste microfone.</summary>
    public event Action<VoiceFrame>? FrameReady;

    public string Id { get; }

    /// <summary>A voz nas caixas; precisa entrar num <see cref="VoiceBus"/>.</summary>
    public VoiceMonitor Monitor { get; }

    /// <summary>Amplificação linear, antes de tudo.</summary>
    public float Gain
    {
        get => _gain;
        set => _gain = Math.Clamp(value, 0, 64);
    }

    /// <summary>Atraso da música até este microfone, medido na calibração.</summary>
    public double EchoDelayMs
    {
        get => Volatile.Read(ref _echoDelayMs);
        set => Volatile.Write(ref _echoDelayMs, value);
    }

    /// <summary>Até que instante a voz já foi analisada.</summary>
    public double AnalyzedUntilMs => Volatile.Read(ref _analyzedUntilMs);

    /// <summary>Parte do tempo de um núcleo que a análise usa; perto de 1, ela não acompanha.</summary>
    public double Load => Volatile.Read(ref _load);

    /// <summary>Blocos captados que ainda esperam a análise.</summary>
    public int WaitingBlocks => _queue.Count;

    /// <summary>Blocos de áudio que a análise perdeu por atraso.</summary>
    public long DroppedBlocks => Interlocked.Read(ref _droppedBlocks);

    /// <summary>Vezes em que faltou áudio do dispositivo.</summary>
    public long Breaks => Interlocked.Read(ref _breaks);

    public MicrophoneReading Read()
    {
        var latest = _latest is { } l && _clock.NowMs - l.Frame.TimeMs < VoiceFreshMs ? l : null;
        return new MicrophoneReading(
            Decibels(Interlocked.Exchange(ref _peak, 0)),
            Decibels(Math.Sqrt(2 * Volatile.Read(ref _power))),
            Volatile.Read(ref _analyzer).NoiseDb,
            Interlocked.Exchange(ref _clipped, 0) != 0,
            _clock.NowMs - Volatile.Read(ref _lastSoundMs) > MuteAfterMs,
            latest?.Frame,
            latest?.Note);
    }

    /// <summary>Ouve a onda deste microfone até o objeto devolvido ser descartado. Um ouvinte por vez.</summary>
    public IDisposable Listen(RawListener listener)
    {
        if (Interlocked.CompareExchange(ref _listener, listener, null) is not null)
        {
            throw new InvalidOperationException("Este microfone já está sendo medido.");
        }

        return new Listening(this);
    }

    public void Dispose()
    {
        // O sinal não é descartado: a captura ainda pode estar entregando um último bloco.
        _stop = true;
        _due.Set();
        _thread.Join();
    }

    /// <summary>O dispositivo abriu de novo: começa a contar o silêncio e a falha a partir de agora.</summary>
    internal void Reopen()
    {
        Volatile.Write(ref _expectedMs, double.NaN);
        Volatile.Write(ref _lastSoundMs, _clock.NowMs);
    }

    /// <summary>Linha da captura: um canal dentre os do dispositivo.</summary>
    internal void Hear(ReadOnlySpan<float> interleaved, int channels, int channel, double capturedAtMs, bool afterBreak)
    {
        var frames = interleaved.Length / channels;

        // Ao trocar de dispositivo, o antigo pode ainda estar entregando: um dos dois perde a vez, ninguém espera.
        if (frames == 0 || !_hearing.TryEnter())
        {
            return;
        }

        try
        {
            Take(interleaved, channels, channel, capturedAtMs, afterBreak, frames);
        }
        finally
        {
            _hearing.Exit();
        }

        _due.Set();
    }

    private void Take(ReadOnlySpan<float> interleaved, int channels, int channel, double capturedAtMs, bool afterBreak, int frames)
    {
        // Nem todo driver avisa que perdeu áudio; um salto no tempo diz o mesmo.
        var isFirst = double.IsNaN(_expectedMs);
        afterBreak |= isFirst || Math.Abs(capturedAtMs - _expectedMs) > GapMs;
        _expectedMs = capturedAtMs + (frames / AudioFormat.FramesPerMs);
        if (afterBreak && !isFirst)
        {
            Interlocked.Increment(ref _breaks);
        }

        for (var done = 0; done < frames; done += BlockQueue.BlockSize)
        {
            var part = _block.AsSpan(0, Math.Min(BlockQueue.BlockSize, frames - done));
            var gain = _gain;
            var isClipped = Measure(interleaved, channels, channel, done, part, capturedAtMs, gain);
            var partAtMs = capturedAtMs + (done / AudioFormat.FramesPerMs);
            Monitor.Push(part, partAtMs, frames);
            if (!_queue.Write(part, partAtMs, afterBreak && done == 0, isClipped || Monitor.Howl.IsHowling, gain))
            {
                Interlocked.Increment(ref _droppedBlocks);
            }
        }
    }

    private bool Measure(ReadOnlySpan<float> interleaved, int channels, int channel, int first, Span<float> part, double capturedAtMs, float gain)
    {
        var (peak, sum, loud) = (0f, 0f, 0);
        for (var i = 0; i < part.Length; i++)
        {
            var raw = AudioFormat.Sane(interleaved[((first + i) * channels) + channel]);
            var size = Math.Abs(raw);
            peak = Math.Max(peak, size);

            // Duas amostras no limite já são o topo achatado de uma onda.
            loud += size >= FullScale ? 1 : 0;
            sum += raw * raw;
            part[i] = raw * gain;
        }

        if (peak > 0)
        {
            Volatile.Write(ref _lastSoundMs, capturedAtMs);
        }

        if (peak * gain > Volatile.Read(ref _peak))
        {
            Volatile.Write(ref _peak, peak * gain);
        }

        var power = sum * gain * gain / part.Length;
        var weight = 1 - MathF.Exp(-part.Length / (AudioFormat.SampleRate * 0.125f));
        Volatile.Write(ref _power, _power + ((power - _power) * weight));
        if (loud < 2)
        {
            return false;
        }

        Volatile.Write(ref _clipped, 1);
        return true;
    }

    private void Analyze()
    {
        while (!_stop)
        {
            _due.WaitOne();
            while (!_stop && _queue.Peek() is { } slot)
            {
                var started = Stopwatch.GetTimestamp();
                try
                {
                    _analyzer.EchoDelayMs = EchoDelayMs;
                    _listener?.Invoke(slot.Samples.AsSpan(0, slot.Length), slot.AtMs, slot.AfterBreak);
                    _analyzer.Process(slot.Samples.AsSpan(0, slot.Length), slot.AtMs, slot.AfterBreak, slot.IsClipped, slot.Gain);
                }
                catch (Exception error)
                {
                    // Uma falha aqui não pode derrubar o karaokê: recomeça do próximo bloco.
                    if (_failures++ % 100 == 0)
                    {
                        _log.LogError(error, "A análise do microfone {Id} falhou e recomeçou", Id);
                    }

                    Volatile.Write(ref _analyzer, new VoiceAnalyzer(Publish, _music));
                }

                Volatile.Write(ref _analyzedUntilMs, slot.AtMs + (slot.Length / AudioFormat.FramesPerMs));
                var spent = Stopwatch.GetElapsedTime(started).TotalMilliseconds * AudioFormat.FramesPerMs / Math.Max(1, slot.Length);
                Volatile.Write(ref _load, _load + ((spent - _load) * 0.02));
                _queue.Release();
            }
        }
    }

    private void Publish(VoiceFrame frame)
    {
        _notes.Add(frame);
        _latest = new Latest(frame, _notes.Current);
        FrameReady?.Invoke(frame);
    }

    private static double Decibels(double level) => Math.Max(-100, 20 * Math.Log10(level + 1e-9));

    private sealed record Latest(VoiceFrame Frame, SungNote? Note);

    private sealed class Listening(Microphone owner) : IDisposable
    {
        public void Dispose() => owner._listener = null;
    }
}
