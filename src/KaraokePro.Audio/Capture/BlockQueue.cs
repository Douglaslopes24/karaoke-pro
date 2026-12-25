namespace KaraokePro.Audio.Capture;

/// <summary>
/// Leva blocos de áudio, cada um com a sua hora, da linha da captura para a da análise. Sem travas:
/// nenhum lado espera pelo outro. Se a análise se atrasa e a fila enche, o bloco novo é descartado e
/// o seguinte chega marcado como interrompido.
/// </summary>
internal sealed class BlockQueue
{
    public const int BlockSize = 480;

    private readonly Slot[] _slots;
    private long _written;
    private long _read;
    private bool _dropped;

    /// <param name="capacity">Em blocos; potência de dois.</param>
    public BlockQueue(int capacity) => _slots = [.. Enumerable.Range(0, capacity).Select(_ => new Slot())];

    public int Count => (int)(Volatile.Read(ref _written) - Volatile.Read(ref _read));

    /// <summary>Quem capta. Nunca espera.</summary>
    /// <returns>Falso se não coube.</returns>
    public bool Write(ReadOnlySpan<float> samples, double atMs, bool afterBreak, bool isClipped, float gain)
    {
        if (Count == _slots.Length)
        {
            _dropped = true;
            return false;
        }

        var slot = _slots[_written % _slots.Length];
        samples.CopyTo(slot.Samples);
        (slot.Length, slot.AtMs, slot.AfterBreak, slot.IsClipped, slot.Gain) = (samples.Length, atMs, afterBreak || _dropped, isClipped, gain);
        _dropped = false;
        Volatile.Write(ref _written, _written + 1);
        return true;
    }

    /// <summary>Quem analisa. O bloco vale até <see cref="Release"/>.</summary>
    public Slot? Peek() => Count > 0 ? _slots[_read % _slots.Length] : null;

    public void Release(int count = 1) => Volatile.Write(ref _read, _read + count);

    internal sealed class Slot
    {
        public float[] Samples { get; } = new float[BlockSize];

        public int Length { get; set; }

        public double AtMs { get; set; }

        public bool AfterBreak { get; set; }

        public bool IsClipped { get; set; }

        /// <summary>O ganho que as amostras já trazem.</summary>
        public float Gain { get; set; }
    }
}
