namespace KaraokePro.Audio.Playback;

/// <summary>Onde a música está em um instante. <paramref name="IsMoving"/> é falso em pausa ou em silêncio.</summary>
public readonly record struct SongPosition(double Ms, bool IsMoving);

/// <summary>
/// Memória do que soou e quando. A linha de áudio anota cada bloco; qualquer outra pergunta em que
/// ponto da música o ouvinte estava em um instante, inclusive no passado recente, que é o que a
/// pontuação precisa para compensar o atraso do microfone. A leitura nunca segura a escrita.
/// </summary>
public sealed class PositionTrack
{
    private const int Size = 1024;

    /// <summary>
    /// Blocos emendados viram um só até este tamanho: uma placa que pede um milissegundo por vez
    /// também precisa de dez segundos de memória.
    /// </summary>
    private const double WholeMs = 10;

    private readonly Block[] _blocks = new Block[Size];
    private long _count;
    private int _version;

    /// <summary>Outra música: esquece a anterior e fica parada neste ponto até começar a tocar.</summary>
    public void Restart(double positionMs)
    {
        Interlocked.Increment(ref _version);
        _blocks[0] = new Block(double.NegativeInfinity, positionMs, 0);
        _count = 1;
        Interlocked.Increment(ref _version);
    }

    public void Add(double playsAtMs, double positionMs, double durationMs)
    {
        // Número ímpar: escrita em andamento.
        Interlocked.Increment(ref _version);
        if (_count > 0 && Join(_blocks[(_count - 1) % Size], new Block(playsAtMs, positionMs, durationMs)) is { } joined)
        {
            _blocks[(_count - 1) % Size] = joined;
        }
        else
        {
            _blocks[_count % Size] = new Block(playsAtMs, positionMs, durationMs);
            _count++;
        }

        Interlocked.Increment(ref _version);
    }

    /// <summary>O que já soou até agora, sem o que vier depois.</summary>
    public PositionTrack Copy()
    {
        while (true)
        {
            var version = Volatile.Read(ref _version);
            if ((version & 1) == 0)
            {
                var copy = new PositionTrack { _count = _count };
                _blocks.CopyTo(copy._blocks, 0);
                Interlocked.MemoryBarrier();
                if (Volatile.Read(ref _version) == version)
                {
                    return copy;
                }
            }

            Thread.SpinWait(8);
        }
    }

    /// <returns>Nulo antes do primeiro bloco ou para um instante antigo demais.</returns>
    public SongPosition? At(double timeMs)
    {
        while (true)
        {
            var version = Volatile.Read(ref _version);
            if ((version & 1) == 0)
            {
                var result = Find(timeMs);
                Interlocked.MemoryBarrier();
                if (Volatile.Read(ref _version) == version)
                {
                    return result;
                }
            }

            Thread.SpinWait(8);
        }
    }

    private SongPosition? Find(double timeMs)
    {
        var count = _count;
        for (var i = count - 1; i >= 0 && i > count - Size; i--)
        {
            var block = _blocks[i % Size];
            if (block.PlaysAtMs > timeMs)
            {
                continue;
            }

            var elapsed = timeMs - block.PlaysAtMs;
            // Os blocos se emendam; a pequena folga evita tremer entre um e outro.
            return new SongPosition(block.PositionMs + Math.Min(elapsed, block.DurationMs), block.DurationMs > 0 && elapsed <= block.DurationMs + 5);
        }

        return null;
    }

    private static Block? Join(Block last, Block next)
    {
        if (last.DurationMs == 0)
        {
            return next.DurationMs == 0 && next.PositionMs == last.PositionMs ? last : null;
        }

        var isNext = next.DurationMs > 0
            && Math.Abs(next.PlaysAtMs - last.PlaysAtMs - last.DurationMs) < 0.5
            && Math.Abs(next.PositionMs - last.PositionMs - last.DurationMs) < 0.5;
        return isNext && last.DurationMs + next.DurationMs <= WholeMs ? last with { DurationMs = last.DurationMs + next.DurationMs } : null;
    }

    private readonly record struct Block(double PlaysAtMs, double PositionMs, double DurationMs);
}
