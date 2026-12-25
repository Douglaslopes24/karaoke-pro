namespace KaraokePro.Scoring;

/// <summary>Uma voz e o que se esperava dela.</summary>
/// <param name="IsDelayMeasured">O atraso deste microfone foi medido; se não, ele é procurado na própria voz, com mais folga.</param>
public sealed record AnalyzedVoice(Lane Lane, VoiceTrack Track, bool IsDelayMeasured);

/// <summary>
/// Tudo de que a nota depende: a melodia de cada um, o que cada microfone mediu e as regras. Guardado,
/// permite refazer a conta e chegar ao mesmo resultado, mesmo que a música mude ou saia da biblioteca.
/// </summary>
/// <param name="TuningCents">Quanto a gravação está afinada acima de lá 440 Hz: canta-se com ela, não com o diapasão.</param>
public sealed record Analysis(IReadOnlyList<AnalyzedVoice> Voices, double TuningCents, ScoringSettings Rules)
{
    /// <summary>A letra que estava na tela, linha por linha. Não entra na conta: serve para mostrar o que foi cantado.</summary>
    public IReadOnlyList<string> Verses { get; init; } = [];

    /// <summary>Cada voz cantou a música inteira na sua vez: enquanto uma cantava, a outra esperava.</summary>
    public bool InTurns { get; init; }

    /// <summary>A outra voz, se ela soava ao mesmo tempo e podia chegar de longe a este microfone.</summary>
    public AnalyzedVoice? HeardWith(int voice) => Voices.Count == 2 && !InTurns ? Voices[1 - voice] : null;
}
