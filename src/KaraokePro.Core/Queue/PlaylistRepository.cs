using KaraokePro.Core.Data;
using KaraokePro.Core.Library;

namespace KaraokePro.Core.Queue;

public sealed record Playlist(long Id, string Name, int Songs, int DurationMs, IReadOnlyList<string> Covers);

public sealed class PlaylistRepository(Database database, SongRepository songs)
{
    public const int MaxName = 40;

    public event Action? Changed;

    public IReadOnlyList<Playlist> List() => database.Read(c => c.Query(
        """
        SELECT p.id, p.name, COUNT(s.id), COALESCE(SUM(s.duration_ms), 0), GROUP_CONCAT(s.cover, '|')
        FROM playlists p LEFT JOIN playlist_items i ON i.playlist_id = p.id LEFT JOIN songs s ON s.id = i.song_id
        GROUP BY p.id ORDER BY p.updated_at DESC
        """,
        r => new Playlist(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), (r.Text(4) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Distinct().Take(4).ToArray())));

    public (string Name, IReadOnlyList<SongSummary> Songs)? Find(long id) => database.Read<(string, IReadOnlyList<SongSummary>)?>(c =>
    {
        var name = c.Scalar<string>("SELECT name FROM playlists WHERE id = $id", ("$id", id));
        if (name is null)
        {
            return null;
        }

        var ids = c.Query("SELECT song_id FROM playlist_items WHERE playlist_id = $id ORDER BY position", r => r.GetInt64(0), ("$id", id));
        var catalog = songs.FindMany(c, ids);
        return (name, [.. ids.Select(i => catalog[i])]);
    });

    public long Create(string name, IReadOnlyList<long> songIds)
    {
        var id = database.Write(c =>
        {
            var now = DateTimeOffset.UtcNow;
            var playlist = c.Insert("INSERT INTO playlists (name, created_at, updated_at) VALUES ($n, $t, $t)", ("$n", Clean(name)), ("$t", now));
            SaveItems(c, playlist, songIds);
            return playlist;
        });
        Changed?.Invoke();
        return id;
    }

    public bool Rename(long id, string name) => Change(c => c.Execute("UPDATE playlists SET name = $n, updated_at = $t WHERE id = $id", ("$id", id), ("$n", Clean(name)), ("$t", DateTimeOffset.UtcNow)) > 0);

    /// <summary>Troca o conteúdo inteiro: serve para acrescentar, tirar e reordenar.</summary>
    public bool SetSongs(long id, IReadOnlyList<long> songIds) => Change(c =>
    {
        if (c.Execute("UPDATE playlists SET updated_at = $t WHERE id = $id", ("$id", id), ("$t", DateTimeOffset.UtcNow)) == 0)
        {
            return false;
        }

        c.Execute("DELETE FROM playlist_items WHERE playlist_id = $id", ("$id", id));
        SaveItems(c, id, songIds);
        return true;
    });

    public bool AddSong(long id, long songId) => Change(c => c.Execute(
        """
        INSERT INTO playlist_items (playlist_id, position, song_id)
        SELECT p.id, (SELECT COALESCE(MAX(position), 0) + 1 FROM playlist_items WHERE playlist_id = p.id), s.id
        FROM playlists p, songs s WHERE p.id = $p AND s.id = $s
          AND NOT EXISTS (SELECT 1 FROM playlist_items WHERE playlist_id = $p AND song_id = $s)
        """,
        ("$p", id), ("$s", songId)) > 0);

    public bool Delete(long id) => Change(c => c.Execute("DELETE FROM playlists WHERE id = $id", ("$id", id)) > 0);

    private bool Change(Func<Microsoft.Data.Sqlite.SqliteConnection, bool> work)
    {
        var changed = database.Write(work);
        if (changed)
        {
            Changed?.Invoke();
        }

        return changed;
    }

    private static void SaveItems(Microsoft.Data.Sqlite.SqliteConnection c, long playlistId, IReadOnlyList<long> songIds)
    {
        var position = 0;
        foreach (var song in songIds)
        {
            c.Execute(
                "INSERT INTO playlist_items (playlist_id, position, song_id) SELECT $p, $o, id FROM songs WHERE id = $s",
                ("$p", playlistId), ("$o", ++position), ("$s", song));
        }
    }

    private static string Clean(string name)
    {
        var clean = name.Trim();
        if (clean.Length == 0)
        {
            throw new ArgumentException("Dê um nome para a lista.");
        }

        return clean.Length <= MaxName ? clean : clean[..MaxName].TrimEnd();
    }
}
