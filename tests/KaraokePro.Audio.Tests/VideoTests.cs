using System.Diagnostics;
using System.Globalization;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Media;
using KaraokePro.Tests;

namespace KaraokePro.Audio.Tests;

/// <summary>Vídeos preparados para a televisão. Um clarão e um apito no mesmo instante mostram se imagem e som continuam juntos.</summary>
public sealed class VideoTests : IDisposable
{
    private const double FlashMs = 2000;
    private const double FrameMs = 40;

    private readonly string _folder = Directory.CreateTempSubdirectory("karaokepro-video-").FullName;
    private readonly VideoConverter _converter = new(Signal.Tools);

    [Theory]
    [InlineData("clipe.avi", "mpeg4", "libmp3lame", 0)]
    [InlineData("clipe.mpg", "mpeg2video", "mp2", 0)]
    [InlineData("clipe.wmv", "wmv2", "wmav2", 0)]
    // O som começa antes da imagem, e a imagem antes do som.
    [InlineData("adiantado.mkv", "mpeg4", "libmp3lame", 0.4)]
    [InlineData("atrasado.mkv", "mpeg4", "libmp3lame", -0.4)]
    public async Task Imagem_convertida_continua_junto_do_som(string name, string video, string audio, double videoDelay)
    {
        var source = Clip(name, video, audio, videoDelay);
        var info = (await Signal.Tools.ProbeAsync(source))!;
        var plan = VideoPlan.For(info, VideoPlan.Baseline);
        Assert.Equal(VideoStep.Convert, plan.Step);

        var output = Path.Combine(_folder, "pronto");
        var steps = new List<double>();
        var made = await _converter.RunAsync(source, info, plan, output, new Reporter(steps), CancellationToken.None);
        var result = (await Signal.Tools.ProbeAsync(output))!;
        Assert.Equal(made.Codec == VideoCodecs.H264 ? "h264" : "vp8", result.VideoCodec);
        Assert.Equal((null, "yuv420p", 160, 120), (result.AudioCodec, result.PixelFormat, result.Width, result.Height));
        Assert.Equal(VideoStep.Direct, VideoPlan.For(result, VideoPlan.Baseline).Step);
        Assert.True(steps.Count > 0 && steps[^1] > 0.8 && steps.SequenceEqual(steps.Order()));

        var beep = BeepMs(source);
        var flash = FlashAt(output);
        Assert.Equal(beep, flash, FrameMs + 25);
    }

    [Fact]
    public async Task Trocar_a_embalagem_nao_mexe_na_imagem_nem_no_tempo()
    {
        var source = Clip("clipe.avi", "libvpx", "libmp3lame", 0);
        var info = (await Signal.Tools.ProbeAsync(source))!;
        var plan = VideoPlan.For(info, VideoPlan.Baseline);
        Assert.Equal(VideoStep.Repack, plan.Step);

        var output = Path.Combine(_folder, "pronto");
        Assert.Equal(plan, await _converter.RunAsync(source, info, plan, output, null, CancellationToken.None));
        Assert.Equal(BeepMs(source), FlashAt(output), FrameMs + 25);
    }

    [Fact]
    public async Task Video_de_dvd_sai_com_a_proporcao_certa_e_sem_linhas_alternadas()
    {
        var source = Path.Combine(_folder, "dvd.mpg");
        SampleFiles.Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=720x240:r=50:d=2", "-vf", "weave=first_field=top,setfield=tff,setsar=8/9", "-flags", "+ilme+ildct", "-c:v", "mpeg2video", "-b:v", "4M", source);
        var info = (await Signal.Tools.ProbeAsync(source))!;
        Assert.True(info.IsInterlaced);

        var output = Path.Combine(_folder, "pronto");
        await _converter.RunAsync(source, info, VideoPlan.For(info, VideoPlan.Baseline), output, null, CancellationToken.None);
        var result = (await Signal.Tools.ProbeAsync(output))!;
        Assert.Equal((640, 480, false), (result.Width, result.Height, result.IsInterlaced));
    }

    [Fact]
    public async Task Video_cortado_no_meio_e_recusado_com_explicacao()
    {
        var source = Clip("clipe.avi", "mpeg4", "libmp3lame", 0);
        var info = (await Signal.Tools.ProbeAsync(source))!;
        var bytes = await File.ReadAllBytesAsync(source);
        await File.WriteAllBytesAsync(source, bytes[..(bytes.Length / 3)]);

        var error = await Assert.ThrowsAsync<VideoException>(() => _converter.RunAsync(source, info, VideoPlan.For(info, VideoPlan.Baseline), Path.Combine(_folder, "pronto"), null, CancellationToken.None));
        Assert.Contains("danificado", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Conversao_cancelada_para_na_hora_mesmo_com_o_PC_ocupado()
    {
        var source = Path.Combine(_folder, "longo.avi");
        SampleFiles.Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=640x480:r=25:d=60", "-c:v", "mpeg4", "-q:v", "5", source);
        var info = (await Signal.Tools.ProbeAsync(source))!;
        var output = Path.Combine(_folder, "pronto");
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource();
        var running = _converter.RunAsync(source, info, VideoPlan.Simplest, output, new Started(started), cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));

        long elapsed;
        using (new BusyComputer())
        {
            var watch = Stopwatch.StartNew();
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
            elapsed = watch.ElapsedMilliseconds;
        }

        Assert.InRange(elapsed, 0, 2500);

        // O FFmpeg soltou os arquivos: no Windows, um arquivo em uso não pode ser apagado.
        File.Delete(output);
        File.Delete(source);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Tela preta com um clarão, e silêncio com um apito, os dois no mesmo instante do arquivo.</summary>
    /// <param name="videoDelay">Segundos que a imagem começa depois do som; negativo, o contrário.</param>
    private string Clip(string name, string video, string audio, double videoDelay)
    {
        var path = Path.Combine(_folder, name);
        var (image, sound) = (Math.Max(0, videoDelay), Math.Max(0, -videoDelay));
        SampleFiles.Ffmpeg(
            "-itsoffset", Seconds(image), "-f", "lavfi", "-i", $"color=black:s=160x120:r=25:d=4,drawbox=c=white:t=fill:enable={Moment(image)}",
            "-itsoffset", Seconds(sound), "-f", "lavfi", "-i", $"sine=f=1000:r=44100:d=4,volume={Moment(sound)}:eval=frame",
            "-c:v", video, "-b:v", "600k", "-c:a", audio, "-b:a", "128k", path);
        return path;

        static string Seconds(double value) => value.ToString(CultureInfo.InvariantCulture);

        // Dentro de um filtro, a vírgula entre os argumentos de uma função precisa de barra.
        static string Moment(double delay) => $@"between(t\,{Seconds((FlashMs / 1000) - delay)}\,{Seconds((FlashMs / 1000) - delay + 0.4)})";
    }

    private sealed class Started(TaskCompletionSource started) : IProgress<double>
    {
        public void Report(double value) => started.TrySetResult();
    }

    /// <summary>Todos os núcleos ocupados com prioridade normal, como num PC cheio de programas abertos.</summary>
    private sealed class BusyComputer : IDisposable
    {
        private volatile bool _stop;

        public BusyComputer()
        {
            for (var i = 0; i < Environment.ProcessorCount * 2; i++)
            {
                new Thread(() =>
                {
                    while (!_stop)
                    {
                        Thread.SpinWait(1000);
                    }
                }) { IsBackground = true }.Start();
            }
        }

        public void Dispose() => _stop = true;
    }

    /// <summary>Quando o apito soa na linha de tempo do som que o karaokê toca.</summary>
    private static double BeepMs(string path)
    {
        var samples = Signal.Left(Signal.ReadAll(new FfmpegSound(Signal.Tools, path, followVideo: true).Open(0)));
        return Array.FindIndex(samples, v => Math.Abs(v) > 0.04) / AudioFormat.FramesPerMs;
    }

    /// <summary>Quando a imagem clareia, na linha de tempo que o navegador usa.</summary>
    private static double FlashAt(string path)
    {
        using var process = Process.Start(MediaTools.StartInfo(Signal.Tools.Ffmpeg!, ["-hide_banner", "-nostdin", "-loglevel", "error", "-copyts", "-i", path, "-vf", "fps=200:start_time=0,scale=1:1,format=gray", "-f", "rawvideo", "pipe:1"]))!;
        using var frames = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(frames);
        process.WaitForExit();
        return Array.FindIndex(frames.ToArray(), v => v > 128) * 5.0;
    }

    private sealed class Reporter(List<double> steps) : IProgress<double>
    {
        public void Report(double value) => steps.Add(value);
    }
}
