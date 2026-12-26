using System.Collections.Concurrent;

namespace KaraokePro.Audio.Playback;

/// <summary>Fila circular de amostras para um escritor e um leitor, sem travas: nenhum lado espera o outro.</summary>
public sealed class SampleRing
{
    private readonly float[] _data;
    private readonly int _mask;
    private long _written;
    private long _read;

    /// <param name="capacity">Em amostras; é arredondada para a próxima potência de dois.</param>
    public SampleRing(int capacity)
    {
        _data = new float[(int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)capacity)];
        _mask = _data.Length - 1;
    }

    public int Capacity => _data.Length;

    /// <summary>Esvazia, para outro uso. Só quando ninguém mais escreve nem lê.</summary>
    public void Reset() => _written = _read = 0;

    public int Available => (int)(Volatile.Read(ref _written) - Volatile.Read(ref _read));

    public int Free => Capacity - Available;

    /// <returns>Quantas amostras couberam.</returns>
    public int Write(ReadOnlySpan<float> samples)
    {
        var count = Math.Min(samples.Length, Free);
        var start = (int)(_written & _mask);
        var first = Math.Min(count, Capacity - start);
        samples[..first].CopyTo(_data.AsSpan(start));
        samples[first..count].CopyTo(_data);
        Volatile.Write(ref _written, _written + count);
        return count;
    }

    /// <returns>Quantas amostras havia para ler.</returns>
    public int Read(Span<float> samples)
    {
        var count = Math.Min(samples.Length, Available);
        var start = (int)(_read & _mask);
        var first = Math.Min(count, Capacity - start);
        _data.AsSpan(start, first).CopyTo(samples);
        _data.AsSpan(0, count - first).CopyTo(samples[first..]);
        Volatile.Write(ref _read, _read + count);
        return count;
    }
}

/// <summary>Filas para reaproveitar: as da música são grandes, e uma nova a cada salto viraria lixo durante a festa.</summary>
internal sealed class RingPool(int capacity, int mostSpare)
{
    private readonly ConcurrentQueue<SampleRing> _spare = new();
    private int _created;

    public int Created => _created;

    public SampleRing Rent()
    {
        if (_spare.TryDequeue(out var ring))
        {
            return ring;
        }

        Interlocked.Increment(ref _created);
        return new SampleRing(capacity);
    }

    public void Return(SampleRing ring)
    {
        if (_spare.Count < mostSpare)
        {
            ring.Reset();
            _spare.Enqueue(ring);
        }
    }
}
