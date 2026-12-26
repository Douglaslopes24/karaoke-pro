using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Playback;

namespace KaraokePro.Audio.Capture;

/// <param name="DelayMs">Quanto o som demora entre a hora em que deveria soar e a hora em que o microfone o ouviu; nulo se não foi possível medir.</param>
/// <param name="SpreadMs">Quanto esse atraso variou entre um bipe e outro.</param>
/// <param name="Heard">Bipes reconhecidos, dos <paramref name="Played"/> tocados.</param>
/// <param name="Problem">Por que não deu certo, pronto para mostrar.</param>
public sealed record LatencyMeasurement(double? DelayMs, double SpreadMs, int Heard, int Played, string? Problem = null);

/// <summary>
/// Mede o atraso de verdade: toca bipes nas caixas e procura cada um no microfone. Soma tudo o que os
/// drivers não contam: a televisão, a caixa ou o microfone Bluetooth, a distância. Se os bipes não
/// concordam entre si, não há medida: um número errado seria pior que nenhum.
/// </summary>
public sealed class LatencyProbe : IMixerInput
{
    private const double DurationMs = LeadMs + LastSweepMs + SweepMs + LongestDelayMs + 200;

    private const int Rate = AudioFormat.SampleRate;
    private const double SweepMs = 120;
    private const double LeadMs = 400;
    private const double LongestDelayMs = 1000;
    private const double EarliestMs = -60;
    private const double LastSweepMs = 3010;
    private const float Level = 0.2f;

    // Quanto dois bipes podem discordar por causa de um Bluetooth e ainda ser o mesmo atraso.
    private const double AgreementMs = 8;

    /// <summary>Variação normal de um microfone com fio ou de um Bluetooth bom.</summary>
    private const double SteadyMs = 3;
    private const double ClearlyHeard = 7;

    // Intervalos desiguais: o eco de um bipe nunca cai sempre no mesmo lugar em relação ao seguinte.
    private static readonly double[] StartsMs = [0, 370, 810, 1190, 1660, 2060, 2560, LastSweepMs];

    private static readonly float[] Sweep = MakeSweep();

    private readonly double[] _playedAtMs = [.. StartsMs.Select(_ => double.NaN)];
    private readonly Lock _lock = new();
    private readonly List<float> _heard = [];
    private double _heardFromMs = double.NaN;
    private long _frame;

    /// <summary>
    /// Toca o teste numa saída e mede num microfone, que precisa estar aberto. Leva uns cinco segundos; se
    /// os bipes discordarem, porque o computador engasgou ou alguém esbarrou no microfone, repete uma vez.
    /// </summary>
    public static async Task<LatencyMeasurement> MeasureAsync(AudioOutput output, Microphone microphone, Func<double, CancellationToken, Task> waitMs, CancellationToken cancellation = default)
    {
        var first = await PlayAsync(output, microphone, waitMs, cancellation);
        if (first.SpreadMs <= SteadyMs)
        {
            return first;
        }

        var second = await PlayAsync(output, microphone, waitMs, cancellation);
        return second.DelayMs is not null && (first.DelayMs is null || second.SpreadMs < first.SpreadMs) ? second : first;
    }

    private static async Task<LatencyMeasurement> PlayAsync(AudioOutput output, Microphone microphone, Func<double, CancellationToken, Task> waitMs, CancellationToken cancellation)
    {
        var probe = new LatencyProbe();
        using (microphone.Listen(probe.Hear))
        {
            output.Attach(probe);
            try
            {
                await waitMs(DurationMs, cancellation);
            }
            finally
            {
                output.Detach(probe);
            }

            // O fim do som ainda está a caminho: na placa, no ar e na fila da análise.
            await waitMs(300, cancellation);
        }

        return probe.Measure();
    }

    public void Mix(Span<float> stereo, double playsAtMs)
    {
        for (var i = 0; i < stereo.Length / 2; i++)
        {
            var at = _frame++ - (long)(LeadMs * AudioFormat.FramesPerMs);
            for (var n = 0; n < StartsMs.Length; n++)
            {
                var since = at - (long)(StartsMs[n] * AudioFormat.FramesPerMs);
                if (since < 0 || since >= Sweep.Length)
                {
                    continue;
                }

                if (since == 0)
                {
                    Volatile.Write(ref _playedAtMs[n], playsAtMs + (i / AudioFormat.FramesPerMs));
                }

                var sample = Sweep[since] * Level;
                stereo[i * 2] += sample;
                stereo[(i * 2) + 1] += sample;
            }
        }
    }

    internal void Hear(ReadOnlySpan<float> samples, double startsAtMs, bool afterBreak)
    {
        lock (_lock)
        {
            if (double.IsNaN(_heardFromMs))
            {
                _heardFromMs = startsAtMs;
            }

            // O que faltou vira silêncio, para o resto continuar na hora certa.
            var missing = (int)Math.Round((startsAtMs - _heardFromMs) * AudioFormat.FramesPerMs) - _heard.Count;
            if (missing > AudioFormat.FramesPerMs && missing < Rate * 5)
            {
                _heard.AddRange(new float[missing]);
            }

            _heard.AddRange(samples);
        }
    }

    internal LatencyMeasurement Measure()
    {
        float[] heard;
        lock (_lock)
        {
            heard = [.. _heard];
        }

        var played = _playedAtMs.Where(t => !double.IsNaN(t)).ToList();
        if (played.Count < StartsMs.Length)
        {
            return Failure(0, "O som do teste não saiu. Confira a saída de som e tente de novo.");
        }

        if (!heard.Any(s => s != 0))
        {
            return Failure(0, "Nenhum som chegou pelo microfone durante o teste. Confira se ele está ligado e sem mudo.");
        }

        var matches = played.Select(t => Correlate(heard, t + EarliestMs - _heardFromMs)).ToList();
        var center = Agree(matches);
        var found = matches.Select(m => First(m, center)).OfType<double>().Order().ToList();
        if (found.Count < StartsMs.Length / 2)
        {
            return Failure(found.Count, "O microfone não ouviu o teste com clareza. Aumente o volume das caixas ou chegue o microfone mais perto delas.");
        }

        var delay = found[found.Count / 2];
        var spread = found.Select(d => Math.Abs(d - delay)).Order().ElementAt(found.Count * 3 / 4);
        return found.Count < (StartsMs.Length * 5 / 8) || spread > AgreementMs
            ? Failure(found.Count, "Os bipes chegaram com atrasos diferentes entre si. Tente de novo em silêncio, com o microfone parado.", spread)
            : new LatencyMeasurement(delay, spread, found.Count, StartsMs.Length);
    }

    /// <summary>Semelhança entre o que se ouviu e um bipe que começasse em cada instante, em múltiplos do fundo.</summary>
    /// <param name="fromMs">Começo da procura, contado desde a primeira amostra ouvida.</param>
    private static float[] Correlate(float[] heard, double fromMs)
    {
        const int Size = 1 << 16;
        var span = (int)((LongestDelayMs - EarliestMs) * AudioFormat.FramesPerMs);
        var fft = new Fft(Size);
        var (time, spectrum, wanted) = (new float[Size], new Spectrum(fft.Bins), new Spectrum(fft.Bins));
        Sweep.CopyTo(time, 0);
        fft.Forward(time, wanted);

        Array.Clear(time);
        var from = (int)Math.Round(fromMs * AudioFormat.FramesPerMs);
        for (var i = 0; i < span + Sweep.Length; i++)
        {
            time[i] = from + i >= 0 && from + i < heard.Length ? heard[from + i] : 0;
        }

        fft.Forward(time, spectrum);

        // A parte real e a defasada em 90 graus, juntas, dão a força da semelhança sem a oscilação do som.
        var (match, turned, shifted) = (new Spectrum(fft.Bins), new Spectrum(fft.Bins), new float[Size]);
        for (var k = 0; k < fft.Bins; k++)
        {
            match.Real[k] = (spectrum.Real[k] * wanted.Real[k]) + (spectrum.Imaginary[k] * wanted.Imaginary[k]);
            match.Imaginary[k] = (spectrum.Imaginary[k] * wanted.Real[k]) - (spectrum.Real[k] * wanted.Imaginary[k]);
            (turned.Real[k], turned.Imaginary[k]) = (match.Imaginary[k], -match.Real[k]);
        }

        fft.Inverse(match, time);
        fft.Inverse(turned, shifted);
        var envelope = new float[span];
        for (var i = 0; i < span; i++)
        {
            envelope[i] = MathF.Sqrt((time[i] * time[i]) + (shifted[i] * shifted[i]));
        }

        var background = envelope.Order().ElementAt(span / 2) + 1e-9f;
        for (var i = 0; i < span; i++)
        {
            envelope[i] /= background;
        }

        return envelope;
    }

    /// <summary>O atraso em que mais bipes concordam, em amostras desde o começo da procura.</summary>
    private static int Agree(List<float[]> matches)
    {
        const int Step = Rate / 1000;
        var reach = (int)(AgreementMs * AudioFormat.FramesPerMs);
        var best = (At: 0, Score: 0f);
        for (var at = 0; at < matches[0].Length; at += Step)
        {
            var peaks = matches.Select(m => m.AsSpan(Math.Max(0, at - reach)..Math.Min(m.Length, at + reach + 1)).ToArray().Max()).Order().ToArray();

            // A mediana: um barulho forte num bipe só não convence.
            var score = peaks[peaks.Length / 2];
            if (score > best.Score)
            {
                best = (at, score);
            }
        }

        return best.At;
    }

    /// <summary>O primeiro som do bipe perto do atraso combinado, em milissegundos. Reflexos na sala chegam depois e podem ser mais fortes.</summary>
    private static double? First(float[] match, int center)
    {
        var reach = (int)(2 * AgreementMs * AudioFormat.FramesPerMs);
        var (from, to) = (Math.Max(0, center - reach), Math.Min(match.Length, center + reach + 1));
        var peak = match.AsSpan(from, to - from).ToArray().Max();
        if (peak < ClearlyHeard)
        {
            return null;
        }

        for (var i = from + 1; i < to - 1; i++)
        {
            if (match[i] > peak * 0.6f && match[i] >= match[i - 1] && match[i] >= match[i + 1])
            {
                return (i / AudioFormat.FramesPerMs) + EarliestMs;
            }
        }

        return null;
    }

    private static LatencyMeasurement Failure(int heard, string problem, double spreadMs = 0) => new(null, spreadMs, heard, StartsMs.Length, problem);

    /// <summary>Um assobio que sobe de 400 a 3400 Hz: passa inteiro até por um microfone Bluetooth e só se parece consigo mesmo.</summary>
    private static float[] MakeSweep()
    {
        const double From = 400, To = 3400;
        var sweep = new float[(int)(SweepMs * AudioFormat.FramesPerMs)];
        for (var i = 0; i < sweep.Length; i++)
        {
            var t = i / (double)Rate;
            var phase = 2 * Math.PI * ((From * t) + ((To - From) * t * t / (2 * SweepMs / 1000)));
            var edge = Math.Min(1, Math.Min(i, sweep.Length - 1 - i) / (0.01 * Rate));
            sweep[i] = (float)(Math.Sin(phase) * (0.5 - (0.5 * Math.Cos(Math.PI * edge))));
        }

        return sweep;
    }
}
