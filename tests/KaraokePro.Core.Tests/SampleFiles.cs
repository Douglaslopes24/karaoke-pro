using System.Diagnostics;
using System.Text;
using KaraokePro.Core.Media;
using KaraokePro.Tools;

namespace KaraokePro.Tests;

/// <summary>Arquivos de música pequenos, feitos na hora: os testes não dependem de nada baixado.</summary>
public static class SampleFiles
{
    /// <summary>Uma escala que sobe e desce, uma nota por meio segundo a 120 bpm.</summary>
    private static readonly int[] Scale = [60, 62, 64, 65, 67, 69, 71, 72, 71, 69, 67, 65, 64, 62, 60, 62, 64, 67];

    public static readonly string[] Syllables = ["Es", "ta ", "é ", "a ", "can", "ção ", "que ", "eu ", "fiz ", "só ", "pra ", "tes", "tar ", "o ", "som ", "do ", "ka", "ra"];

    /// <summary>WAV PCM de 16 bits com um tom.</summary>
    public static void Wav(string path, double seconds, double hertz = 440, int rate = 22050, int channels = 1)
        => Wav(path, seconds, t => Math.Sin(2 * Math.PI * hertz * t), rate, channels);

    /// <param name="signal">De -1 a 1, a partir do tempo em segundos.</param>
    public static void Wav(string path, double seconds, Func<double, double> signal, int rate = 22050, int channels = 1)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var frames = (int)(seconds * rate);
        var size = frames * channels * 2;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(36 + size);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(size);
        for (var i = 0; i < frames; i++)
        {
            var sample = (short)(signal((double)i / rate) * 12000);
            for (var c = 0; c < channels; c++)
            {
                writer.Write(sample);
            }
        }
    }

    /// <summary>
    /// Troca um arquivo por outro cuja leitura falha depois de um tempo, como num pen drive arrancado no meio
    /// da música. Para o FFmpeg é uma emenda, e a segunda parte dela não existe.
    /// </summary>
    public static void CutShort(string path, double seconds)
    {
        var (size, date) = (File.Exists(path) ? new FileInfo(path).Length : 0, File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.UtcNow);
        var beginning = Path.GetFileNameWithoutExtension(path).Replace(" ", "", StringComparison.Ordinal) + ".comeco";
        Wav(Path.Combine(Path.GetDirectoryName(path)!, beginning), seconds);
        var text = $"ffconcat version 1.0\nfile {beginning}\nfile nao-existe\n#";
        // Com o mesmo tamanho e a mesma data, a biblioteca não percebe a troca.
        File.WriteAllText(path, text.PadRight((int)Math.Max(0, size - 1)) + "\n");
        File.SetLastWriteTimeUtc(path, date);
    }

    /// <summary>
    /// Um MIDI com letra, melodia, baixo e bateria. As notas começam em <paramref name="startBeat"/>,
    /// uma por tempo de meio segundo.
    /// </summary>
    public static byte[] Karaoke(bool named = true, bool withLyrics = true, bool withMelody = true, double startBeat = 4, int repeat = 2, Encoding? encoding = null)
    {
        var midi = new MidiWriter();
        var words = midi.AddTrack("Words");
        words.Tempo(0, 120);
        words.Text(0, "@KMIDI KARAOKE FILE");
        words.Text(0, "@TCanção de Teste", encoding);
        words.Text(0, "@TBanda do Teste", encoding);
        var melody = midi.AddTrack(named ? "Melodia" : "Track 2");
        var bass = midi.AddTrack("Bass");
        var drums = midi.AddTrack("Drums");
        melody.Program(0, 3, 73);
        for (var r = 0; r < repeat; r++)
        {
            for (var i = 0; i < Scale.Length; i++)
            {
                var beat = startBeat + (r * (Scale.Length + 2)) + i;
                if (withLyrics)
                {
                    var mark = i == 0 ? "\\" : i % 6 == 0 ? "/" : "";
                    words.Text(beat, mark + Syllables[i], encoding);
                }

                if (withMelody)
                {
                    melody.Note(beat, 0.9, 3, Scale[i]);
                }

                bass.Note(Math.Floor(beat / 4) * 4 + (i % 4 * 0.5), 0.4, 1, 36 + (i % 5));
                drums.Note(beat, 0.2, 9, i % 2 == 0 ? 36 : 38);
            }
        }

        return midi.ToArray();
    }

    /// <summary>TXT do UltraStar com a mesma escala, uma sílaba por meio segundo a partir de 2 s.</summary>
    public static string UltraStar(string title, string artist, string audio, string extra = "", int repeat = 2)
    {
        var text = new StringBuilder($"#TITLE:{title}\n#ARTIST:{artist}\n#MP3:{audio}\n#BPM:240\n#GAP:2000\n{extra}");
        for (var r = 0; r < repeat; r++)
        {
            for (var i = 0; i < Scale.Length; i++)
            {
                // A 240 bpm, cada unidade do arquivo vale 62,5 ms: 8 unidades por sílaba.
                var start = ((r * (Scale.Length + 2)) + i) * 8;
                if (i > 0 && i % 6 == 0)
                {
                    text.Append($"- {start - 1}\n");
                }

                text.Append($"{(i % 6 == 5 ? '*' : ':')} {start} 7 {Scale[i] - 60} {Syllables[i]}\n");
            }

            text.Append($"- {((r + 1) * (Scale.Length + 2) * 8) - 4}\n");
        }

        return text.Append("E\n").ToString();
    }

    /// <summary>LRC com uma linha a cada três segundos, começando em <paramref name="startSeconds"/>.</summary>
    public static string Lrc(int lines, double startSeconds = 2) => string.Join('\n', Enumerable.Range(0, lines).Select(i =>
        FormattableString.Invariant($"[{TimeSpan.FromSeconds(startSeconds + (i * 3)):mm\\:ss\\.ff}]Linha número {i + 1}")));

    /// <summary>Faz um arquivo com o FFmpeg; o último argumento é o destino.</summary>
    public static void Ffmpeg(params string[] arguments)
    {
        using var process = MediaTools.Start(MediaTools.Locate().Ffmpeg!, ["-hide_banner", "-nostdin", "-loglevel", "error", "-y", .. arguments]);
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, errors);
    }

    /// <summary>Um PNG de um ponto só, válido.</summary>
    public static byte[] Png { get; } = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8Dwn4EIwDiqEAAA//8DAFKzAv1v0iYkAAAAAElFTkSuQmCC");
}
