using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Playback;

/// <param name="GainDb">Correção para as músicas saírem com o mesmo volume; nula se só há silêncio.</param>
/// <param name="TuningCents">Quanto a gravação está acima do lá 440 Hz; nulo quando não dá para dizer.</param>
public sealed record SongMeasure(double DurationMs, double? GainDb, double? TuningCents);

/// <summary>Decodifica a música inteira, mais rápido que o tempo real, para medir duração, volume e afinação.</summary>
public static class SongAnalyzer
{
    /// <summary>Um pouco abaixo do que os serviços de música usam: sobra espaço para a voz.</summary>
    private const double TargetLufs = -17;

    private const double MaxBoostDb = 9;
    private const double MaxCutDb = -15;

    public static SongMeasure Measure(ISongSound sound, CancellationToken cancellation = default)
    {
        using var source = sound.Open(0);
        using var stop = cancellation.Register(source.Dispose);
        var meter = new LoudnessMeter();
        var tuning = new TuningMeter();
        var block = new float[8192];
        int frames;
        while ((frames = source.Read(block)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            meter.Add(block.AsSpan(0, frames * 2));
            tuning.Add(block.AsSpan(0, frames * 2));
        }

        cancellation.ThrowIfCancellationRequested();
        return new SongMeasure(meter.Frames / AudioFormat.FramesPerMs, meter.Integrated is { } lufs ? GainFor(lufs, meter.Peak) : null, tuning.Cents);
    }

    internal static double GainFor(double lufs, double peak)
    {
        // O limitador da saída absorve até 3 dB de pico; mais que isso soaria achatado.
        var headroom = peak > 0 ? (-20 * Math.Log10(peak)) + 3 : MaxBoostDb;
        return Math.Round(Math.Clamp(Math.Min(TargetLufs - lufs, headroom), MaxCutDb, MaxBoostDb), 2);
    }
}
