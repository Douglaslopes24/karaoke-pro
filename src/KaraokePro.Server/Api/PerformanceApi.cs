using KaraokePro.Core.Devices;
using KaraokePro.Core.Performances;
using KaraokePro.Scoring;
using KaraokePro.Server.Performances;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

/// <summary>As apresentações, a comparação de cada uma com a melodia e a conferência da nota.</summary>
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

        app.MapGet("/api/performances/{id:long}/analysis", (long id, PerformanceRepository performances) =>
        {
            if (performances.Find(id) is not { } performance || performances.Analysis(id) is not { } data)
            {
                return ApiErrors.NotFound("Esta apresentação não tem análise.");
            }

            var analysis = AnalysisFile.Read(data);
            return Results.Ok(PerformanceViews.Analysis(analysis, Scorer.Score(analysis), performance.Engine));
        }).RequireRole(DeviceRole.Guest, allowDisplay: true);

        app.MapPost("/api/performances/{id:long}/verify", (long id, PerformanceRepository performances) =>
        {
            if (performances.Find(id) is not { } performance || performances.Analysis(id) is not { } data)
            {
                return ApiErrors.NotFound("Esta apresentação não tem análise.");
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
}
