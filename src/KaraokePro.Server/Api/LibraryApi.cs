using System.Text.RegularExpressions;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Settings;
using KaraokePro.Scoring;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

/// <summary>Catálogo: busca, artistas, gêneros, favoritas e imagens.</summary>
internal static partial class LibraryApi
{
    private const int HomeShelf = 14;

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/songs", (
            SongRepository songs, string? q, long? artist, string? genre, string? letter, Choice<MediaKind>? media,
            bool? scored, bool? favorites, long? favoritesOf, bool? unavailable, Choice<SongSort>? sort, int? offset, long? after, int? limit) => songs.Search(new SongQuery
            {
                Text = q,
                ArtistId = artist,
                Genre = genre,
                Letter = letter,
                Media = media?.Value,
                OnlyScored = scored == true,
                OnlyFavorites = favorites == true,
                FavoritesOf = favoritesOf,
                IncludeUnavailable = unavailable == true,
                Sort = sort?.Value ?? (string.IsNullOrWhiteSpace(q) ? SongSort.Title : SongSort.Relevance),
                Offset = offset ?? 0,
                After = after,
                Limit = limit ?? 60,
            })).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/songs/{id:long}", (long id, SongRepository songs, ScoreboardRepository scoreboard, SettingsStore settings) =>
        {
            var song = songs.Find(id);
            if (song is null)
            {
                return ApiErrors.NotFound("Essa música não está mais na biblioteca.");
            }

            var reference = songs.Reference(id);
            return Results.Json(
                new
                {
                    song,
                    reference = reference is null ? null : new { reference.Source, reference.Parts, reference.NoteCount, reference.Problem },
                    lyricsOffsetMs = songs.Media(id)?.LyricsOffsetMs ?? 0,
                    scoring = settings.Get<ScoringSettings>().Enabled,
                    marks = scoreboard.Marks(id),
                },
                SettingsStore.Json);
        }).RequireRole(DeviceRole.Guest);

        app.MapPut("/api/songs/{id:long}/favorite", (long id, long? participant, SongRepository songs) =>
        {
            songs.SetFavorite(id, participant, true);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Guest);

        app.MapDelete("/api/songs/{id:long}/favorite", (long id, long? participant, SongRepository songs) =>
        {
            songs.SetFavorite(id, participant, false);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/artists", (SongRepository songs, string? q, string? letter, int? offset, long? after, int? limit)
            => songs.Artists(q, letter, offset ?? 0, limit ?? 100, after)).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/artists/{id:long}", (long id, SongRepository songs)
            => songs.FindArtist(id) is { } artist ? Results.Json(artist, SettingsStore.Json) : ApiErrors.NotFound("Artista não encontrado.")).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/genres", (SongRepository songs) => songs.Genres()).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/home", (SongRepository songs) => new
        {
            total = songs.Count(),
            popular = songs.Search(new SongQuery { OnlyPlayed = true, Sort = SongSort.Popular, Limit = HomeShelf }).Items,
            recent = songs.Search(new SongQuery { OnlyPlayed = true, Sort = SongSort.Recent, Limit = HomeShelf }).Items,
            added = songs.Search(new SongQuery { Sort = SongSort.Added, Limit = HomeShelf }).Items,
            favorites = songs.Search(new SongQuery { OnlyFavorites = true, Sort = SongSort.Popular, Limit = HomeShelf }).Items,
            genres = songs.Genres().Take(12),
        }).RequireRole(DeviceRole.Guest);

        app.MapGet("/media/covers/{file}", (string file, HttpContext context, DataFolder data) => Image(context, data.Covers, file)).RequireRole(DeviceRole.Guest, allowDisplay: true);

        app.MapGet("/media/avatars/{file}", (string file, HttpContext context, DataFolder data) => Image(context, data.Avatars, file)).RequireRole(DeviceRole.Guest, allowDisplay: true);
    }

    /// <summary>O nome do arquivo muda quando a imagem muda, então ela pode ficar no aparelho para sempre.</summary>
    private static IResult Image(HttpContext context, string folder, string file)
    {
        if (!ImageName().IsMatch(file))
        {
            return Results.NotFound();
        }

        var path = Path.Combine(folder, file);
        if (!File.Exists(path))
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return Results.File(path, Path.GetExtension(file) switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg",
        });
    }

    [GeneratedRegex(@"^[a-z0-9]{8,64}\.(jpg|png|webp)$")]
    private static partial Regex ImageName();
}
