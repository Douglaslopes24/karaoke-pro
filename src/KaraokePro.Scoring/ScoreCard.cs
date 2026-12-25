using KaraokePro.Core.Music;
using KaraokePro.Core.Performances;

namespace KaraokePro.Scoring;

/// <summary>Como uma nota da melodia foi cantada.</summary>
/// <param name="IsHeard">Falso se não havia som do microfone, ou se a música não passou por aqui.</param>
/// <param name="Sung">Quanto da nota teve voz, de 0 a 1.</param>
/// <param name="Hit">Quanto da nota foi cantado na altura certa, de 0 a 1.</param>
/// <param name="Cents">Quanto a voz ficou acima ou abaixo do tom, em centésimos de semitom; nulo sem voz.</param>
/// <param name="OnsetMs">Quanto a voz entrou atrasada ou adiantada; nulo quando a entrada não pode ser medida.</param>
public readonly record struct NoteScore(MelodyNote Note, bool IsHeard, double Sung, double Hit, double? Cents, double? OnsetMs);

/// <summary>Uma linha da letra que já terminou, de 0 a 100.</summary>
public readonly record struct LineScore(int Line, double StartMs, double EndMs, double Score);

/// <summary>O resultado de uma voz, nota por nota. Durante a música vale para o que já passou.</summary>
public sealed record ScoreCard : VoiceResult
{
    public required IReadOnlyList<NoteScore> Notes { get; init; }

    public required IReadOnlyList<LineScore> Lines { get; init; }

    /// <summary>Atraso constante encontrado na voz e descontado antes da comparação.</summary>
    public required double AlignmentMs { get; init; }

    /// <summary>Quanta melodia foi avaliada, para juntar as vozes de um dueto na proporção do que cada uma cantou.</summary>
    public required double Weight { get; init; }
}
