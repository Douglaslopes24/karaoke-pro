using KaraokePro.Core.Media;
using KaraokePro.Core.Music;

namespace KaraokePro.Core.Library.Import;

/// <summary>O arquivo não virou música; a mensagem vai para o painel.</summary>
public sealed class ImportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Lê os arquivos de uma música: etiquetas, duração, capa, letra e melodia de referência.</summary>
public sealed class SongReader(MediaTools tools, CoverStore covers)
{
    /// <exception cref="ImportException">Falta algo sem o qual a música não toca.</exception>
    public async Task<SongDraft> ReadAsync(SongSource source, CancellationToken cancellation = default)
    {
        try
        {
            return await ReadFilesAsync(source, cancellation);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ImportException("O arquivo está em uso ou não pôde ser aberto.", error);
        }
    }

    private async Task<SongDraft> ReadFilesAsync(SongSource source, CancellationToken cancellation)
    {
        var tags = Tags.Empty;
        UltraStarSong? ultraStar = null;
        string? referenceProblem = null;
        if (source.UltraStar is { } text)
        {
            try
            {
                ultraStar = UltraStarParser.Parse(TextFile.Read(text.Path));
            }
            catch (FormatException error)
            {
                referenceProblem = $"O arquivo UltraStar tem erro. {error.Message}";
            }
        }

        MidiKaraoke? midi = null;
        if (source.Midi is { } midiFile)
        {
            try
            {
                midi = MidiKaraokeReader.Read(midiFile.Path);
            }
            catch (FormatException error)
            {
                referenceProblem ??= "O arquivo MIDI não pôde ser lido.";
                if (source.Audio is null && source.Video is null)
                {
                    throw new ImportException("O arquivo MIDI não pôde ser lido.", error);
                }
            }
        }

        var media = source.Video is not null && source.Audio is null || source.Video is not null && ultraStar is not null ? MediaKind.Video
            : source.Cdg is not null ? MediaKind.Cdg
            : source.Audio is not null ? MediaKind.Audio
            : MediaKind.Midi;

        double durationMs;
        if (source.Audio is { } audio)
        {
            tags = Tags.Read(audio.Path);
            durationMs = tags.DurationMs > 0 ? tags.DurationMs : await ProbeAudioAsync(audio.Path, cancellation);
        }
        else if (source.Video is { } video)
        {
            tags = Tags.Read(video.Path);
            durationMs = await ProbeAudioAsync(video.Path, cancellation, tags.DurationMs);
        }
        else
        {
            if (midi!.DurationMs < 5000)
            {
                throw new ImportException("O arquivo MIDI não tem música.");
            }

            durationMs = midi.DurationMs;
        }

        var lrc = source.Lyrics is { } lyricsFile ? LrcParser.Parse(TextFile.Read(lyricsFile.Path))
            : LrcParser.LooksLikeLrc(tags.Lyrics) ? LrcParser.Parse(tags.Lyrics)
            : null;
        var ownLyrics = ultraStar?.Lyrics ?? lrc?.Lyrics ?? Lyrics.Empty;

        var (melody, source_, problem) = PickMelody(source, ultraStar, midi, ownLyrics, durationMs, referenceProblem);
        // A letra de um MIDI ao lado da gravação só serve se ele estiver sincronizado com ela.
        var isMidiInSync = media == MediaKind.Midi || (midi is not null && MidiKaraokeReader.CheckSync(midi, ownLyrics, durationMs) is null);
        var lyrics = ownLyrics.Lines.Count == 0 && midi is not null && isMidiInSync ? midi.Lyrics : ownLyrics;
        var kind = media == MediaKind.Cdg || (media == MediaKind.Video && lyrics.Lines.Count == 0) ? LyricsKind.Embedded : lyrics.Kind;

        var (title, artist) = Names(source, ultraStar, midi, lrc, tags);
        return new SongDraft
        {
            SourceKey = source.Key,
            Signature = source.Signature,
            Title = title,
            Artist = artist ?? SongRepository.UnknownArtist,
            Album = ultraStar?.Album ?? (SongNames.IsUsable(tags.Album) ? SongNames.Clean(tags.Album!) : null) ?? lrc?.Album,
            Genre = SongNames.Genre(ultraStar?.Genre ?? tags.Genre, source.FolderNames),
            Year = ultraStar?.Year ?? tags.Year,
            Language = ultraStar?.Language,
            DurationMs = (int)Math.Round(durationMs),
            Media = media,
            Lyrics = kind,
            LyricsText = lyrics.Lines.Count > 0 ? lyrics.PlainText : LrcParser.LooksLikeLrc(tags.Lyrics) ? "" : tags.Lyrics,
            LyricsData = lyrics.Lines.Count > 0 ? lyrics.ToJson() : null,
            Cover = await ReadCoverAsync(source, tags, cancellation),
            VideoGapMs = (int)Math.Round((ultraStar?.VideoGapSeconds ?? 0) * 1000),
            Files = [.. source.Files.Select(f => new SongFile(f.Role, f.File.Path, f.File.Size, f.File.ModifiedAt))],
            Reference = melody is null
                ? problem is null ? null : new SongReference(source_, 0, 0, "", problem, "")
                : new SongReference(source_, melody.Parts.Count, melody.NoteCount, melody.Hash(), problem, melody.ToJson()),
        };
    }

    private static (Melody? Melody, string Source, string? Problem) PickMelody(SongSource source, UltraStarSong? ultraStar, MidiKaraoke? midi, Lyrics lyrics, double durationMs, string? readProblem)
    {
        if (ultraStar is not null)
        {
            return (ultraStar.Melody, "ultrastar", ultraStar.Melody.FindProblem(durationMs));
        }

        if (midi is null)
        {
            return (null, source.UltraStar is not null ? "ultrastar" : "midi", readProblem);
        }

        var origin = source.Midi!.Extension == ".kar" ? "kar" : "midi";
        var isAccompaniment = source.Audio is not null || source.Video is not null;
        var problem = midi.Melody is null ? midi.Problem
            : (isAccompaniment ? MidiKaraokeReader.CheckSync(midi, lyrics, durationMs) : null) ?? midi.Melody.FindProblem(durationMs);
        return (midi.Melody, origin, problem ?? readProblem);
    }

    private static (string Title, string? Artist) Names(SongSource source, UltraStarSong? ultraStar, MidiKaraoke? midi, LrcFile? lrc, Tags tags)
    {
        if (ultraStar is not null)
        {
            return (SongNames.Clean(ultraStar.Title), SongNames.IsUsable(ultraStar.Artist) ? ultraStar.Artist.Trim() : null);
        }

        var file = SongNames.FromFileName(source.Stem, source.Order);
        var written = new[] { (tags.Title, tags.Artist), (lrc?.Title, lrc?.Artist), (midi?.Title, midi?.Artist) }
            .Where(w => SongNames.IsUsable(w.Item1))
            .Select(w => (Title: SongNames.Clean(w.Item1!), Artist: SongNames.IsUsable(w.Item2) ? w.Item2!.Trim() : null))
            .ToList();

        // Título e artista escritos juntos são os mais confiáveis.
        if (written.FirstOrDefault(w => w.Artist is not null) is { Title: not null } complete)
        {
            return complete;
        }

        if (file.Artist is not null)
        {
            // A etiqueta só com o título ajuda a saber qual lado do nome do arquivo é o artista.
            var isSwapped = written.Any(w => TextKey.Of(w.Title) == TextKey.Of(file.Artist));
            return isSwapped ? (file.Artist, file.Title) : (file.Title, file.Artist);
        }

        var artist = SongNames.IsUsable(tags.Artist) ? tags.Artist!.Trim() : null;
        return (written.Count > 0 ? written[0].Title : file.Title, artist);
    }

    private async Task<string?> ReadCoverAsync(SongSource source, Tags tags, CancellationToken cancellation)
    {
        if (source.Cover is { } file && await covers.SaveAsync(await File.ReadAllBytesAsync(file.Path, cancellation), cancellation) is { } fromFile)
        {
            return fromFile;
        }

        return tags.Picture is { } picture ? await covers.SaveAsync(picture, cancellation) : null;
    }

    /// <summary>Confirma que há som no arquivo e devolve a duração.</summary>
    private async Task<double> ProbeAudioAsync(string path, CancellationToken cancellation, double fallbackMs = 0)
    {
        if (!tools.IsAvailable)
        {
            return fallbackMs > 0 ? fallbackMs : throw new ImportException("O arquivo não pôde ser lido.");
        }

        var info = await tools.ProbeAsync(path, cancellation) ?? throw new ImportException("O arquivo está danificado ou não é um formato conhecido.");
        if (info.AudioCodec is null)
        {
            throw new ImportException("O arquivo não tem som.");
        }

        return info.DurationMs > 0 ? info.DurationMs : fallbackMs > 0 ? fallbackMs : throw new ImportException("Não foi possível descobrir a duração do arquivo.");
    }

    /// <summary>Etiquetas do arquivo. Um arquivo com etiquetas quebradas ainda pode tocar.</summary>
    private sealed record Tags(string? Title, string? Artist, string? Album, string? Genre, int? Year, string Lyrics, byte[]? Picture, double DurationMs)
    {
        public static Tags Empty { get; } = new(null, null, null, null, null, "", null, 0);

        public static Tags Read(string path)
        {
            try
            {
                using var file = TagLib.File.Create(path);
                var tag = file.Tag;
                var picture = tag.Pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? tag.Pictures.FirstOrDefault(p => p.Type != TagLib.PictureType.NotAPicture);
                return new Tags(
                    tag.Title,
                    tag.Performers.Length > 0 ? tag.JoinedPerformers.Replace("; ", ", ", StringComparison.Ordinal) : tag.FirstAlbumArtist,
                    tag.Album,
                    tag.FirstGenre,
                    tag.Year is > 1000 and < 3000 ? (int)tag.Year : null,
                    tag.Lyrics ?? "",
                    picture?.Data?.Data,
                    file.Properties?.Duration.TotalMilliseconds ?? 0);
            }
            catch (Exception error) when (error is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or ArgumentException or OverflowException or IndexOutOfRangeException or NullReferenceException or NotImplementedException)
            {
                return Empty;
            }
        }
    }
}
