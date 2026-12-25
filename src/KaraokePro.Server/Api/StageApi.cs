using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Security;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Api;

public sealed record SeekBody(double PositionMs);

public sealed record StartBody(long ItemId);

public sealed record SkipBody(long? Take);

public sealed record VolumeBody(int? Music, int? Guide);

/// <summary>Reprodução e volume, comandados pelos operadores.</summary>
internal static class StageApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/stage", (StageService stage) => stage.State).RequireRole(DeviceRole.Guest, allowDisplay: true);
        app.MapPost("/api/stage/play", (StageService stage) => Run(stage.PlayAsync())).RequireRole(DeviceRole.Operator);
        app.MapPost("/api/stage/start", (StartBody body, StageService stage) => Run(stage.StartAsync(body.ItemId))).RequireRole(DeviceRole.Operator);
        app.MapPost("/api/stage/pause", (StageService stage) => Run(stage.PauseAsync())).RequireRole(DeviceRole.Operator);
        app.MapPost("/api/stage/skip", (SkipBody body, StageService stage) => Run(stage.SkipAsync(body.Take))).RequireRole(DeviceRole.Operator);
        app.MapPost("/api/stage/restart", (StageService stage) => Run(stage.RestartAsync())).RequireRole(DeviceRole.Operator);
        app.MapPost("/api/stage/seek", (SeekBody body, StageService stage) => Run(stage.SeekAsync(body.PositionMs))).RequireRole(DeviceRole.Operator);
        app.MapPost("/api/stage/stop", (StageService stage) => Run(stage.InterruptAsync())).RequireRole(DeviceRole.Operator);

        app.MapPut("/api/sound/volume", (VolumeBody body, SettingsStore settings) =>
        {
            var updated = settings.Update<SoundSettings>(s => s with { MusicVolume = body.Music ?? s.MusicVolume, GuideVolume = body.Guide ?? s.GuideVolume });
            return new VolumeBody(updated.MusicVolume, updated.GuideVolume);
        }).RequireRole(DeviceRole.Operator);

        app.MapPost("/api/sound/test", (AudioOutput output) =>
        {
            _ = TestChime.PlayAsync(output);
            return Results.NoContent();
        }).RequireRole(DeviceRole.Admin);
    }

    private static async Task<IResult> Run(Task command)
    {
        try
        {
            await command;
            return Results.NoContent();
        }
        catch (StageException error)
        {
            return ApiErrors.Conflict(error.Message);
        }
    }
}
