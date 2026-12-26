namespace KaraokePro.Core.Settings;

/// <summary>O assistente inicial do painel.</summary>
public sealed record SetupSettings : ISettingsSection<SetupSettings>
{
    public static string SectionName => "setup";

    /// <summary>Já foi até o fim, ou alguém preferiu seguir sem ele: não abre mais sozinho.</summary>
    public bool IsDone { get; init; }

    public SetupSettings Normalize() => this;
}
