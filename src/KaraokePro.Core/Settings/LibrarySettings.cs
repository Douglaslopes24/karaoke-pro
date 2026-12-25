using KaraokePro.Core.Library.Import;

namespace KaraokePro.Core.Settings;

public sealed record LibrarySettings : ISettingsSection<LibrarySettings>
{
    public static string SectionName => "library";

    /// <summary>Nulo enquanto ninguém escolheu: o servidor cria uma pasta em Músicas.</summary>
    public IReadOnlyList<LibraryFolder>? Folders { get; init; }

    /// <summary>Percebe músicas novas assim que são copiadas para as pastas.</summary>
    public bool Watch { get; init; } = true;

    /// <summary>Cantigas em domínio público que acompanham o programa.</summary>
    public bool DemoSongs { get; init; } = true;

    public LibrarySettings Normalize() => this with
    {
        Folders = Folders?.Where(f => !string.IsNullOrWhiteSpace(f.Path))
            .Select(f => f with { Path = Path.TrimEndingDirectorySeparator(f.Path.Trim()) })
            .DistinctBy(f => OperatingSystem.IsWindows() ? f.Path.ToUpperInvariant() : f.Path).ToList(),
    };

    // Listas são comparadas pelo conteúdo: salvar a mesma configuração não dispara outra varredura.
    public bool Equals(LibrarySettings? other) => other is not null && Watch == other.Watch && DemoSongs == other.DemoSongs
        && (Folders is null ? other.Folders is null : other.Folders is not null && Folders.SequenceEqual(other.Folders));

    public override int GetHashCode() => HashCode.Combine(Watch, DemoSongs, Folders?.Count);
}
