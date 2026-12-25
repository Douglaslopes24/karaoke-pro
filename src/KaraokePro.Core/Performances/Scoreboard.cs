using KaraokePro.Core.Library;
using KaraokePro.Core.People;

namespace KaraokePro.Core.Performances;

/// <summary>De quando são as notas de um ranking.</summary>
public enum RankingPeriod
{
    /// <summary>A festa de agora: passa da meia-noite e vai até as seis da manhã.</summary>
    Night,

    /// <summary>Os últimos trinta dias.</summary>
    Month,
    All,
}

public static class RankingPeriods
{
    private const int NightEndsAt = 6;
    private const int MonthDays = 30;

    /// <param name="now">Na hora local do computador.</param>
    /// <returns>Nulo conta desde sempre.</returns>
    public static DateTimeOffset? Since(this RankingPeriod period, DateTimeOffset now)
    {
        var morning = new DateTimeOffset(now.Date.AddHours(NightEndsAt), now.Offset);
        return period switch
        {
            RankingPeriod.Night => now < morning ? morning.AddDays(-1) : morning,
            RankingPeriod.Month => now.AddDays(-MonthDays),
            _ => null,
        };
    }
}

/// <summary>Pelo que um ranking é ordenado.</summary>
public enum RankingOrder
{
    /// <summary>A maior nota.</summary>
    Best,

    /// <summary>A média das notas.</summary>
    Average,

    /// <summary>Duelos vencidos.</summary>
    Duels,
}

/// <param name="Position">Quem empata divide a posição.</param>
/// <param name="Scores">Quantas notas contaram.</param>
/// <param name="Duels">Duelos em que os dois tiveram nota.</param>
public sealed record RankedSinger(int Position, Participant Participant, int Scores, double Best, double Average, int Duels, int Wins);

/// <summary>A maior nota de alguém numa música.</summary>
public sealed record SongMark(Participant Participant, double Total, long PerformanceId, DateTimeOffset SungAt);

/// <param name="IsRecord">Também é a maior nota da casa nesta música.</param>
public sealed record PersonMark(SongSummary Song, double Total, long PerformanceId, DateTimeOffset SungAt, bool IsRecord);

/// <summary>Tudo o que uma pessoa já fez no palco.</summary>
public sealed record Profile
{
    public required Participant Participant { get; init; }

    /// <summary>Quantas vezes cantou, com ou sem nota.</summary>
    public required int Performances { get; init; }

    /// <summary>Quantas músicas diferentes.</summary>
    public required int Songs { get; init; }

    public required DateTimeOffset? LastSungAt { get; init; }

    /// <summary>A linha dela no ranking de sempre, pela maior nota; nula enquanto nenhuma nota contou.</summary>
    public required RankedSinger? Ranking { get; init; }

    /// <summary>Quantas pessoas estão nesse ranking.</summary>
    public required int Ranked { get; init; }

    /// <summary>A média de cada parte da nota.</summary>
    public required Criteria? Criteria { get; init; }

    /// <summary>As últimas notas, da mais antiga para a mais nova.</summary>
    public required IReadOnlyList<PersonMark> Recent { get; init; }

    /// <summary>As melhores músicas dela, uma nota de cada.</summary>
    public required IReadOnlyList<PersonMark> Marks { get; init; }
}
