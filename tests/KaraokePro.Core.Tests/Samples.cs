using KaraokePro.Core.Library;

namespace KaraokePro.Tests;

/// <summary>Músicas de mentira para os testes de catálogo e fila.</summary>
public static class Samples
{
    public static SongDraft Song(string title, string artist, string? genre = null, int parts = 0, string lyrics = "", MediaKind media = MediaKind.Audio, string? album = null) => new()
    {
        SourceKey = $"/musicas/{artist} - {title}",
        Title = title,
        Artist = artist,
        Album = album,
        Genre = genre,
        DurationMs = 200_000,
        Media = media,
        Lyrics = lyrics.Length > 0 ? LyricsKind.Line : LyricsKind.None,
        LyricsText = lyrics,
        Reference = parts > 0 ? new SongReference("ultrastar", parts, 10, "hash", null, "{}") : null,
    };

    /// <summary>Um catálogo pequeno com acentos, artistas repetidos e gêneros variados.</summary>
    public static IReadOnlyList<long> Fill(SongRepository songs) =>
    [
        songs.Save(Song("Evidências", "Chitãozinho & Xororó", "Sertanejo", parts: 1, lyrics: "Quando eu digo que deixei de te amar\nÉ porque eu te amo")),
        songs.Save(Song("Fio de Cabelo", "Chitãozinho e Xororó", "Sertanejo")),
        songs.Save(Song("É o Amor", "Zezé Di Camargo & Luciano", "Sertanejo", parts: 2)),
        songs.Save(Song("Garota de Ipanema", "Tom Jobim", "Bossa Nova", lyrics: "Olha que coisa mais linda")),
        songs.Save(Song("Águas de Março", "Tom Jobim", "Bossa Nova", parts: 2, media: MediaKind.Video)),
        songs.Save(Song("99 Problemas", "Banda D'Água", "Rock")),
    ];
}
