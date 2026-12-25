using KaraokePro.Core.Competitions;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Queue;

namespace KaraokePro.Core.Performances;

public enum Confidence
{
    Reliable,

    /// <summary>Há nota, mas algo atrapalhou: ela não entra em recordes nem em rankings.</summary>
    Flagged,

    /// <summary>Não há como dar uma nota honesta. Os motivos dizem por quê.</summary>
    Unreliable,
}

public enum ScoreIssue
{
    /// <summary>A voz quase não apareceu no microfone.</summary>
    TooLittleVoice,

    /// <summary>Faltou som do microfone em parte das notas.</summary>
    MissingSound,

    /// <summary>O som chegou estourado.</summary>
    Distorted,

    /// <summary>Parte da música não tocou.</summary>
    SongSkipped,

    /// <summary>Um trecho da música foi tocado e cantado de novo.</summary>
    SongRepeated,
}

/// <summary>Por que uma apresentação não foi avaliada.</summary>
public enum UnscoredReason
{
    /// <summary>A pontuação estava desligada.</summary>
    Disabled,

    /// <summary>A música não tem uma melodia de referência confiável.</summary>
    NoReference,

    /// <summary>Não havia microfone pronto.</summary>
    NoMicrophone,

    /// <summary>A música parou antes da última nota.</summary>
    Interrupted,
}

/// <summary>As quatro partes da nota, de 0 a 100.</summary>
/// <param name="Pitch">Afinação: quão perto do tom a voz ficou enquanto cantava.</param>
/// <param name="Accuracy">Precisão: quantas das notas da melodia foram acertadas.</param>
/// <param name="Rhythm">Ritmo: entradas, trocas de nota e fins de frase na hora certa; nulo quando houve poucas para julgar.</param>
/// <param name="Continuity">Continuidade: frases inteiras e notas longas firmes.</param>
public sealed record Criteria(double Pitch, double Accuracy, double? Rhythm, double Continuity);

/// <summary>O resultado de um microfone. As medidas que levaram a ele ficam guardadas à parte.</summary>
public record VoiceResult
{
    /// <summary>De 0 a 100, com uma casa; nulo quando não há nota confiável a dar.</summary>
    public required double? Total { get; init; }

    public required Criteria Criteria { get; init; }

    /// <summary>
    /// Quanto da melodia apareceu na voz, de 0 a 1. Abaixo de 0,8 a nota cai na mesma proporção: ninguém
    /// ganha pontos por acertar três notas e calar no resto, nem por entrar na hora certa cantando outra coisa.
    /// </summary>
    public required double Coverage { get; init; }

    public required Confidence Confidence { get; init; }

    public required IReadOnlyList<ScoreIssue> Issues { get; init; }
}

/// <param name="Voice">Em qual resultado esta pessoa está; quem divide o microfone divide a nota. Nulo sem avaliação.</param>
public sealed record PerformanceSinger(Participant Participant, int? Voice);

/// <summary>Uma marca que caiu.</summary>
public enum RecordKind
{
    /// <summary>A maior nota já tirada nesta música, por quem quer que seja.</summary>
    Song,

    /// <summary>A maior nota da pessoa, em qualquer música.</summary>
    Personal,

    /// <summary>A maior nota da pessoa nesta música.</summary>
    PersonalInSong,
}

/// <param name="Voice">Em qual resultado; só há marca quando ele é de uma pessoa só.</param>
/// <param name="Previous">A nota que era a maior.</param>
/// <param name="Holder">De quem ela era.</param>
public sealed record BrokenRecord(int Voice, RecordKind Kind, double Previous, Participant Holder);

/// <summary>Uma música cantada.</summary>
public sealed record Performance
{
    public required long Id { get; init; }

    public required SongSummary Song { get; init; }

    public required SingingMode Mode { get; init; }

    public required DuetKind? Duet { get; init; }

    public required DateTimeOffset SungAt { get; init; }

    public required IReadOnlyList<PerformanceSinger> Singers { get; init; }

    /// <summary>Um por microfone avaliado; vazio quando não houve avaliação.</summary>
    public required IReadOnlyList<VoiceResult> Voices { get; init; }

    /// <summary>A nota da dupla num dueto com dois microfones.</summary>
    public required double? Combined { get; init; }

    public required UnscoredReason? Unscored { get; init; }

    /// <summary>Quem venceu o duelo; nulo fora dele, no empate ou quando falta uma das notas.</summary>
    public int? Winner => Mode == SingingMode.Duel && Voices is [{ Total: { } first }, { Total: { } second }] && first != second ? (first > second ? 0 : 1) : null;

    /// <summary>Versão da conta que deu a nota.</summary>
    public required int Engine { get; init; }

    /// <summary>Para qual competição valeu.</summary>
    public CompetitionName? Competition { get; init; }

    /// <summary>As marcas que caíram naquela hora, no máximo uma por voz: a mais importante.</summary>
    public IReadOnlyList<BrokenRecord> Records { get; init; } = [];
}

/// <summary>Uma apresentação que acabou de terminar.</summary>
public sealed record PerformanceDraft
{
    public required long SongId { get; init; }

    public required SingingMode Mode { get; init; }

    public required DuetKind? Duet { get; init; }

    /// <summary>Quem cantou, na ordem, e em qual das vozes.</summary>
    public required IReadOnlyList<(long ParticipantId, int? Voice)> Singers { get; init; }

    public required IReadOnlyList<VoiceResult> Voices { get; init; }

    public required double? Combined { get; init; }

    public required UnscoredReason? Unscored { get; init; }

    public required int Engine { get; init; }

    public long? CompetitionId { get; init; }

    /// <summary>O que permite refazer a conta.</summary>
    public required byte[]? Analysis { get; init; }
}
