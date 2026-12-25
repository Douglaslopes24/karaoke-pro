namespace KaraokePro.Core.Settings;

/// <summary>Como a festa anda.</summary>
public sealed record StageSettings : ISettingsSection<StageSettings>
{
    public static string SectionName => "stage";

    /// <summary>Depois de uma música, a próxima da fila começa sozinha.</summary>
    public bool AutoPlay { get; init; } = true;

    /// <summary>Tempo para quem vai cantar pegar o microfone.</summary>
    public int AnnounceSeconds { get; init; } = 10;

    /// <summary>Tempo do resultado na televisão antes de seguir.</summary>
    public int ResultsSeconds { get; init; } = 18;

    public StageSettings Normalize() => this with
    {
        AnnounceSeconds = Math.Clamp(AnnounceSeconds, 0, 120),
        ResultsSeconds = Math.Clamp(ResultsSeconds, 0, 120),
    };
}
