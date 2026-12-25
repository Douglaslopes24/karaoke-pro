using KaraokePro.Core.Devices;
using KaraokePro.Core.Microphones;
using KaraokePro.Core.Queue;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

public sealed record QueueBody(long SongId, SingingMode? Mode, DuetKind? Duet, IReadOnlyList<SingerRequest>? Singers, bool? Next, long? CompetitionId);

public sealed record MoveBody(long? BeforeId);

public sealed record SaveQueueBody(string Name);

public sealed record PlaylistBody(string Name, IReadOnlyList<long>? SongIds);

public sealed record PlaylistSongsBody(IReadOnlyList<long> SongIds);

public sealed record PlayPlaylistBody(bool? Shuffle);

/// <summary>Fila e listas. O convidado põe músicas na fila e só mexe nas que ele mesmo pediu.</summary>
internal static class QueueApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/queue", (CatalogTopics topics) => topics.Queue()).RequireRole(DeviceRole.Guest);

        app.MapPost("/api/queue", (QueueBody body, HttpContext context, QueueRepository queue, SettingsStore settings) =>
        {
            var device = context.RequireDevice();
            if (body.Next == true && device.Role < DeviceRole.Operator)
            {
                return ApiErrors.Forbidden("Só um operador pode passar uma música na frente.");
            }

            return Guarded(() => queue.Add(ToRequest(body, settings), device.Id, device.Name, body.Next == true));
        }).RequireRole(DeviceRole.Guest);

        app.MapPut("/api/queue/{id:long}", (long id, QueueBody body, HttpContext context, QueueRepository queue, SettingsStore settings)
            => Authorize(queue, id, context) ?? Guarded(() => queue.Update(id, ToRequest(body, settings)))).RequireRole(DeviceRole.Guest);

        app.MapDelete("/api/queue/{id:long}", (long id, HttpContext context, QueueRepository queue) =>
        {
            if (Authorize(queue, id, context) is { } refusal)
            {
                return refusal;
            }

            queue.Remove(id);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Guest);

        app.MapPost("/api/queue/{id:long}/move", (long id, MoveBody body, QueueRepository queue) =>
        {
            queue.Move(id, body.BeforeId);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Operator);

        app.MapDelete("/api/queue", (QueueRepository queue) =>
        {
            queue.Clear();
            return Results.NoContent();
        }).RequireRole(DeviceRole.Operator);

        app.MapPost("/api/queue/save", (SaveQueueBody body, QueueRepository queue, PlaylistRepository playlists) =>
        {
            var songs = new[] { queue.OnStage() }.OfType<QueueItem>().Concat(queue.Waiting()).Select(i => i.Song.Id).Distinct().ToList();
            return songs.Count == 0 ? ApiErrors.Conflict("A fila está vazia.") : Create(playlists, body.Name, songs);
        }).RequireRole(DeviceRole.Operator);

        app.MapGet("/api/playlists", (PlaylistRepository playlists) => playlists.List()).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/playlists/{id:long}", (long id, PlaylistRepository playlists) => playlists.Find(id) is { } found
            ? Results.Json(new { id, name = found.Name, songs = found.Songs }, SettingsStore.Json)
            : ApiErrors.NotFound("Essa lista não existe mais.")).RequireRole(DeviceRole.Guest);

        app.MapPost("/api/playlists", (PlaylistBody body, PlaylistRepository playlists) => Create(playlists, body.Name, body.SongIds ?? [])).RequireRole(DeviceRole.Operator);

        app.MapPut("/api/playlists/{id:long}", (long id, SaveQueueBody body, PlaylistRepository playlists)
            => Named(() => playlists.Rename(id, body.Name) ? Results.NoContent() : ApiErrors.NotFound("Essa lista não existe mais."))).RequireRole(DeviceRole.Operator);

        app.MapPut("/api/playlists/{id:long}/songs", (long id, PlaylistSongsBody body, PlaylistRepository playlists)
            => playlists.SetSongs(id, body.SongIds) ? Results.NoContent() : ApiErrors.NotFound("Essa lista não existe mais.")).RequireRole(DeviceRole.Operator);

        app.MapPost("/api/playlists/{id:long}/songs/{songId:long}", (long id, long songId, PlaylistRepository playlists) =>
        {
            playlists.AddSong(id, songId);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Operator);

        app.MapDelete("/api/playlists/{id:long}", (long id, PlaylistRepository playlists) =>
        {
            playlists.Delete(id);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Operator);

        app.MapPost("/api/playlists/{id:long}/queue", (long id, PlayPlaylistBody body, HttpContext context, PlaylistRepository playlists, QueueRepository queue) =>
        {
            if (playlists.Find(id) is not { } found)
            {
                return ApiErrors.NotFound("Essa lista não existe mais.");
            }

            var device = context.RequireDevice();
            var songs = found.Songs.Where(s => s.Available).Select(s => s.Id).ToArray();
            if (body.Shuffle == true)
            {
                Random.Shared.Shuffle(songs);
            }

            return Guarded(() => queue.AddMany(songs, device.Id, device.Name));
        }).RequireRole(DeviceRole.Operator);
    }

    private static QueueRequest ToRequest(QueueBody body, SettingsStore settings)
    {
        // Um microfone que não existe mais vira "o que estiver livre".
        var microphones = settings.Get<MicrophoneSettings>().Microphones;
        IReadOnlyList<SingerRequest> singers = [.. (body.Singers ?? []).Select(s => microphones.Any(m => m.Id == s.MicrophoneId) ? s : s with { MicrophoneId = null })];
        return new QueueRequest(body.SongId, body.Mode ?? (singers.Count == 2 ? SingingMode.Duet : singers.Count > 2 ? SingingMode.Group : SingingMode.Solo), body.Duet, singers, body.CompetitionId);
    }

    private static IResult? Authorize(QueueRepository queue, long id, HttpContext context)
    {
        var item = queue.Find(id);
        if (item is null)
        {
            return ApiErrors.NotFound("Essa música já saiu da fila.");
        }

        var device = context.RequireDevice();
        return device.Role >= DeviceRole.Operator || item.AddedBy == device.Id
            ? null
            : ApiErrors.Forbidden("Você só pode mudar as músicas que pediu neste aparelho.");
    }

    private static IResult Create(PlaylistRepository playlists, string name, IReadOnlyList<long> songIds)
        => Named(() => Results.Json(new { id = playlists.Create(name, songIds) }, SettingsStore.Json));

    private static IResult Named(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (ArgumentException error)
        {
            return ApiErrors.Invalid(error.Message);
        }
    }

    private static IResult Guarded(Func<object?> action)
    {
        try
        {
            return action() is { } result ? Results.Json(result, SettingsStore.Json) : ApiErrors.NotFound("Essa música já saiu da fila.");
        }
        catch (QueueException error)
        {
            return ApiErrors.Conflict(error.Message);
        }
    }
}
