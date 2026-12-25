using KaraokePro.Core.Competitions;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

public sealed record CompetitionBody(string Name, CompetitionKind Kind, int? SongsEach, IReadOnlyList<long>? Participants);

public sealed record CompetitionChange(string? Name, bool? Ended);

public sealed record EntryBody(long ParticipantId);

public sealed record WinnerBody(long? WinnerId);

/// <summary>Competições. Todos acompanham; criar e mudar é com os operadores.</summary>
internal static class CompetitionApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/competitions", (CompetitionRepository competitions, int offset = 0, int limit = 20) => competitions.List(offset, limit)).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/competitions/{id:long}", (long id, CompetitionRepository competitions) => Guarded(() => competitions.Find(id))).RequireRole(DeviceRole.Guest);

        app.MapPost("/api/competitions", (CompetitionBody body, CompetitionRepository competitions)
            => Guarded(() => competitions.Create(body.Name, body.Kind, body.SongsEach ?? 1, body.Participants ?? []))).RequireRole(DeviceRole.Operator);

        app.MapPatch("/api/competitions/{id:long}", (long id, CompetitionChange body, CompetitionRepository competitions) => Guarded(() =>
        {
            var renamed = body.Name is { } name ? competitions.Rename(id, name) : null;
            return body.Ended is { } ended ? competitions.SetEnded(id, ended) : renamed ?? competitions.Find(id);
        })).RequireRole(DeviceRole.Operator);

        app.MapDelete("/api/competitions/{id:long}", (long id, CompetitionRepository competitions)
            => competitions.Delete(id) ? Results.NoContent() : NotFound()).RequireRole(DeviceRole.Operator);

        app.MapPost("/api/competitions/{id:long}/entries", (long id, EntryBody body, CompetitionRepository competitions)
            => Guarded(() => competitions.Enroll(id, body.ParticipantId))).RequireRole(DeviceRole.Operator);

        app.MapDelete("/api/competitions/{id:long}/entries/{participant:long}", (long id, long participant, CompetitionRepository competitions)
            => Guarded(() => competitions.Withdraw(id, participant))).RequireRole(DeviceRole.Operator);

        app.MapPut("/api/competitions/{id:long}/matches/{round:int}/{slot:int}", (long id, int round, int slot, WinnerBody body, CompetitionRepository competitions)
            => Guarded(() => competitions.Decide(id, round, slot, body.WinnerId))).RequireRole(DeviceRole.Operator);
    }

    private static IResult Guarded(Func<Competition?> action)
    {
        try
        {
            return action() is { } competition ? Results.Json(competition, SettingsStore.Json) : NotFound();
        }
        catch (CompetitionException error)
        {
            return ApiErrors.Conflict(error.Message);
        }
    }

    private static IResult NotFound() => ApiErrors.NotFound("Essa competição não existe mais.");
}
