using System.Diagnostics;
using System.Globalization;

namespace KaraokePro.Core.Media;

/// <summary>O vídeo não pôde ser preparado; a mensagem é para quem usa.</summary>
public sealed class VideoException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Deixa um vídeo pronto para o navegador da televisão, sem o som: ele sai pela placa do PC. Os
/// tempos continuam contados do início do arquivo original, os mesmos que o áudio usa.
/// </summary>
public sealed class VideoConverter(MediaTools tools)
{
    private const int MaxWidth = 1920;
    private const int MaxHeight = 1080;
    private static readonly TimeSpan Stuck = TimeSpan.FromSeconds(60);

    /// <summary>Do mais rápido ao mais compatível. O primeiro que funcionar neste computador é usado.</summary>
    private static readonly Encoder[] H264Encoders =
    [
        new("h264_mf", []),
        new("libx264", ["-preset", "veryfast"]),
        new("libopenh264", []),
    ];

    private static readonly Encoder Vp8Encoder = new("libvpx", ["-deadline", "realtime", "-cpu-used", "6", "-auto-alt-ref", "0"]);

    private readonly SemaphoreSlim _choosing = new(1);
    private Encoder? _h264;

    /// <summary>Grava em <paramref name="output"/> o que o plano pede. Devolve o que foi feito: sem um bom codificador, o plano muda.</summary>
    /// <param name="progress">De 0 a 1.</param>
    /// <exception cref="VideoException">Nada do que foi tentado funcionou.</exception>
    public async Task<VideoPlan> RunAsync(string input, MediaInfo info, VideoPlan plan, string output, IProgress<double>? progress, CancellationToken cancellation)
    {
        if (tools.Ffmpeg is null)
        {
            throw new VideoException("O FFmpeg não foi encontrado; reinstale o Karaokê Pro.");
        }

        string error;
        if (plan.Step == VideoStep.Repack)
        {
            error = await EncodeAsync(input, info, plan, output, ["-c:v", "copy", .. plan.Codec is VideoCodecs.Hevc or VideoCodecs.HevcDeep ? ["-tag:v", "hvc1"] : Array.Empty<string>()], progress, cancellation);
            if (error.Length == 0 && await IsCompleteAsync(output, info, cancellation))
            {
                return plan;
            }

            // Carimbos de tempo faltando ou fora de ordem: só refazendo a imagem.
            throw new VideoException("A imagem não pôde ser copiada para outro formato.", error.Length > 0 ? new InvalidDataException(error) : null);
        }

        if (plan.Codec == VideoCodecs.H264 && await ChooseH264Async(cancellation) is { } encoder)
        {
            error = await EncodeAsync(input, info, plan, output, Settings(encoder, info), progress, cancellation);
            if (error.Length == 0 && await IsCompleteAsync(output, info, cancellation))
            {
                return plan;
            }
        }

        error = await EncodeAsync(input, info, VideoPlan.Simplest, output, Settings(Vp8Encoder, info), progress, cancellation);
        if (error.Length > 0 || !await IsCompleteAsync(output, info, cancellation))
        {
            throw new VideoException("O vídeo está danificado ou usa um formato desconhecido.", new InvalidDataException(error));
        }

        return VideoPlan.Simplest;
    }

    internal static string Filters(MediaInfo info)
    {
        var rate = info.FrameRate is >= 5 and <= 60 ? info.FrameRateText! : info.FrameRate > 60 ? "60" : "30";
        return string.Join(',',
            "yadif=deint=interlaced",
            // A imagem pode começar depois do som: o primeiro quadro preenche esse tempo.
            $"fps={rate}:start_time=0",
            // DVDs guardam pontos que não são quadrados; a televisão precisa deles já corrigidos.
            "scale=trunc(iw*sar/2)*2:trunc(ih/2)*2",
            "setsar=1",
            $"scale='min({MaxWidth},iw)':'min({MaxHeight},ih)':force_original_aspect_ratio=decrease:force_divisible_by=2",
            "format=yuv420p");
    }

    private static string[] Settings(Encoder encoder, MediaInfo info)
    {
        var shrink = Math.Min(1, Math.Min(MaxWidth / (double)Math.Max(1, info.Width), MaxHeight / (double)Math.Max(1, info.Height)));
        var rate = info.FrameRate is >= 5 and <= 60 ? info.FrameRate.Value : 30;
        var pixels = info.Width * shrink * info.Height * shrink * rate;
        var bits = Math.Clamp(pixels * 0.09, 1_200_000, 9_000_000);
        return
        [
            "-vf", Filters(info), "-c:v", encoder.Name, .. encoder.Arguments,
            "-b:v", bits.ToString("0", CultureInfo.InvariantCulture),
            // Um quadro completo a cada segundo deixa os saltos rápidos.
            "-g", Math.Max(10, Math.Round(rate)).ToString("0", CultureInfo.InvariantCulture),
        ];
    }

    private async Task<string> EncodeAsync(string input, MediaInfo info, VideoPlan plan, string output, IEnumerable<string> video, IProgress<double>? progress, CancellationToken cancellation)
    {
        List<string> arguments = ["-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-nostats", "-progress", "pipe:1", "-fflags", "+genpts", "-i", input, "-map", $"0:{info.VideoStream}"];
        arguments.AddRange(video);
        arguments.AddRange(["-an", "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1"]);
        arguments.AddRange(plan.IsWebM ? ["-f", "webm", output] : ["-movflags", "+faststart", "-f", "mp4", output]);

        using var process = Process.Start(MediaTools.StartInfo(tools.Ffmpeg!, arguments)) ?? throw new VideoException("O FFmpeg não abriu.");
        using var kill = cancellation.Register(() => MediaTools.KillQuietly(process));
        MediaTools.LowerPriority(process);
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            while (await process.StandardOutput.ReadLineAsync(CancellationToken.None).AsTask().WaitAsync(Stuck, cancellation) is { } line)
            {
                if (progress is not null && info.DurationMs > 0 && line.StartsWith("out_time_us=", StringComparison.Ordinal)
                    && double.TryParse(line.AsSpan(12), NumberStyles.Float, CultureInfo.InvariantCulture, out var microseconds))
                {
                    progress.Report(Math.Clamp(microseconds / 1000 / info.DurationMs, 0, 1));
                }
            }
        }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            // Só segue quando o FFmpeg soltar os arquivos: eles vão ser apagados.
            MediaTools.KillQuietly(process);
            process.WaitForExit(5000);
            cancellation.ThrowIfCancellationRequested();
            return "O FFmpeg parou de responder.";
        }

        await process.WaitForExitAsync(CancellationToken.None);
        cancellation.ThrowIfCancellationRequested();
        var text = (await errors).Trim();
        return process.ExitCode == 0 ? "" : text.Length > 0 ? text : $"O FFmpeg terminou com o código {process.ExitCode}.";
    }

    /// <summary>Um arquivo que parou no meio também termina sem erro; a duração denuncia.</summary>
    private async Task<bool> IsCompleteAsync(string output, MediaInfo source, CancellationToken cancellation)
    {
        var result = await tools.ProbeAsync(output, cancellation);
        var expected = source.VideoDurationMs ?? source.DurationMs;
        return result?.VideoCodec is not null && (expected <= 0 || result.DurationMs >= expected - Math.Max(1500, expected * 0.03));
    }

    /// <summary>A lista de codificadores do FFmpeg não diz quais funcionam aqui: experimenta com alguns quadros.</summary>
    private async Task<Encoder?> ChooseH264Async(CancellationToken cancellation)
    {
        await _choosing.WaitAsync(cancellation);
        try
        {
            foreach (var candidate in _h264 is null ? H264Encoders : [_h264])
            {
                if (candidate == _h264 || await tools.TryAsync(["-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=0.5", "-vf", "format=yuv420p", "-c:v", candidate.Name, .. candidate.Arguments, "-b:v", "1500000", "-f", "null", "-"], cancellation))
                {
                    return _h264 = candidate;
                }
            }

            return null;
        }
        finally
        {
            _choosing.Release();
        }
    }

    private sealed record Encoder(string Name, string[] Arguments);
}
