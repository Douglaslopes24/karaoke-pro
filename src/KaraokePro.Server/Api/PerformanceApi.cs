using KaraokePro.Core.Devices;
using KaraokePro.Core.Performances;
using KaraokePro.Scoring;
using KaraokePro.Server.Performances;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

/// <param name="Participants">Na ordem em que cantaram, a mesma quantidade de pessoas.</param>
public sealed record SungByBody(IReadOnlyList<long>? Participants);

/// <summary>As apresentações, a comparação de cada uma com a melodia, a conferência da nota e o ranking.</summary>
internal static class PerformanceApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/stage/melody", (PerformanceJudge judge) => judge.Melody is var (take, lanes) ? Results.Ok(PerformanceViews.Melody(take, lanes)) : Results.NoContent())
            .RequireRole(DeviceRole.Guest, allowDisplay: true);

        app.MapGet("/api/performances", (PerformanceRepository performances, long? participant, long? song, int offset = 0, int limit = 50)
            => performances.List(new PerformanceQuery(participant, song, offset, limit))).RequireRole(DeviceRole.Guest);

        app.MapGet("/api/performances/{id:long}", (long id, PerformanceRepository performances)
            => performances.Find(id) is { } performance ? Results.Ok(performance) : NotFound()).RequireRole(DeviceRole.Guest, allowDisplay: true);

        app.MapDelete("/api/performances/{id:long}", (long id, PerformanceRepository performances)
            => performances.Delete(id) ? Results.NoContent() : NotFound()).RequireRole(DeviceRole.Operator);

        app.MapPut("/api/performances/{id:long}/singers", (long id, SungByBody body, PerformanceRepository performances) =>
        {
            try
            {
                return performances.SetSingers(id, body.Participants ?? []) is { } performance ? Results.Ok(performance) : NotFound();
            }
            catch (PerformanceException error)
            {
                return ApiErrors.Conflict(error.Message);
            }
        }).RequireRole(DeviceRole.Operator);

        app.MapGet("/api/ranking", (ScoreboardRepository scoreboard, TimeProvider time, Choice<RankingPeriod>? period, Choice<RankingOrder>? by) =>
        {
            var since = (period?.Value ?? RankingPeriod.Night).Since(time.GetLocalNow());
            return new { since, singers = scoreboard.Ranking(by?.Value ?? RankingOrder.Best, since) };
        }).RequireRole(DeviceRole.Guest, allowDisplay: true);

        app.MapGet("/api/performances/{id:long}/analysis", (long id, PerformanceRepository performances) =>
        {
            if (performances.Find(id) is not { } performance || performances.Analysis(id) is not { } data)
            {
                return NoDetails(performances.Find(id));
            }

            var analysis = AnalysisFile.Read(data);
            return Results.Ok(PerformanceViews.Analysis(analysis, Scorer.Score(analysis), performance.Engine));
        }).RequireRole(DeviceRole.Guest, allowDisplay: true);

        app.MapPost("/api/performances/{id:long}/verify", (long id, PerformanceRepository performances) =>
        {
            if (performances.Find(id) is not { } performance || performances.Analysis(id) is not { } data)
            {
                return NoDetails(performances.Find(id));
            }

            var cards = Scorer.Score(AnalysisFile.Read(data));
            return Results.Ok(new
            {
                matches = cards.Count == performance.Voices.Count && cards.Zip(performance.Voices).All(p => p.First.Total == p.Second.Total && p.First.Criteria == p.Second.Criteria),
                engine = new { stored = performance.Engine, current = Scorer.Version },
                voices = cards.Select(c => new { c.Total, c.Criteria }),
            });
        }).RequireRole(DeviceRole.Operator);
    }

    private static IResult NotFound() => ApiErrors.NotFound("Esta apresentação não existe.");

    private static IResult NoDetails(Performance? performance) => ApiErrors.NotFound(performance is { Voices.Count: > 0 }
        ? "O detalhe desta apresentação é antigo e não está mais guardado. A nota continua valendo."
        : "Esta apresentação não tem análise.");
}
