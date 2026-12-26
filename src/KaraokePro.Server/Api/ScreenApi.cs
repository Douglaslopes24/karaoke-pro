using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Media;
using KaraokePro.Core.Queue;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Library;
using KaraokePro.Server.Security;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Api;

/// <param name="Plays">Nomes de <see cref="VideoCodecs"/>; os que o servidor não conhece são ignorados.</param>
public sealed record ScreenBody(IReadOnlyList<string> Plays);

public sealed record VideoProblemBody(long Take, string? Message);

/// <summary>O que é só da televisão: letra, vídeo e ajustes da tela.</summary>
internal static class ScreenApi
{
    private const int WallPosters = 36;

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/screen", (ScreenBody body, HttpContext context, Screens screens) =>
        {
            var plays = body.Plays.Aggregate(VideoCodecs.None, (all, name) => Enum.TryParse<VideoCodecs>(name, ignoreCase: true, out var codec) ? all | codec : all);
            screens.Introduce(context.RequireDevice().Id, plays);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Admin, allowDisplay: true);

        app.MapPut("/api/screen/sync-test", (SwitchBody body, SyncTest test) =>
        {
            if (!body.Enabled)
            {
                test.Stop();
                return Results.NoContent();
            }

            try
            {
                test.Start();
                return Results.NoContent();
            }
            catch (StageException error)
            {
                return ApiErrors.Conflict(error.Message);
            }
        }).RequireRole(DeviceRole.Admin);

        app.MapGet("/api/screen/wall", (SongRepository songs) =>
        {
            // Os cartazes da tela de espera: os mais cantados da casa e os que chegaram por último.
            var popular = songs.Search(new SongQuery { Sort = SongSort.Popular, Limit = WallPosters }).Items.Where(s => s.PlayCount > 0);
            var added = songs.Search(new SongQuery { Sort = SongSort.Added, Limit = WallPosters }).Items;
            return popular.Concat(added).DistinctBy(s => s.Id).Take(WallPosters).Select(s => new { s.Id, s.Title, s.Artist, s.Cover });
        }).RequireRole(DeviceRole.Operator, allowDisplay: true);

        app.MapGet("/api/stage/sheet", (SongSheets sheets, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return sheets.Current() is { } sheet ? Results.Json(sheet, SettingsStore.Json) : Results.NoContent();
        }).RequireRole(DeviceRole.Operator, allowDisplay: true);

        app.MapPost("/api/stage/video-problem", (VideoProblemBody body, StageService stage, SongRepository songs, VideoStore videos, SongPreparer preparer, ILogger<VideoStore> log) =>
        {
            var state = stage.State;
            if (state.Take == body.Take && state.Item is { } item && songs.Media(item.Song.Id) is { } media)
            {
                log.LogWarning("A televisão não mostrou o vídeo de {Title}: {Message}", item.Song.Title, body.Message);
                if (videos.Reject(media))
                {
                    preparer.Wake();
                }
            }

            return Results.NoContent();
        }).RequireRole(DeviceRole.Admin, allowDisplay: true);

        app.MapGet("/media/songs/{id:long}/video", (long id, SongRepository songs, VideoStore videos, HttpContext context) =>
            songs.Media(id) is { } media && videos.State(media) is { Status: VideoStatus.Ready } video
                ? File(context, video.Path, video.ContentType)
                : ApiErrors.NotFound("O vídeo ainda não está pronto.")).RequireRole(DeviceRole.Operator, allowDisplay: true);

        app.MapGet("/media/songs/{id:long}/cdg", (long id, SongRepository songs, HttpContext context) =>
            songs.Media(id)?.Find(SongFileRole.Cdg) is { } cdg
                ? File(context, cdg.Path, "application/octet-stream")
                : ApiErrors.NotFound("Esta música não tem imagens CD+G.")).RequireRole(DeviceRole.Operator, allowDisplay: true);

        app.MapGet("/api/library/prepared", (VideoStore videos) => View(videos)).RequireRole(DeviceRole.Admin);
        app.MapDelete("/api/library/prepared", (VideoStore videos, QueueRepository queue, SongRepository songs) =>
        {
            videos.Clear([.. new[] { queue.OnStage() }.Concat(queue.Waiting()).OfType<QueueItem>().Select(i => songs.Media(i.Song.Id)).OfType<SongMedia>()]);
            return View(videos);
        }).RequireRole(DeviceRole.Admin);
    }

    private static object View(VideoStore videos)
    {
        var (files, bytes) = videos.Usage();
        return new { files, bytes };
    }

    private static IResult File(HttpContext context, string path, string type)
    {
        if (!System.IO.File.Exists(path))
        {
            return ApiErrors.NotFound("O arquivo não está mais no lugar.");
        }

        // O endereço leva a versão do arquivo: pode ficar guardado enquanto a festa durar.
        context.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.File(path, type, lastModified: System.IO.File.GetLastWriteTimeUtc(path), enableRangeProcessing: true);
    }
}
