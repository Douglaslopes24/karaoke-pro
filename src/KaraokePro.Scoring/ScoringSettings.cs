using KaraokePro.Core.Settings;

namespace KaraokePro.Scoring;

/// <summary>Como a nota é dada e quanto dela aparece na televisão.</summary>
public sealed record ScoringSettings : ISettingsSection<ScoringSettings>
{
    public static string SectionName => "scoring";

    public bool Enabled { get; init; } = true;

    /// <summary>Quanto cada parte pesa na nota. Vale a proporção entre os quatro.</summary>
    public int PitchWeight { get; init; } = 40;

    public int AccuracyWeight { get; init; } = 25;

    public int RhythmWeight { get; init; } = 20;

    public int ContinuityWeight { get; init; } = 15;

    /// <summary>Quanto a voz pode sair do tom e ainda contar como afinada, em centésimos de semitom.</summary>
    public int PitchTolerance { get; init; } = 30;

    /// <summary>Quanto a voz pode entrar antes ou depois e ainda contar como no tempo, em milissegundos.</summary>
    public int RhythmTolerance { get; init; } = 80;

    /// <summary>A faixa de notas, com a voz de quem canta, na televisão.</summary>
    public bool ShowNotes { get; init; } = true;

    /// <summary>A nota subindo e descendo durante a música.</summary>
    public bool ShowLiveScore { get; init; } = true;

    public ScoringSettings Normalize()
    {
        var clean = this with
        {
            PitchWeight = Math.Clamp(PitchWeight, 0, 100),
            AccuracyWeight = Math.Clamp(AccuracyWeight, 0, 100),
            RhythmWeight = Math.Clamp(RhythmWeight, 0, 100),
            ContinuityWeight = Math.Clamp(ContinuityWeight, 0, 100),
            PitchTolerance = Math.Clamp(PitchTolerance, 10, 80),
            RhythmTolerance = Math.Clamp(RhythmTolerance, 30, 250),
        };
        return clean.PitchWeight + clean.AccuracyWeight + clean.RhythmWeight + clean.ContinuityWeight > 0
            ? clean
            : clean with { PitchWeight = 40, AccuracyWeight = 25, RhythmWeight = 20, ContinuityWeight = 15 };
    }
}
