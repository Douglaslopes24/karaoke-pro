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
        var process = MediaTools.Start(ffmpeg, arguments);
        if (IsBackground)
        {
            MediaTools.LowerPriority(process);
        }

        return new Source(process);
    }

    internal sealed class Source : IAudioSource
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

        internal int ProcessId => _process.Id;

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
            if (filled < 8 && !_disposed)
            {
                CheckEnd();
            }

            return filled / 8;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                MediaTools.KillQuietly(_process);
                _process.Dispose();
            }
        }

        /// <summary>O cano fechou: porque a música acabou, ou porque algo a interrompeu?</summary>
        private void CheckEnd()
        {
            bool hasFailed;
            var reason = "";
            try
            {
                hasFailed = _process.WaitForExit(2000) && _process.ExitCode != 0;
                reason = _errors.Wait(500) ? _errors.Result.Trim() : "";
            }
            catch (InvalidOperationException) when (_disposed)
            {
                return;
            }

            if (_disposed)
            {
                return;
            }

            var detail = reason.Length > 0 ? new IOException(reason) : null;
            if (!_hasRead)
            {
                throw new SongSoundException("O áudio desta música está danificado ou não é suportado.", detail);
            }

            // Se a leitura do disco falha no meio, o FFmpeg só escreve isto e termina como se fosse o fim da música.
            if (hasFailed || reason.Contains("Error during demuxing", StringComparison.Ordinal))
            {
                throw new SongSoundException("O arquivo parou de ser lido no meio da música.", detail);
            }
        }
    }
}
