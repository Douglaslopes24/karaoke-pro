using System.Collections.Concurrent;
using KaraokePro.Audio.Devices;
using KaraokePro.Core.Time;

namespace KaraokePro.Audio.Playback;

/// <summary>Uma etapa da saída: soma o próprio som ao bloco, ou trata o que as anteriores já puseram nele.</summary>
public interface IMixerInput
{
    /// <summary>Corre na linha do áudio: não espera, não aloca, não trava.</summary>
    void Mix(Span<float> stereo, double playsAtMs);
}

/// <summary>
/// Toca uma música de cada vez. Decodifica com antecedência em outra linha de execução; quem
/// alimenta a placa só copia o que já está pronto. A posição vem dos quadros que de fato soaram,
/// então letra, vídeo e pontuação seguem o som mesmo que o computador engasgue.
/// </summary>
public sealed class SongPlayer(IMonotonicClock clock) : IMixerInput, IDisposable
{
    private const int FadeFrames = AudioFormat.SampleRate * 12 / 1000;
    private const int ReadyFrames = AudioFormat.SampleRate / 4;

    // Cinco segundos e meio: dá tempo de um disco parado voltar a girar.
    private const int BufferSamples = 1 << 19;

    private readonly PositionTrack _track = new();
    private readonly ConcurrentQueue<Feed> _retired = new();
    private readonly Lock _control = new();
    private ISongSound? _sound;
    private Feed? _active;
    private Feed? _incoming;
    private volatile bool _play;
    private volatile float _gain = 1;
    private float _fade;
    private float _appliedGain = 1;
    private double _endedAtMs = double.NaN;
    private long _underruns;

    internal RingPool Rings { get; } = new(BufferSamples, mostSpare: 2);

    /// <summary>Quantas vezes faltou áudio decodificado na hora de tocar.</summary>
    public long Underruns => Interlocked.Read(ref _underruns);

    public bool IsLoaded => _sound is not null;

    public bool IsPlaying => _play;

    /// <summary>Volume linear; muda sem estalos.</summary>
    public float Gain
    {
        get => _gain;
        set => _gain = Math.Clamp(value, 0, 4);
    }

    /// <summary>A última amostra da música já saiu na caixa.</summary>
    public bool HasEnded => Volatile.Read(ref _incoming) is null && Volatile.Read(ref _endedAtMs) is var end && !double.IsNaN(end) && clock.NowMs >= end;

    /// <summary>Por que a decodificação parou no meio, se parou.</summary>
    public Exception? Error => (Volatile.Read(ref _incoming) ?? Volatile.Read(ref _active))?.Error;

    /// <summary>Prepara a música parada no ponto pedido. Só volta quando há áudio pronto para começar.</summary>
    /// <exception cref="SongSoundException">A música não abre.</exception>
    public Task LoadAsync(ISongSound sound, double startMs = 0, CancellationToken cancellation = default)
    {
        lock (_control)
        {
            _play = false;
            _sound = sound;
        }

        return CueAsync(sound, startMs, isNewSong: true, cancellation);
    }

    /// <summary>Vai para outro ponto. O som atual continua até o novo trecho estar pronto.</summary>
    public Task SeekAsync(double positionMs, CancellationToken cancellation = default)
        => _sound is { } sound ? CueAsync(sound, Math.Max(0, positionMs), isNewSong: false, cancellation) : Task.CompletedTask;

    public void Play() => _play = _sound is not null;

    public void Pause() => _play = false;

    public void Unload()
    {
        lock (_control)
        {
            _play = false;
            _sound = null;
            Retire(Interlocked.Exchange(ref _incoming, Feed.Silence()));
        }

        _ = CleanSoonAsync();
    }

    /// <summary>O ponto da música que o ouvinte escuta neste instante, ou escutava num instante recente.</summary>
    public SongPosition PositionAt(double timeMs)
    {
        if (Volatile.Read(ref _incoming) is { } incoming)
        {
            return new SongPosition(incoming.StartMs, false);
        }

        return _track.At(timeMs) ?? new SongPosition(Volatile.Read(ref _active)?.StartMs ?? 0, false);
    }

    /// <summary>O caminho percorrido até aqui, para quem ainda tem voz por conferir depois que outra música entrar.</summary>
    public PositionTrack History() => _track.Copy();

    public void Mix(Span<float> stereo, double playsAtMs)
    {
        if (Volatile.Read(ref _incoming) is { } next && (_active is null || _fade <= 0))
        {
            // Primeiro a posição nova, depois a troca: quem consulta nunca vê o ponto da música anterior.
            Volatile.Write(ref _endedAtMs, double.NaN);
            if (next.IsNewSong)
            {
                _track.Restart(next.StartMs);
            }
            else
            {
                _track.Add(playsAtMs, next.StartMs, 0);
            }

            if (Interlocked.CompareExchange(ref _incoming, null, next) == next)
            {
                Retire(_active);
                Volatile.Write(ref _active, next);
                _fade = 0;
            }
        }

        if (_active is not { } feed)
        {
            return;
        }

        var isWanted = _play && Volatile.Read(ref _incoming) is null;
        if (!isWanted && _fade <= 0)
        {
            return;
        }

        var frames = stereo.Length / 2;
        Span<float> block = stackalloc float[Math.Min(stereo.Length, 4096)];
        for (var done = 0; done < frames;)
        {
            var count = Math.Min(block.Length / 2, frames - done);
            var got = feed.Take(block[..(count * 2)]);
            Ramp(block[..(got * 2)], isWanted);
            for (var i = 0; i < got * 2; i++)
            {
                stereo[(done * 2) + i] += block[i];
            }

            var at = playsAtMs + (done / AudioFormat.FramesPerMs);
            _track.Add(at, feed.PositionMs - (got / AudioFormat.FramesPerMs), got / AudioFormat.FramesPerMs);
            if (got < count)
            {
                if (!feed.IsFinished)
                {
                    // Faltou áudio: silêncio agora, e a posição espera junto com ele.
                    Interlocked.Increment(ref _underruns);
                }
                else if (double.IsNaN(_endedAtMs))
                {
                    Volatile.Write(ref _endedAtMs, at + (got / AudioFormat.FramesPerMs));
                }

                _fade = 0;
                return;
            }

            done += count;
        }
    }

    public void Dispose()
    {
        lock (_control)
        {
            _play = false;
            _sound = null;
        }

        Interlocked.Exchange(ref _incoming, null)?.Dispose();
        Interlocked.Exchange(ref _active, null)?.Dispose();
        Clean();
    }

    private async Task CueAsync(ISongSound sound, double startMs, bool isNewSong, CancellationToken cancellation)
    {
        Clean();
        // Abrir pode demorar (processo novo, disco dormindo): nunca na linha de quem pediu.
        var feed = await Task.Run(() => new Feed(sound, startMs, isNewSong, Rings), cancellation);
        try
        {
            await feed.Ready.WaitAsync(cancellation);
        }
        catch
        {
            feed.Dispose();
            throw;
        }

        lock (_control)
        {
            if (_sound != sound)
            {
                // Trocaram de música enquanto esta abria.
                feed.Dispose();
                return;
            }

            // Se a música nova ainda nem entrou, um pedido de outro ponto continua sendo a entrada dela.
            feed.IsNewSong |= Volatile.Read(ref _incoming) is { IsNewSong: true };
            Retire(Interlocked.Exchange(ref _incoming, feed));
        }

        _ = CleanSoonAsync();
    }

    /// <summary>Fecha o trecho anterior assim que a linha do áudio terminar de usá-lo.</summary>
    private async Task CleanSoonAsync()
    {
        for (var i = 0; i < 10; i++)
        {
            await Task.Delay(100);
            Clean();
        }
    }

    private void Ramp(Span<float> block, bool isWanted)
    {
        const float FadeStep = 1f / FadeFrames;
        var frames = block.Length / 2;
        if (frames == 0)
        {
            return;
        }

        var target = _gain;
        var gainStep = (target - _appliedGain) / frames;
        for (var i = 0; i < frames; i++)
        {
            _appliedGain += gainStep;
            _fade = Math.Clamp(_fade + (isWanted ? FadeStep : -FadeStep), 0, 1);
            var level = _appliedGain * _fade;
            block[i * 2] *= level;
            block[(i * 2) + 1] *= level;
        }

        _appliedGain = target;
    }

    /// <summary>A linha do áudio só separa; quem fecha arquivos e processos é outra.</summary>
    private void Retire(Feed? feed)
    {
        if (feed is not null)
        {
            _retired.Enqueue(feed);
        }
    }

    private void Clean()
    {
        while (_retired.TryDequeue(out var feed))
        {
            feed.Dispose();
        }
    }

    /// <summary>Um trecho contínuo da música, decodificado com antecedência a partir de um ponto.</summary>
    private sealed class Feed : IDisposable
    {
        private const int ChunkFrames = 2048;

        // O pen drive mexeu, a rede piscou, o antivírus segurou o arquivo: tenta de novo com o que está guardado
        // tocando. Esperando mais do que isto, quem canta já desistiu.
        private static readonly int[] RetryMs = [100, 300, 800, 1500, 3000];

        private readonly SampleRing _ring;
        private readonly RingPool? _rings;
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ISongSound? _sound;
        private readonly Thread? _reader;
        private volatile IAudioSource? _source;
        private volatile bool _stop;
        private volatile bool _complete;
        private volatile Exception? _error;
        private long _taken;
        private int _users = 2;

        public Feed(ISongSound sound, double startMs, bool isNewSong, RingPool rings)
        {
            StartMs = startMs;
            IsNewSong = isNewSong;
            _sound = sound;
            _source = sound.Open(startMs);
            _rings = rings;
            _ring = rings.Rent();
            _reader = new Thread(ReadAhead) { Name = "Decodificação", IsBackground = true, Priority = ThreadPriority.AboveNormal };
            _reader.Start();
        }

        private Feed()
        {
            IsNewSong = true;
            _ring = new SampleRing(2);
            _complete = true;
            _ready.SetResult();
        }

        public double StartMs { get; }

        /// <summary>Começo de uma música, e não um salto dentro dela.</summary>
        public bool IsNewSong { get; set; }

        public Task Ready => _ready.Task;

        public Exception? Error => _error;

        /// <summary>Não há nem haverá mais áudio.</summary>
        public bool IsFinished => _complete && _ring.Available == 0;

        /// <summary>Ponto da música logo depois do último quadro entregue.</summary>
        public double PositionMs => StartMs + (_taken / AudioFormat.FramesPerMs);

        /// <summary>Nada tocando: a saída continua aberta, em silêncio.</summary>
        public static Feed Silence() => new();

        public int Take(Span<float> stereo)
        {
            var frames = _ring.Read(stereo) / 2;
            _taken += frames;
            return frames;
        }

        public void Dispose()
        {
            if (_stop)
            {
                return;
            }

            _stop = true;
            _source?.Dispose();
            _ready.TrySetCanceled();
            Release();
        }

        /// <summary>Quem lê o arquivo e quem toca avisam que acabaram. O último devolve a memória.</summary>
        private void Release()
        {
            if (Interlocked.Decrement(ref _users) == 0)
            {
                _rings?.Return(_ring);
            }
        }

        private void ReadAhead()
        {
            var chunk = new float[ChunkFrames * 2];
            var total = 0L;
            var failures = 0;
            Exception? reason = null;
            while (!_stop)
            {
                int frames;
                try
                {
                    frames = _source!.Read(chunk);
                }
                catch (Exception error)
                {
                    // O primeiro erro é o que explica: os seguintes só dizem que ainda não voltou.
                    reason ??= error;
                    if (total > 0 && failures < RetryMs.Length && Reopen(StartMs + (total / AudioFormat.FramesPerMs), RetryMs[failures]))
                    {
                        failures++;
                        continue;
                    }

                    _error = reason;
                    if (!_stop)
                    {
                        _ready.TrySetException(reason);
                    }

                    break;
                }

                if (frames == 0)
                {
                    break;
                }

                (failures, reason) = (0, null);
                total += frames;
                Keep(chunk.AsSpan(0, frames * 2));
                if (total >= ReadyFrames)
                {
                    _ready.TrySetResult();
                }
            }

            _complete = true;
            _ready.TrySetResult();
            Release();
        }

        /// <summary>Guarda o trecho, esperando abrir espaço.</summary>
        private void Keep(Span<float> chunk)
        {
            foreach (ref var sample in chunk)
            {
                sample = AudioFormat.Sane(sample);
            }

            ReadOnlySpan<float> samples = chunk;
            while (samples.Length > 0 && !_stop)
            {
                samples = samples[_ring.Write(samples)..];
                if (samples.Length > 0)
                {
                    Thread.Sleep(40);
                }
            }
        }

        /// <summary>Abre a música outra vez no ponto em que a leitura parou.</summary>
        /// <returns>Falso se ela não está mais sendo ouvida.</returns>
        private bool Reopen(double atMs, int afterMs)
        {
            _source!.Dispose();
            for (var waited = 0; waited < afterMs && !_stop; waited += 50)
            {
                Thread.Sleep(50);
            }

            if (_stop)
            {
                return false;
            }

            try
            {
                _source = _sound!.Open(atMs);
            }
            catch (Exception error)
            {
                // Quem ler descobre que ainda não deu, e conta mais uma tentativa.
                _source = new Unavailable(error);
            }

            if (_stop)
            {
                // Fecharam este trecho enquanto a música reabria.
                _source.Dispose();
            }

            return true;
        }

        private sealed class Unavailable(Exception reason) : IAudioSource
        {
            public int Read(Span<float> stereo) => throw reason;

            public void Dispose()
            {
            }
        }
    }
}
