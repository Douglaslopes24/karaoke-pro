using KaraokePro.Core.Music;

namespace KaraokePro.Scoring;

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

/// <summary>As quatro partes da nota, de 0 a 100.</summary>
/// <param name="Pitch">Afinação: quão perto do tom a voz ficou enquanto cantava.</param>
/// <param name="Accuracy">Precisão: quantas das notas da melodia foram acertadas.</param>
/// <param name="Rhythm">Ritmo: entradas, trocas de nota e fins de frase na hora certa; nulo quando houve poucas para julgar.</param>
/// <param name="Continuity">Continuidade: frases inteiras e notas longas firmes.</param>
public sealed record Criteria(double Pitch, double Accuracy, double? Rhythm, double Continuity);

/// <summary>Como uma nota da melodia foi cantada.</summary>
/// <param name="IsHeard">Falso se não havia som do microfone, ou se a música não passou por aqui.</param>
/// <param name="Sung">Quanto da nota teve voz, de 0 a 1.</param>
/// <param name="Hit">Quanto da nota foi cantado na altura certa, de 0 a 1.</param>
/// <param name="Cents">Quanto a voz ficou acima ou abaixo do tom, em centésimos de semitom; nulo sem voz.</param>
/// <param name="OnsetMs">Quanto a voz entrou atrasada ou adiantada; nulo quando a entrada não pode ser medida.</param>
public readonly record struct NoteScore(MelodyNote Note, bool IsHeard, double Sung, double Hit, double? Cents, double? OnsetMs);

/// <summary>Uma linha da letra que já terminou, de 0 a 100.</summary>
public readonly record struct LineScore(int Line, double StartMs, double EndMs, double Score);

/// <summary>O resultado de uma voz. Durante a música vale para o que já passou.</summary>
public sealed record ScoreCard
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

    public required IReadOnlyList<NoteScore> Notes { get; init; }

    public required IReadOnlyList<LineScore> Lines { get; init; }

    /// <summary>Atraso constante encontrado na voz e descontado antes da comparação.</summary>
    public required double AlignmentMs { get; init; }

    /// <summary>Quanta melodia foi avaliada, para juntar as vozes de um dueto na proporção do que cada uma cantou.</summary>
    public required double Weight { get; init; }
}
