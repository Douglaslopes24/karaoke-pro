using KaraokePro.Core.People;

namespace KaraokePro.Core.Competitions;

public enum CompetitionKind
{
    /// <summary>Pontos corridos: cada um canta o mesmo número de músicas, e as notas se somam.</summary>
    League,

    /// <summary>Mata-mata: duelos, e quem vence segue até a final.</summary>
    Knockout,
}

/// <summary>O bastante para dizer para o que uma apresentação vale.</summary>
public sealed record CompetitionName(long Id, string Name);

public sealed record Competition
{
    public required long Id { get; init; }

    public required string Name { get; init; }

    public required CompetitionKind Kind { get; init; }

    /// <summary>Nos pontos corridos, quantas músicas cada um canta.</summary>
    public required int SongsEach { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Nulo enquanto está valendo.</summary>
    public required DateTimeOffset? EndedAt { get; init; }

    /// <summary>A classificação dos pontos corridos; vazia no mata-mata.</summary>
    public required IReadOnlyList<Standing> Standings { get; init; }

    /// <summary>A chave do mata-mata, da primeira fase à final; vazia nos pontos corridos.</summary>
    public required IReadOnlyList<IReadOnlyList<Match>> Rounds { get; init; }

    /// <summary>Quem venceu, depois que ela acaba; mais de um se terminou empatada.</summary>
    public IReadOnlyList<Participant> Champions => EndedAt is null ? []
        : Kind == CompetitionKind.League ? [.. Standings.Where(s => s is { Position: 1, Points: > 0 }).Select(s => s.Participant)]
        : Rounds[^1][0].Winner is { } winner ? [winner]
        : [];
}

/// <param name="Position">Quem tem os mesmos pontos divide a posição.</param>
/// <param name="Scores">As que contaram, na ordem em que foram cantadas.</param>
public sealed record Standing(int Position, Participant Participant, double Points, IReadOnlyList<CountedScore> Scores);

public sealed record CountedScore(long PerformanceId, string Title, double Total);

/// <summary>Um confronto do mata-mata. Quem ainda depende de outro confronto fica nulo.</summary>
/// <param name="WinnerId">Quem segue. Com um só inscrito no lugar de dois, ele folga e já segue.</param>
/// <param name="PerformanceId">O duelo que decidiu; nulo quando foi decidido fora do palco.</param>
/// <param name="Totals">As notas do duelo, na ordem de <paramref name="First"/> e <paramref name="Second"/>.</param>
public sealed record Match(Participant? First, Participant? Second, long? WinnerId, long? PerformanceId, IReadOnlyList<double?> Totals)
{
    /// <summary>Os dois já se conhecem e falta cantar.</summary>
    public bool IsOpen => First is not null && Second is not null && WinnerId is null;

    internal Participant? Winner => WinnerId is null ? null : First?.Id == WinnerId ? First : Second;

    public bool IsBetween(long one, long other) => (First?.Id, Second?.Id) == (one, other) || (First?.Id, Second?.Id) == (other, one);
}
