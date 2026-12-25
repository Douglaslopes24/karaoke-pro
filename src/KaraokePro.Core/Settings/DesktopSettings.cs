namespace KaraokePro.Core.Settings;

/// <summary>Janelas do karaokê neste PC.</summary>
public sealed record DesktopSettings : ISettingsSection<DesktopSettings>
{
    public static string SectionName => "desktop";

    /// <summary>Abre a tela da televisão sozinha quando houver um segundo monitor.</summary>
    public bool OpenTvAutomatically { get; init; } = true;

    /// <summary>Monitor da televisão. Nulo escolhe o primeiro que não seja o principal.</summary>
    public string? TvScreen { get; init; }

    /// <summary>Impede que o Windows apague a tela ou suspenda enquanto a televisão está aberta.</summary>
    public bool KeepAwake { get; init; } = true;

    public DesktopSettings Normalize() => this with { TvScreen = string.IsNullOrWhiteSpace(TvScreen) ? null : TvScreen };
}
