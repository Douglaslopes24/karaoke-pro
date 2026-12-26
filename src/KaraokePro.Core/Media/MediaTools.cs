using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace KaraokePro.Core.Media;

/// <summary>O que o FFmpeg enxerga dentro de um arquivo.</summary>
public sealed record MediaInfo
{
    public required double DurationMs { get; init; }

    /// <summary>Tempo escrito no começo do arquivo, que nem sempre é zero: o som é contado a partir dele.</summary>
    public double StartMs { get; init; }

    public required string Container { get; init; }

    public string? AudioCodec { get; init; }

    public string? VideoCodec { get; init; }

    public string? PixelFormat { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>Número do fluxo de vídeo dentro do arquivo.</summary>
    public int VideoStream { get; init; }

    /// <summary>Duração só do vídeo, quando o arquivo informa: ele pode terminar antes do som.</summary>
    public double? VideoDurationMs { get; init; }

    /// <summary>Quadros por segundo como fração, do jeito que o FFmpeg escreve: "30000/1001".</summary>
    public string? FrameRateText { get; init; }

    public double? FrameRate => FrameRateText?.Split('/') is [var top, var bottom]
        && double.TryParse(top, NumberStyles.Float, CultureInfo.InvariantCulture, out var frames)
        && double.TryParse(bottom, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
        && frames > 0 && seconds > 0 ? frames / seconds : null;

    /// <summary>Imagem em linhas alternadas, como nos DVDs: precisa ser refeita para uma tela moderna.</summary>
    public bool IsInterlaced { get; init; }
}

/// <summary>
/// FFmpeg e FFprobe como programas separados: um arquivo defeituoso derruba no máximo o processo
/// dele, nunca o karaokê.
/// </summary>
public sealed class MediaTools(string? ffmpeg, string? ffprobe)
{
    public string? Ffmpeg { get; } = ffmpeg;

    public string? Ffprobe { get; } = ffprobe;

    public bool IsAvailable => Ffmpeg is not null && Ffprobe is not null;

    /// <summary>Procura primeiro nas pastas dadas (a do programa) e depois no PATH.</summary>
    public static MediaTools Locate(params ReadOnlySpan<string> folders)
    {
        var search = new List<string>();
        search.AddRange(folders);
        search.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        return new MediaTools(Find("ffmpeg"), Find("ffprobe"));

        string? Find(string name)
        {
            var file = OperatingSystem.IsWindows() ? name + ".exe" : name;
            return search.Select(folder => Path.Combine(folder.Trim('"'), file)).FirstOrDefault(File.Exists);
        }
    }

    /// <returns>Nulo quando o arquivo não tem nada que o FFmpeg entenda.</returns>
    public async Task<MediaInfo?> ProbeAsync(string path, CancellationToken cancellation = default)
    {
        if (Ffprobe is null)
        {
            return null;
        }

        var output = await RunAsync(
            Ffprobe,
            ["-v", "error", "-show_entries", "format=duration,format_name,start_time:stream=index,codec_type,codec_name,pix_fmt,width,height,duration,avg_frame_rate,field_order:stream_disposition=attached_pic", "-of", "json", path],
            null,
            cancellation);
        if (output.ExitCode != 0)
        {
            return null;
        }

        using var document = JsonDocument.Parse(output.Data);
        var root = document.RootElement;
        if (!root.TryGetProperty("format", out var format) || !root.TryGetProperty("streams", out var streams))
        {
            return null;
        }

        var audio = streams.EnumerateArray().FirstOrDefault(s => Text(s, "codec_type") == "audio");
        // Capas embutidas aparecem como um fluxo de vídeo de um quadro só.
        var video = streams.EnumerateArray().FirstOrDefault(s => Text(s, "codec_type") == "video"
            && !(s.TryGetProperty("disposition", out var disposition) && disposition.GetProperty("attached_pic").GetInt32() == 1));
        var seconds = Number(format, "duration") ?? Number(audio, "duration") ?? Number(video, "duration") ?? 0;
        return new MediaInfo
        {
            DurationMs = seconds * 1000,
            StartMs = Math.Max(0, Number(format, "start_time") ?? 0) * 1000,
            Container = Text(format, "format_name") ?? "",
            AudioCodec = Text(audio, "codec_name"),
            VideoCodec = Text(video, "codec_name"),
            PixelFormat = Text(video, "pix_fmt"),
            Width = (int)(Number(video, "width") ?? 0),
            Height = (int)(Number(video, "height") ?? 0),
            VideoStream = (int)(Number(video, "index") ?? 0),
            VideoDurationMs = Number(video, "duration") * 1000,
            FrameRateText = Text(video, "avg_frame_rate"),
            IsInterlaced = Text(video, "field_order") is "tt" or "bb" or "tb" or "bt",
        };
    }

    /// <summary>Reduz uma imagem para o tamanho das listas. Devolve nulo se ela não puder ser lida.</summary>
    public async Task<byte[]?> ShrinkImageAsync(ReadOnlyMemory<byte> image, int size, CancellationToken cancellation = default)
    {
        if (Ffmpeg is null)
        {
            return null;
        }

        var output = await RunAsync(
            Ffmpeg,
            [
                "-hide_banner", "-loglevel", "error", "-i", "pipe:0", "-frames:v", "1",
                "-vf", $"scale='min({size},iw)':'min({size},ih)':force_original_aspect_ratio=decrease:force_divisible_by=2",
                "-pix_fmt", "yuvj420p", "-q:v", "4", "-f", "mjpeg", "pipe:1",
            ],
            image,
            cancellation);
        return output.ExitCode == 0 && output.Data.Length > 0 ? output.Data : null;
    }

    /// <summary>Roda o FFmpeg só para saber se funciona.</summary>
    internal async Task<bool> TryAsync(IEnumerable<string> arguments, CancellationToken cancellation)
        => Ffmpeg is not null && (await RunAsync(Ffmpeg, ["-hide_banner", "-loglevel", "error", .. arguments], null, cancellation)).ExitCode == 0;

    /// <summary>Abre o programa com as entradas e saídas ligadas a este.</summary>
    public static Process Start(string program, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException($"{program} não abriu.");
        if (OperatingSystem.IsWindows())
        {
            ChildProcesses.Adopt(process);
        }

        return process;
    }

    public static void KillQuietly(Process process)
    {
        // Um processo precisa de processador até para terminar. Com prioridade baixa num PC ocupado, o
        // Windows leva segundos para dar a vez a ele, e até lá os arquivos continuam presos.
        SetPriority(process, ProcessPriorityClass.AboveNormal);
        try
        {
            process.Kill();
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Já tinha terminado.
        }
    }

    /// <summary>Trabalho de bastidor: cede a vez para a música que está tocando.</summary>
    public static void LowerPriority(Process process) => SetPriority(process, ProcessPriorityClass.BelowNormal);

    private static void SetPriority(Process process, ProcessPriorityClass priority)
    {
        try
        {
            process.PriorityClass = priority;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            // Terminou antes, ou o sistema não deixa mudar.
        }
    }

    private static async Task<(int ExitCode, byte[] Data, string Errors)> RunAsync(string program, IEnumerable<string> arguments, ReadOnlyMemory<byte>? input, CancellationToken cancellation)
    {
        using var process = Start(program, arguments);
        using var kill = cancellation.Register(() => KillQuietly(process));
        LowerPriority(process);
        using var output = new MemoryStream();
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var reading = process.StandardOutput.BaseStream.CopyToAsync(output, CancellationToken.None);
        try
        {
            if (input is { } bytes)
            {
                await process.StandardInput.BaseStream.WriteAsync(bytes, cancellation);
            }

            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // O programa desistiu antes de ler tudo; o código de saída conta o resto.
        }

        await reading;
        await process.WaitForExitAsync(CancellationToken.None);
        cancellation.ThrowIfCancellationRequested();
        return (process.ExitCode, output.ToArray(), await errors);
    }

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value.ToString() : null;

    private static double? Number(JsonElement element, string name)
        => double.TryParse(Text(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;
}
