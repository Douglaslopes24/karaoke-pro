using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KaraokePro.Core.Music;

namespace KaraokePro.Core.Library.Import;

public sealed record SourceFile(string Path, long Size, DateTimeOffset ModifiedAt)
{
    public string Name => System.IO.Path.GetFileName(Path);

    public string Stem => System.IO.Path.GetFileNameWithoutExtension(Path);

    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();
}

/// <summary>Os arquivos que, juntos, formam uma música.</summary>
public sealed record SongSource
{
    /// <summary>Aumente quando a leitura dos arquivos mudar: tudo é relido na próxima varredura.</summary>
    private const int ReaderVersion = 1;

    public required string Directory { get; init; }

    public required string Stem { get; init; }

    public NameOrder Order { get; init; }

    /// <summary>Nomes das pastas acima da música, da mais próxima à mais distante, até a pasta da biblioteca.</summary>
    public IReadOnlyList<string> FolderNames { get; init; } = [];

    public SourceFile? Audio { get; init; }

    public SourceFile? Video { get; init; }

    public SourceFile? Cdg { get; init; }

    public SourceFile? Midi { get; init; }

    public SourceFile? Lyrics { get; init; }

    public SourceFile? UltraStar { get; init; }

    public SourceFile? Cover { get; init; }

    public string Key
    {
        get
        {
            var path = Path.Combine(Directory, Stem);
            return OperatingSystem.IsWindows() ? path.ToLowerInvariant() : path;
        }
    }

    /// <summary>De onde sai o som; é o arquivo que identifica a música quando ela muda de pasta.</summary>
    public SourceFile Main => Audio ?? Video ?? Midi ?? Cdg ?? UltraStar ?? throw new InvalidOperationException("Música sem arquivos.");

    public IEnumerable<(SongFileRole Role, SourceFile File)> Files => new (SongFileRole Role, SourceFile? File)[]
    {
        (SongFileRole.Audio, Audio), (SongFileRole.Video, Video), (SongFileRole.Cdg, Cdg), (SongFileRole.Midi, Midi),
        (SongFileRole.Lyrics, Lyrics), (SongFileRole.Reference, UltraStar), (SongFileRole.Cover, Cover),
    }.Where(f => f.File is not null).Select(f => (f.Role, f.File!));

    public string Signature
    {
        get
        {
            var text = new StringBuilder().Append(ReaderVersion).Append('|').Append(Order);
            foreach (var (role, file) in Files)
            {
                text.Append(CultureInfo.InvariantCulture, $"|{role}:{file.Path}:{file.Size}:{file.ModifiedAt.ToUnixTimeMilliseconds()}");
            }

            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
        }
    }
}

/// <summary>Junta os arquivos de uma pasta em músicas.</summary>
public sealed class SongGrouper
{
    private static readonly string[] AudioExtensions = [".flac", ".wav", ".m4a", ".ogg", ".oga", ".opus", ".mp3", ".aac", ".wma", ".aif", ".aiff", ".mka", ".mp2"];
    private static readonly string[] VideoExtensions = [".mp4", ".mkv", ".webm", ".m4v", ".mov", ".avi", ".wmv", ".mpg", ".mpeg", ".vob", ".flv", ".divx", ".ts", ".3gp"];
    private static readonly string[] MidiExtensions = [".kar", ".mid", ".midi", ".rmi"];
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp"];
    private static readonly string[] FolderCovers = ["cover", "folder", "capa", "front", "frente", "album", "albumart", "albumartlarge"];

    private readonly Dictionary<string, (SourceFile File, UltraStarHead? Head)> _heads = [];

    public static bool IsInteresting(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension is ".cdg" or ".lrc" or ".txt" || AudioExtensions.Contains(extension) || VideoExtensions.Contains(extension)
            || MidiExtensions.Contains(extension) || ImageExtensions.Contains(extension);
    }

    /// <param name="problems">Recebe os arquivos que sozinhos não formam uma música, com o motivo.</param>
    public IEnumerable<SongSource> Group(string directory, IReadOnlyList<SourceFile> files, IReadOnlyList<string> folderNames, NameOrder order, List<(SourceFile File, string Reason)> problems)
    {
        var byName = files.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sources = new List<SongSource>();
        var resolved = order == NameOrder.Auto
            ? SongNames.GuessOrder(files.Where(f => !ImageExtensions.Contains(f.Extension)).Select(f => f.Stem).Distinct(StringComparer.OrdinalIgnoreCase), folderNames.FirstOrDefault() ?? "")
            : order;

        // Um TXT do UltraStar diz quais arquivos são dele, mesmo que tenham outro nome.
        foreach (var text in files.Where(f => f.Extension == ".txt"))
        {
            if (ReadHead(text) is not { } head)
            {
                continue;
            }

            var audio = Cited(head.Audio) ?? Same(text.Stem, AudioExtensions);
            var video = Cited(head.Video) ?? Same(text.Stem, VideoExtensions);
            if (audio is not null && VideoExtensions.Contains(audio.Extension))
            {
                (audio, video) = (null, audio);
            }

            if (audio is null && video is null)
            {
                problems.Add((text, head.Audio is null ? "O arquivo UltraStar não diz qual é o áudio." : $"Falta o áudio \"{head.Audio}\" que o arquivo UltraStar cita."));
                continue;
            }

            var source = new SongSource
            {
                Directory = directory,
                Stem = text.Stem,
                Order = resolved,
                FolderNames = folderNames,
                UltraStar = text,
                Audio = audio,
                Video = video,
                Cover = Cited(head.Cover) ?? files.FirstOrDefault(f => ImageExtensions.Contains(f.Extension) && f.Stem.EndsWith("[CO]", StringComparison.OrdinalIgnoreCase)) ?? CoverOf(text.Stem),
            };
            sources.Add(source);
            claimed.UnionWith(source.Files.Select(f => f.File.Name));
        }

        foreach (var group in files.Where(f => !claimed.Contains(f.Name) && f.Extension != ".txt" && !ImageExtensions.Contains(f.Extension)).GroupBy(f => f.Stem.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            // O mesmo nome já virou uma música do UltraStar: aqui estão sobras dela.
            if (sources.Any(s => s.Stem.Equals(group.Key, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var audio = Pick(group, AudioExtensions);
            var video = Pick(group, VideoExtensions);
            var cdg = group.FirstOrDefault(f => f.Extension == ".cdg");
            var midi = Pick(group, MidiExtensions);
            var lyrics = group.FirstOrDefault(f => f.Extension == ".lrc");
            if (audio is null && video is null && midi is null)
            {
                if (cdg is not null)
                {
                    problems.Add((cdg, "O CDG precisa de um arquivo de áudio com o mesmo nome."));
                }
                else if (lyrics is not null)
                {
                    problems.Add((lyrics, "A letra precisa de um arquivo de áudio com o mesmo nome."));
                }

                continue;
            }

            // Vídeo com o próprio som dispensa o áudio ao lado; os gráficos do CDG só servem ao áudio.
            sources.Add(new SongSource
            {
                Directory = directory,
                Stem = group.Key,
                Order = resolved,
                FolderNames = folderNames,
                Video = video,
                Audio = video is null ? audio : null,
                Cdg = video is null && audio is not null ? cdg : null,
                Midi = midi,
                Lyrics = lyrics,
                Cover = CoverOf(group.Key),
            });
        }

        return sources;

        SourceFile? Cited(string? name) => name is null ? null : byName.GetValueOrDefault(Path.GetFileName(name.Replace('\\', '/')));

        SourceFile? Same(string stem, string[] extensions) => Pick(files.Where(f => f.Stem.Equals(stem, StringComparison.OrdinalIgnoreCase)), extensions);

        SourceFile? CoverOf(string stem) => Same(stem, ImageExtensions)
            ?? files.FirstOrDefault(f => ImageExtensions.Contains(f.Extension) && FolderCovers.Contains(f.Stem.ToLowerInvariant()));
    }

    private static SourceFile? Pick(IEnumerable<SourceFile> files, string[] extensions)
        => files.Where(f => extensions.Contains(f.Extension)).MinBy(f => Array.IndexOf(extensions, f.Extension));

    /// <summary>O cabeçalho é relido só quando o arquivo muda; as varreduras seguintes não abrem os TXT.</summary>
    private UltraStarHead? ReadHead(SourceFile file)
    {
        lock (_heads)
        {
            if (_heads.TryGetValue(file.Path, out var known) && known.File == file)
            {
                return known.Head;
            }
        }

        UltraStarHead? head = null;
        try
        {
            if (file.Size is > 0 and < 2_000_000 && TextFile.Read(file.Path) is var text && UltraStarParser.LooksLikeUltraStar(text))
            {
                head = UltraStarParser.ReadHead(text);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Em uso por outro programa: a próxima varredura tenta de novo.
            return null;
        }

        lock (_heads)
        {
            _heads[file.Path] = (file, head);
        }

        return head;
    }
}
