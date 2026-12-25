namespace KaraokePro.Scoring;

/// <summary>Uma voz e o que se esperava dela.</summary>
/// <param name="IsDelayMeasured">O atraso deste microfone foi medido; se não, ele é procurado na própria voz, com mais folga.</param>
public sealed record AnalyzedVoice(Lane Lane, VoiceTrack Track, bool IsDelayMeasured);

/// <summary>
/// Tudo de que a nota depende, e nada além: a melodia de cada um, o que cada microfone mediu e as regras.
/// Guardado, permite refazer a conta e chegar ao mesmo resultado.
/// </summary>
/// <param name="TuningCents">Quanto a gravação está afinada acima de lá 440 Hz: canta-se com ela, não com o diapasão.</param>
public sealed record Analysis(IReadOnlyList<AnalyzedVoice> Voices, double TuningCents, ScoringSettings Rules);
