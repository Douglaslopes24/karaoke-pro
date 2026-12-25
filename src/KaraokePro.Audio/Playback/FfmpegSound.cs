using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using KaraokePro.Core.Media;

namespace KaraokePro.Audio.Playback;

/// <summary>Áudio de qualquer arquivo que o FFmpeg entenda, inclusive a trilha de um vídeo.</summary>
/// <param name="followVideo">Mantém o áudio alinhado à linha de tempo do vídeo, com o silêncio inicial que houver.</param>
public sealed class FfmpegSound(MediaTools tools, string path, bool followVideo) : ISongSound
{
    /// <summary>Medição nos bastidores: cede a vez ao que está tocando.</summary>
    public bool IsBackground { get; init; }

    public IAudioSource Open(double startMs)
    {
        if (tools.Ffmpeg is not { } ffmpeg)
        {
            throw new SongSoundException("O FFmpeg não foi encontrado; reinstale o Karaokê Pro.");
        }

        if (!File.Exists(path))
        {
            throw new SongSoundException("O arquivo da música não está mais no lugar.");
        }

        List<string> arguments = ["-hide_banner", "-nostdin", "-loglevel", "error"];
        if (startMs > 0)
        {
            arguments.AddRange(["-ss", (startMs / 1000).ToString("0.###", CultureInfo.InvariantCulture)]);
        }

        arguments.AddRange(["-i", path, "-map", "0:a:0", "-vn", "-sn", "-dn"]);
        if (followVideo)
        {
            arguments.AddRange(["-af", "aresample=async=1:first_pts=0"]);
        }

        arguments.AddRange(["-ac", "2", "-ar", "48000", "-f", "f32le", "pipe:1"]);
        var process = Process.Start(MediaTools.StartInfo(ffmpeg, arguments)) ?? throw new SongSoundException("O FFmpeg não abriu.");
        if (IsBackground)
        {
            MediaTools.LowerPriority(process);
        }

        return new Source(process);
    }

    private sealed class Source : IAudioSource
    {
        private readonly Process _process;
        private readonly Task<string> _errors;
        private bool _hasRead;
        private bool _disposed;

        public Source(Process process)
        {
            _process = process;
            process.StandardInput.Close();
            _errors = process.StandardError.ReadToEndAsync();
        }

        public int Read(Span<float> stereo)
        {
            // Um quadro tem oito bytes e pode chegar partido entre duas leituras do cano.
            var bytes = MemoryMarshal.AsBytes(stereo[..(stereo.Length & ~1)]);
            var filled = 0;
            while (filled < bytes.Length)
            {
                int count;
                try
                {
                    count = _process.StandardOutput.BaseStream.Read(bytes[filled..]);
                }
                catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException && _disposed)
                {
                    return 0;
                }

                if (count == 0)
                {
                    break;
                }

                filled += count;
            }

            _hasRead |= filled > 0;
            if (!_hasRead && !_disposed)
            {
                _process.WaitForExit(2000);
                var reason = _errors.Wait(500) ? _errors.Result.Trim() : "";
                throw new SongSoundException("O áudio desta música está danificado ou não é suportado.", reason.Length > 0 ? new IOException(reason) : null);
            }

            return filled / 8;
        }

        public void Dispose()
        {
            _disposed = true;
            MediaTools.KillQuietly(_process);
            _process.Dispose();
        }
    }
}
