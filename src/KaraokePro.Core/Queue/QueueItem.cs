using KaraokePro.Core.Competitions;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;

namespace KaraokePro.Core.Queue;

public enum SingingMode
{
    Solo,

    /// <summary>Duas pessoas cantam a mesma música juntas, com nota individual e combinada.</summary>
    Duet,

    /// <summary>Duas pessoas cantam a mesma melodia, juntas ou uma depois da outra, e a maior nota vence.</summary>
    Duel,

    /// <summary>Várias pessoas no mesmo microfone: uma nota para o grupo.</summary>
    Group,
}

/// <summary>Como duas pessoas cantam a mesma música.</summary>
public enum DuetKind
{
    /// <summary>As vozes se revezam, conforme as partes escritas na referência.</summary>
    Alternating,

    /// <summary>As duas cantam a mesma melodia ao mesmo tempo.</summary>
    Together,

    /// <summary>Cada uma tem a própria melodia.</summary>
    Parts,

    /// <summary>Só no duelo: a música toca duas vezes e cada uma a canta inteira. Basta um microfone.</summary>
    Turns,
}

public sealed record Singer(Participant Participant, string? MicrophoneId);

public sealed record QueueItem
{
    public required long Id { get; init; }

    public required SongSummary Song { get; init; }

    public required SingingMode Mode { get; init; }

    public DuetKind? Duet { get; init; }

    public required IReadOnlyList<Singer> Singers { get; init; }

    /// <summary>Para qual competição esta apresentação vale, se ela ainda está aberta.</summary>
    public CompetitionName? Competition { get; init; }

    /// <summary>Aparelho que pediu; o convidado só mexe no que é dele.</summary>
    public required string AddedBy { get; init; }

    public required string AddedByName { get; init; }

    public required DateTimeOffset AddedAt { get; init; }
}

/// <summary>Um pedido novo para a fila.</summary>
public sealed record QueueRequest(long SongId, SingingMode Mode, DuetKind? Duet, IReadOnlyList<SingerRequest> Singers, long? CompetitionId = null);

public sealed record SingerRequest(long ParticipantId, string? MicrophoneId = null);
