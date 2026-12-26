namespace KaraokePro.Core.Library;

public enum MediaKind
{
    /// <summary>Arquivo de áudio; a televisão mostra a letra sobre um fundo.</summary>
    Audio,

    /// <summary>Arquivo de vídeo.</summary>
    Video,

    /// <summary>Áudio com gráficos de karaokê (MP3+G).</summary>
    Cdg,

    /// <summary>MIDI ou KAR, tocado pelo sintetizador.</summary>
    Midi,
}

public enum LyricsKind
{
    None,

    /// <summary>Só existe o tempo de cada linha: a linha acende inteira.</summary>
    Line,

    /// <summary>Tempo por palavra ou sílaba: a letra é preenchida enquanto se canta.</summary>
    Word,

    /// <summary>A letra faz parte da imagem do vídeo ou do CDG.</summary>
    Embedded,
}

public enum SongFileRole
{
    Audio,
    Video,
    Cdg,
    Midi,
    Lyrics,
    Reference,
    Cover,
}

public sealed record SongFile(SongFileRole Role, string Path, long Size, DateTimeOffset ModifiedAt);

/// <summary>O que as listas mostram de cada música.</summary>
public sealed record SongSummary
{
    public required long Id { get; init; }

    public required string Title { get; init; }

    public required long ArtistId { get; init; }

    public required string Artist { get; init; }

    public string? Album { get; init; }

    public string? Genre { get; init; }

    public int? Year { get; init; }

    public required int DurationMs { get; init; }

    public required MediaKind Media { get; init; }

    public required LyricsKind Lyrics { get; init; }

    public string? Cover { get; init; }

    /// <summary>Vozes escritas na melodia de referência. Zero: a música não recebe nota.</summary>
    public int Parts { get; init; }

    public bool Available { get; init; } = true;

    public int PlayCount { get; init; }

    public bool Favorite { get; init; }

    /// <summary>Trecho da letra em que a busca foi encontrada, quando não está no título nem no artista.</summary>
    public string? Snippet { get; init; }
}

/// <summary>Uma música pronta para gravar, montada pela importação.</summary>
public sealed record SongDraft
{
    /// <summary>Pasta e nome sem extensão: trocar o MP3 por um FLAC não cria outra música.</summary>
    public required string SourceKey { get; init; }

    /// <summary>Resumo dos arquivos lidos; igual na próxima varredura, nada precisa ser relido.</summary>
    public string Signature { get; init; } = "";

    public required string Title { get; init; }

    public required string Artist { get; init; }

    public string? Album { get; init; }

    public string? Genre { get; init; }

    public int? Year { get; init; }

    public string? Language { get; init; }

    public required int DurationMs { get; init; }

    public required MediaKind Media { get; init; }

    public LyricsKind Lyrics { get; init; }

    /// <summary>Texto da letra sem tempos, para a busca por trecho.</summary>
    public string LyricsText { get; init; } = "";

    /// <summary>Letra com tempos, no JSON de <see cref="Music.Lyrics"/>.</summary>
    public string? LyricsData { get; init; }

    public string? Cover { get; init; }

    /// <summary>Quanto o vídeo está adiantado em relação ao áudio separado.</summary>
    public int VideoGapMs { get; init; }

    public IReadOnlyList<SongFile> Files { get; init; } = [];

    public SongReference? Reference { get; init; }
}

/// <summary>O que é preciso para tocar uma música.</summary>
public sealed record SongMedia
{
    public required long Id { get; init; }

    public required MediaKind Media { get; init; }

    public required LyricsKind Lyrics { get; init; }

    public required int DurationMs { get; init; }

    public required bool Available { get; init; }

    /// <summary>Correção de volume; nula enquanto a música não foi medida.</summary>
    public double? GainDb { get; init; }

    public bool Measured { get; init; }

    /// <summary>Quanto a gravação está acima do lá 440 Hz, em centésimos de semitom; nulo quando não deu para medir.</summary>
    public double? TuningCents { get; init; }

    public int VideoGapMs { get; init; }

    /// <summary>Ajuste feito à mão: positivo atrasa a letra e a melodia.</summary>
    public int LyricsOffsetMs { get; init; }

    public IReadOnlyList<SongFile> Files { get; init; } = [];

    /// <summary>De onde sai o som.</summary>
    public SongFile? Sound => Find(SongFileRole.Audio) ?? Find(SongFileRole.Midi) ?? Find(SongFileRole.Video);

    public SongFile? Find(SongFileRole role) => Files.FirstOrDefault(f => f.Role == role);
}

/// <summary>Correção feita à mão no painel.</summary>
public sealed record SongEdit(string Title, string Artist, string? Album, string? Genre, int? Year, int LyricsOffsetMs);

/// <summary>Melodia de referência como está no banco. <paramref name="Problem"/> diz por que ela não serve.</summary>
public sealed record SongReference(string Source, int Parts, int NoteCount, string Hash, string? Problem, string Data);

public sealed record Artist(long Id, string Name, int Songs, string? Cover);

public sealed record Genre(string Name, int Songs);

public sealed record Page<T>(int Total, IReadOnlyList<T> Items);

public enum SongSort
{
    Relevance,
    Title,
    Artist,
    Added,
    Popular,
    Recent,
}

public sealed record SongQuery
{
    public string? Text { get; init; }

    public long? ArtistId { get; init; }

    public string? Genre { get; init; }

    /// <summary>Inicial do título: "a" a "z" ou "#".</summary>
    public string? Letter { get; init; }

    public MediaKind? Media { get; init; }

    public bool OnlyScored { get; init; }

    public bool OnlyFavorites { get; init; }

    /// <summary>Só as que já foram cantadas aqui.</summary>
    public bool OnlyPlayed { get; init; }

    /// <summary>De quem são as favoritas consultadas e marcadas. Nulo: as da casa.</summary>
    public long? FavoritesOf { get; init; }

    public bool IncludeUnavailable { get; init; }

    public SongSort Sort { get; init; } = SongSort.Title;

    public int Offset { get; init; }

    /// <summary>
    /// A última música que quem pede já tem. Na ordem de título a página começa depois dela, e não em
    /// <see cref="Offset"/>: o que entrou no meio da lista não faz ninguém repetir nem sumir.
    /// </summary>
    public long? After { get; init; }

    public int Limit { get; init; } = 60;
}
