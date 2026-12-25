using System.Diagnostics;

namespace KaraokePro.Core.Time;

/// <summary>
/// Relógio único do sistema, em milissegundos. Nunca volta atrás e não é afetado por
/// ajustes de data e hora, então reprodução, captura, letras e pontuação podem ser
/// comparadas entre si. No Windows usa o mesmo contador (QPC) que o WASAPI usa para
/// carimbar o áudio.
/// </summary>
public interface IMonotonicClock
{
    double NowMs { get; }
}

public sealed class SystemMonotonicClock : IMonotonicClock
{
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    public static SystemMonotonicClock Instance { get; } = new();

    public double NowMs => Stopwatch.GetTimestamp() * TicksToMs;

    /// <summary>Converte a posição QPC que o WASAPI entrega (unidades de 100 ns).</summary>
    public static double FromQpc100Ns(long qpcPosition) => qpcPosition / 10_000.0;
}

/// <summary>Relógio controlado à mão, para testes determinísticos.</summary>
public sealed class ManualClock(double startMs = 0) : IMonotonicClock
{
    private double _nowMs = startMs;

    public double NowMs => Volatile.Read(ref _nowMs);

    public void Advance(double ms)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ms);
        Volatile.Write(ref _nowMs, _nowMs + ms);
    }
}
