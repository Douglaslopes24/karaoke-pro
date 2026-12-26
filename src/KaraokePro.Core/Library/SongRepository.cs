using System.Globalization;
using System.Text;
using KaraokePro.Core.Data;
using KaraokePro.Core.Music;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Library;

public sealed class SongRepository(Database database)
{
    public const string UnknownArtist = "Artista desconhecido";
    private const int MaxPage = 200;

    // A ordem é a que Map espera. $fav é de quem são as favoritas (0 = da casa).
    private const string Summary = """
        s.id, s.title, s.artist_id, a.name, al.title, s.genre, s.year, s.duration_ms, s.media, s.lyrics, s.cover,
        CASE WHEN r.problem IS NULL THEN COALESCE(r.parts, 0) ELSE 0 END, s.available, s.play_count,
        EXISTS (SELECT 1 FROM favorites f WHERE f.song_id = s.id AND COALESCE(f.participant_id, 0) = $fav)
        """;

    private const string Joins = """
        FROM songs s
        JOIN artists a ON a.id = s.artist_id
        LEFT JOIN albums al ON al.id = s.album_id
        LEFT JOIN song_references r ON r.song_id = s.id
        """;

    private const string ByTitle = "s.sort_key, a.sort_key";

    /// <summary>Músicas entraram, saíram ou mudaram de dados. Favoritas e contagens não contam.</summary>
    public event Action? Changed;

    public Page<SongSummary> Search(SongQuery query)
    {
        var where = new List<string>();
        var args = new List<(string, object?)>();
        var match = MatchExpression(query.Text);

        // Primeiro só o que o filtro e a ordem usam; os dados completos, depois, e só das músicas da página.
        var from = "FROM songs s";
        if (match is not null)
        {
            from = "FROM song_search JOIN songs s ON s.id = song_search.rowid";
            where.Add("song_search MATCH $match");
            args.Add(("$match", match));
        }
        else if (!string.IsNullOrWhiteSpace(query.Text))
        {
            // Só símbolos: nada pode ser encontrado.
            return new Page<SongSummary>(0, []);
        }

        if (query.ArtistId is { } artist)
        {
            where.Add("s.artist_id = $artist");
            args.Add(("$artist", artist));
        }

        if (!string.IsNullOrEmpty(query.Genre))
        {
            where.Add("s.genre = $genre");
            args.Add(("$genre", query.Genre));
        }

        if (query.Media is { } media)
        {
            where.Add("s.media = $media");
            args.Add(("$media", DbEnum.Text(media)));
        }

        if (LetterCondition(query.Letter, "s.sort_key") is { } letter)
        {
            where.Add(letter);
        }

        if (query.OnlyScored)
        {
            // Escrito assim, o SQLite usa o índice das que servem e não abre as melodias.
            where.Add("s.id IN (SELECT r.song_id FROM song_references r WHERE r.problem IS NULL)");
        }

        if (query.OnlyFavorites)
        {
            where.Add("EXISTS (SELECT 1 FROM favorites f WHERE f.song_id = s.id AND COALESCE(f.participant_id, 0) = $fav)");
            args.Add(("$fav", query.FavoritesOf ?? 0));
        }

        if (query.OnlyPlayed)
        {
            where.Add("s.play_count > 0");
        }

        if (!query.IncludeUnavailable)
        {
            where.Add("s.available = 1");
        }

        var filter = "WHERE " + string.Join(" AND ", where.DefaultIfEmpty("1"));
        var order = query.Sort switch
        {
            SongSort.Relevance when match is not null => "bm25(song_search, 10, 6, 2, 1, 0.4), s.play_count DESC, s.sort_key",
            SongSort.Artist => "a.sort_key, s.sort_key",
            SongSort.Added => "s.added_at DESC, s.sort_key",
            SongSort.Popular => "s.play_count DESC, s.sort_key",
            SongSort.Recent => "s.last_played_at DESC, s.sort_key",
            _ => ByTitle,
        };
        var artists = order.Contains("a.", StringComparison.Ordinal) ? "JOIN artists a ON a.id = s.artist_id" : "";
        var words = Words(query.Text);
        return database.Read(c =>
        {
            var total = c.Scalar<int>($"SELECT COUNT(*) {from} {filter}", [.. args]);
            var isAfter = order == ByTitle && c.Scalar<long?>("SELECT id FROM songs WHERE id = $id", ("$id", query.After)) is not null;
            var start = isAfter
                ? $"AND ({ByTitle}, s.id) > (SELECT o.sort_key, n.sort_key, o.id FROM songs o JOIN artists n ON n.id = o.artist_id WHERE o.id = $after)"
                : "";
            var ids = c.Query(
                $"SELECT s.id {from} {artists} {filter} {start} ORDER BY {order}, s.id LIMIT $limit OFFSET $offset",
                r => r.GetInt64(0),
                [.. args, ("$after", query.After), ("$limit", Math.Clamp(query.Limit, 1, MaxPage)), ("$offset", isAfter ? 0 : Math.Max(0, query.Offset))]);
            var found = FindMany(c, ids, query.FavoritesOf);
            var snippets = match is null ? [] : Snippets(c, match, words, ids);
            return new Page<SongSummary>(total, [.. ids.Where(found.ContainsKey).Select(id => WithSnippet(found[id], snippets.GetValueOrDefault(id), words))]);
        });
    }

    /// <summary>O pedaço da letra em que a busca foi encontrada. Uma letra solta está em toda parte: não mostra nada.</summary>
    private static Dictionary<long, string?> Snippets(SqliteConnection c, string match, string[] words, IEnumerable<long> ids) => words.All(w => w.Length < 2) ? [] : c.Query(
        $"SELECT rowid, snippet(song_search, 4, '', '', '…', 10) FROM song_search WHERE song_search MATCH $match AND rowid IN ({List(ids)})",
        r => (Id: r.GetInt64(0), Text: r.Text(1)),
        ("$match", match)).ToDictionary(s => s.Id, s => s.Text);

    public SongSummary? Find(long id, long? favoritesOf = null) => database.Read(c => c.QueryFirst(
        $"SELECT {Summary} {Joins} WHERE s.id = $id", Map, ("$id", id), ("$fav", favoritesOf ?? 0)));

    /// <summary>Várias de uma vez, na mesma conexão de quem monta a fila ou uma lista.</summary>
    internal IReadOnlyDictionary<long, SongSummary> FindMany(SqliteConnection c, IEnumerable<long> ids, long? favoritesOf = null)
        => c.Query($"SELECT {Summary} {Joins} WHERE s.id IN ({List(ids)})", Map, ("$fav", favoritesOf ?? 0)).ToDictionary(s => s.Id);

    /// <summary>Os identificadores são números vindos do próprio banco; não há texto de fora na consulta.</summary>
    private static string List(IEnumerable<long> ids) => string.Join(',', ids.Distinct().Select(id => id.ToString(CultureInfo.InvariantCulture)));

    public IReadOnlyList<SongFile> Files(long songId) => database.Read(c => c.Query(
        "SELECT role, path, size, modified_at FROM song_files WHERE song_id = $id",
        r => new SongFile(DbEnum.Parse<SongFileRole>(r.GetString(0)), r.GetString(1), r.GetInt64(2), r.Instant(3)),
        ("$id", songId)));

    public SongReference? Reference(long songId) => database.Read(c => c.QueryFirst(
        "SELECT source, parts, note_count, hash, problem, data FROM song_references WHERE song_id = $id",
        r => new SongReference(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetString(3), r.Text(4), r.GetString(5)),
        ("$id", songId)));

    /// <summary>Letra com tempos no JSON de <see cref="Music.Lyrics"/>; nula quando não há.</summary>
    public string? LyricsData(long songId) => database.Read(c => c.Scalar<string>("SELECT data FROM song_lyrics WHERE song_id = $id", ("$id", songId)));

    public SongMedia? Media(long songId) => database.Read(c =>
    {
        var files = c.Query(
            "SELECT role, path, size, modified_at FROM song_files WHERE song_id = $id",
            r => new SongFile(DbEnum.Parse<SongFileRole>(r.GetString(0)), r.GetString(1), r.GetInt64(2), r.Instant(3)),
            ("$id", songId));
        return c.QueryFirst(
            "SELECT id, media, lyrics, duration_ms, available, gain_db, measured, video_gap_ms, lyrics_offset_ms, tuning_cents FROM songs WHERE id = $id",
            r => new SongMedia
            {
                Id = r.GetInt64(0),
                Media = DbEnum.Parse<MediaKind>(r.GetString(1)),
                Lyrics = DbEnum.Parse<LyricsKind>(r.GetString(2)),
                DurationMs = r.GetInt32(3),
                Available = r.Flag(4),
                GainDb = r.Real(5),
                Measured = r.Flag(6),
                VideoGapMs = r.GetInt32(7),
                LyricsOffsetMs = r.GetInt32(8),
                TuningCents = r.Real(9),
                Files = files,
            },
            ("$id", songId));
    });

    /// <summary>Guarda o que só a decodificação completa revela: a duração exata, o volume e a afinação.</summary>
    public void SetMeasured(long songId, int durationMs, double? gainDb, double? tuningCents = null)
    {
        var isDifferent = database.Write(c =>
        {
            var old = c.Scalar<int>("SELECT duration_ms FROM songs WHERE id = $id", ("$id", songId));
            c.Execute(
                "UPDATE songs SET duration_ms = $d, gain_db = $g, tuning_cents = $t, measured = 1 WHERE id = $id",
                ("$id", songId), ("$d", durationMs), ("$g", gainDb), ("$t", tuningCents));
            CheckLength(c, songId, durationMs);
            return Math.Abs(old - durationMs) >= 1000;
        });
        if (isDifferent)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// A duração escrita num arquivo cortado é a que ele deveria ter. Só depois de ouvi-lo inteiro se sabe se
    /// a melodia cabe nele.
    /// </summary>
    private static void CheckLength(SqliteConnection c, long songId, int durationMs)
    {
        var stored = c.Query(
            "SELECT data, problem FROM song_references WHERE song_id = $id AND data <> '' AND (problem IS NULL OR problem = $long)",
            r => (Data: r.GetString(0), Problem: r.Text(1)),
            ("$id", songId), ("$long", Melody.TooLong));
        if (stored is [var (data, before)] && Melody.TryFromJson(data) is { } melody && melody.FindProblem(durationMs) is var now && now != before)
        {
            c.Execute("UPDATE song_references SET problem = $p WHERE song_id = $id", ("$id", songId), ("$p", now));
        }
    }

    /// <summary>Correção feita à mão. A partir daqui a varredura não troca mais os textos desta música.</summary>
    public bool Edit(long songId, SongEdit edit)
    {
        var found = database.Write(c =>
        {
            var artistId = ArtistId(c, edit.Artist);
            var changed = c.Execute(
                """
                UPDATE songs SET title = $title, sort_key = $sort, artist_id = $artist, album_id = $album, genre = $genre, year = $year,
                    lyrics_offset_ms = $offset, edited = 1, updated_at = $now WHERE id = $id
                """,
                ("$id", songId), ("$title", edit.Title.Trim()), ("$sort", TextKey.Of(edit.Title)), ("$artist", artistId), ("$album", AlbumId(c, artistId, edit.Album)),
                ("$genre", string.IsNullOrWhiteSpace(edit.Genre) ? null : edit.Genre.Trim()), ("$year", edit.Year), ("$offset", edit.LyricsOffsetMs), ("$now", DateTimeOffset.UtcNow)) > 0;
            if (changed)
            {
                Index(c, songId, null);
            }

            return changed;
        });
        if (found)
        {
            Changed?.Invoke();
        }

        return found;
    }

    /// <param name="after">O último artista que quem pede já tem; vale no lugar de <paramref name="offset"/>.</param>
    public Page<Artist> Artists(string? text = null, string? letter = null, int offset = 0, int limit = 100, long? after = null)
    {
        const string Songs = "FROM songs s WHERE s.artist_id = a.id AND s.available = 1";
        var where = new List<string> { $"EXISTS (SELECT 1 {Songs})" };
        var args = new List<(string, object?)>();
        if (!string.IsNullOrWhiteSpace(text))
        {
            where.Add("' ' || a.sort_key LIKE $text ESCAPE '\\'");
            args.Add(("$text", "% " + EscapeLike(TextKey.OfArtist(text)) + "%"));
        }

        if (LetterCondition(letter, "a.sort_key") is { } condition)
        {
            where.Add(condition);
        }

        var filter = "FROM artists a WHERE " + string.Join(" AND ", where);
        return database.Read(c =>
        {
            var total = c.Scalar<int>($"SELECT COUNT(*) {filter}", [.. args]);
            var isAfter = c.Scalar<long?>("SELECT id FROM artists WHERE id = $id", ("$id", after)) is not null;
            var items = c.Query(
                $"""
                SELECT a.id, a.name, (SELECT COUNT(*) {Songs}), (SELECT MAX(s.cover) {Songs}) {filter}
                {(isAfter ? "AND a.sort_key > (SELECT sort_key FROM artists WHERE id = $after)" : "")}
                ORDER BY a.sort_key LIMIT $limit OFFSET $offset
                """,
                r => new Artist(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.Text(3)),
                [.. args, ("$after", after), ("$limit", Math.Clamp(limit, 1, MaxPage)), ("$offset", isAfter ? 0 : Math.Max(0, offset))]);
            return new Page<Artist>(total, items);
        });
    }

    public Artist? FindArtist(long id) => database.Read(c => c.QueryFirst(
        "SELECT a.id, a.name, COUNT(s.id), MAX(s.cover) FROM artists a LEFT JOIN songs s ON s.artist_id = a.id AND s.available = 1 WHERE a.id = $id GROUP BY a.id",
        r => new Artist(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.Text(3)), ("$id", id)));

    public IReadOnlyList<Genre> Genres() => database.Read(c => c.Query(
        "SELECT genre, COUNT(*) FROM songs WHERE genre IS NOT NULL AND available = 1 GROUP BY genre ORDER BY COUNT(*) DESC, genre",
        r => new Genre(r.GetString(0), r.GetInt32(1))));

    public int Count() => database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM songs WHERE available = 1"));

    /// <summary>Muda sempre que o catálogo muda; os aparelhos usam para saber quando reler as listas.</summary>
    public long Version() => database.Read(c => c.Scalar<long>("SELECT COALESCE(MAX(updated_at), 0) * 1000 + COUNT(*) % 1000 FROM songs"));

    public void SetFavorite(long songId, long? participantId, bool favorite) => database.Write(c =>
    {
        if (favorite)
        {
            c.Execute(
                "INSERT INTO favorites (song_id, participant_id, added_at) SELECT id, $p, $t FROM songs WHERE id = $s ON CONFLICT DO NOTHING",
                ("$s", songId), ("$p", participantId), ("$t", DateTimeOffset.UtcNow));
        }
        else
        {
            c.Execute("DELETE FROM favorites WHERE song_id = $s AND COALESCE(participant_id, 0) = $p", ("$s", songId), ("$p", participantId ?? 0));
        }
    });

    public void CountPlay(long songId, DateTimeOffset at) => database.Write(c => c.Execute(
        "UPDATE songs SET play_count = play_count + 1, last_played_at = $t WHERE id = $id", ("$id", songId), ("$t", at)));

    /// <summary>
    /// Grava a música, nova ou já conhecida. Favoritas, histórico e contagem continuam ligados a
    /// ela, e títulos corrigidos à mão não são trocados pelos do arquivo.
    /// </summary>
    public long Save(SongDraft draft)
    {
        var id = database.Write(c => Save(c, draft));
        Changed?.Invoke();
        return id;
    }

    public void NotifyChanged() => Changed?.Invoke();

    internal static long Save(SqliteConnection c, SongDraft draft)
    {
        var now = DateTimeOffset.UtcNow;
        var edited = c.Query(
            "SELECT s.title, a.name, al.title, s.genre FROM songs s JOIN artists a ON a.id = s.artist_id LEFT JOIN albums al ON al.id = s.album_id WHERE s.source_key = $k AND s.edited = 1",
            r => (Title: r.GetString(0), Artist: r.GetString(1), Album: r.Text(2), Genre: r.Text(3)), ("$k", draft.SourceKey));
        if (edited.Count > 0)
        {
            draft = draft with { Title = edited[0].Title, Artist = edited[0].Artist, Album = edited[0].Album, Genre = edited[0].Genre };
        }

        var artistId = ArtistId(c, draft.Artist);
        var albumId = AlbumId(c, artistId, draft.Album);
        // Se o som é o mesmo, a duração e o volume já medidos continuam valendo.
        var sound = draft.Files.FirstOrDefault(f => f.Role is SongFileRole.Audio) ?? draft.Files.FirstOrDefault(f => f.Role is SongFileRole.Midi or SongFileRole.Video);
        var isSameSound = sound is not null && c.Scalar<int>(
            "SELECT COUNT(*) FROM song_files f JOIN songs s ON s.id = f.song_id WHERE s.source_key = $k AND s.measured = 1 AND f.size = $size AND f.modified_at = $mod AND f.role = $role",
            ("$k", draft.SourceKey), ("$size", sound.Size), ("$mod", sound.ModifiedAt), ("$role", DbEnum.Text(sound.Role))) > 0;
        var id = c.Insert(
            """
            INSERT INTO songs (source_key, signature, title, sort_key, artist_id, album_id, genre, year, language, duration_ms, media, lyrics, cover, video_gap_ms, available, added_at, updated_at)
            VALUES ($k, $signature, $title, $sort, $artist, $album, $genre, $year, $lang, $dur, $media, $lyrics, $cover, $gap, 1, $now, $now)
            ON CONFLICT (source_key) DO UPDATE SET
                signature = excluded.signature, title = excluded.title, sort_key = excluded.sort_key, artist_id = excluded.artist_id, album_id = excluded.album_id,
                genre = excluded.genre, year = excluded.year, language = excluded.language,
                duration_ms = CASE WHEN $same THEN duration_ms ELSE excluded.duration_ms END,
                gain_db = CASE WHEN $same THEN gain_db END, measured = CASE WHEN $same THEN measured ELSE 0 END,
                media = excluded.media, lyrics = excluded.lyrics, cover = excluded.cover, video_gap_ms = excluded.video_gap_ms,
                available = 1, updated_at = excluded.updated_at;
            SELECT id FROM songs WHERE source_key = $k
            """,
            ("$k", draft.SourceKey), ("$signature", draft.Signature), ("$same", isSameSound), ("$title", draft.Title), ("$sort", TextKey.Of(draft.Title)), ("$artist", artistId), ("$album", albumId),
            ("$genre", draft.Genre), ("$year", draft.Year), ("$lang", draft.Language), ("$dur", draft.DurationMs),
            ("$media", DbEnum.Text(draft.Media)), ("$lyrics", DbEnum.Text(draft.Lyrics)), ("$cover", draft.Cover), ("$gap", draft.VideoGapMs), ("$now", now));

        c.Execute("DELETE FROM song_files WHERE song_id = $id", ("$id", id));
        foreach (var file in draft.Files)
        {
            c.Execute(
                "INSERT INTO song_files (song_id, role, path, size, modified_at) VALUES ($id, $role, $path, $size, $mod)",
                ("$id", id), ("$role", DbEnum.Text(file.Role)), ("$path", file.Path), ("$size", file.Size), ("$mod", file.ModifiedAt));
        }

        c.Execute("DELETE FROM song_references WHERE song_id = $id", ("$id", id));
        if (draft.Reference is { } reference)
        {
            c.Execute(
                "INSERT INTO song_references (song_id, source, parts, note_count, hash, problem, data, created_at) VALUES ($id, $source, $parts, $notes, $hash, $problem, $data, $now)",
                ("$id", id), ("$source", reference.Source), ("$parts", reference.Parts), ("$notes", reference.NoteCount),
                ("$hash", reference.Hash), ("$problem", reference.Problem), ("$data", reference.Data), ("$now", now));
        }

        c.Execute("DELETE FROM song_lyrics WHERE song_id = $id", ("$id", id));
        if (draft.LyricsData is { } lyrics)
        {
            c.Execute("INSERT INTO song_lyrics (song_id, data) VALUES ($id, $data)", ("$id", id), ("$data", lyrics));
        }

        Index(c, id, draft.LyricsText);
        return id;
    }

    /// <summary>Refaz a linha da busca. Sem texto novo, mantém a letra que já estava indexada.</summary>
    internal static void Index(SqliteConnection c, long songId, string? lyricsText)
    {
        lyricsText ??= c.Scalar<string>("SELECT lyrics FROM song_search WHERE rowid = $id", ("$id", songId)) ?? "";
        c.Execute("DELETE FROM song_search WHERE rowid = $id", ("$id", songId));
        c.Execute(
            """
            INSERT INTO song_search (rowid, title, artist, album, genre, lyrics)
            SELECT s.id, s.title, a.name, COALESCE(al.title, ''), COALESCE(s.genre, ''), $lyrics
            FROM songs s JOIN artists a ON a.id = s.artist_id LEFT JOIN albums al ON al.id = s.album_id WHERE s.id = $id
            """,
            ("$id", songId), ("$lyrics", lyricsText));
    }

    internal static long ArtistId(SqliteConnection c, string name)
    {
        var clean = string.IsNullOrWhiteSpace(name) ? UnknownArtist : name.Trim();
        var key = TextKey.OfArtist(clean);
        return c.Scalar<long?>("SELECT id FROM artists WHERE sort_key = $k", ("$k", key))
            ?? c.Insert("INSERT INTO artists (name, sort_key) VALUES ($n, $k)", ("$n", clean), ("$k", key));
    }

    internal static long? AlbumId(SqliteConnection c, long artistId, string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var key = TextKey.Of(title);
        return c.Scalar<long?>("SELECT id FROM albums WHERE artist_id = $a AND sort_key = $k", ("$a", artistId), ("$k", key))
            ?? c.Insert("INSERT INTO albums (artist_id, title, sort_key) VALUES ($a, $t, $k)", ("$a", artistId), ("$t", title.Trim()), ("$k", key));
    }

    private static SongSummary Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Title = r.GetString(1),
        ArtistId = r.GetInt64(2),
        Artist = r.GetString(3),
        Album = r.Text(4),
        Genre = r.Text(5),
        Year = r.Int(6),
        DurationMs = r.GetInt32(7),
        Media = DbEnum.Parse<MediaKind>(r.GetString(8)),
        Lyrics = DbEnum.Parse<LyricsKind>(r.GetString(9)),
        Cover = r.Text(10),
        Parts = r.GetInt32(11),
        Available = r.Flag(12),
        PlayCount = r.GetInt32(13),
        Favorite = r.Flag(14),
    };

    private static SongSummary WithSnippet(SongSummary song, string? snippet, string[] words)
    {
        if (string.IsNullOrWhiteSpace(snippet) || words.Length == 0)
        {
            return song;
        }

        var visible = " " + TextKey.Of($"{song.Title} {song.Artist} {song.Album}");
        return words.All(w => visible.Contains(" " + w, StringComparison.Ordinal))
            ? song
            : song with { Snippet = snippet.ReplaceLineEndings(" ") };
    }

    private static string[] Words(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var words = TextKey.Of(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Any(char.IsLetterOrDigit)).Take(8).ToArray();
        // "Chitãozinho e Xororó" também precisa achar "Chitãozinho & Xororó": letras soltas só
        // contam quando não há mais nada escrito.
        var longer = words.Where(w => w.Length > 1).ToArray();
        return longer.Length > 0 ? longer : words;
    }

    /// <summary>"evid chi" vira "evid"* "chi"*: todas as palavras, cada uma podendo estar incompleta.</summary>
    private static string? MatchExpression(string? text)
    {
        var words = Words(text);
        return words.Length == 0 ? null : string.Join(' ', words.Select(w => $"\"{w}\"*"));
    }

    private static string? LetterCondition(string? letter, string column) => letter?.ToLowerInvariant() switch
    {
        [var c and >= 'a' and <= 'z'] => $"{column} >= '{c}' AND {column} < '{(char)(c + 1)}'",
        "#" => $"({column} < 'a' OR {column} >= '{{')",
        _ => null,
    };

    private static string EscapeLike(string text) => new StringBuilder(text).Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").ToString();
}
