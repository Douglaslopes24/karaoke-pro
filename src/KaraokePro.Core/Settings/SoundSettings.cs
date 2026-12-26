namespace KaraokePro.Core.Settings;

/// <summary>Saída de som e volumes.</summary>
public sealed record SoundSettings : ISettingsSection<SoundSettings>
{
    public static string SectionName => "sound";

    public static bool AppliesAtOnce => true;

    /// <summary>Nulo acompanha a saída padrão do Windows.</summary>
    public string? OutputDevice { get; init; }

    /// <summary>Nome da saída escolhida, para mostrar quando ela não está conectada.</summary>
    public string? OutputName { get; init; }

    public bool Exclusive { get; init; }

    public int BufferMs { get; init; } = 30;

    /// <summary>Atraso depois da placa: televisão, receiver ou caixa Bluetooth.</summary>
    public int OutputDelayMs { get; init; }

    /// <summary>De 0 a 100, em passos que o ouvido percebe como iguais.</summary>
    public int MusicVolume { get; init; } = 80;

    /// <summary>Volume da melodia guia nos arquivos MIDI.</summary>
    public int GuideVolume { get; init; } = 100;

    /// <summary>Deixa todas as músicas com o mesmo volume percebido.</summary>
    public bool EvenVolume { get; init; } = true;

    public SoundSettings Normalize() => this with
    {
        OutputDevice = string.IsNullOrWhiteSpace(OutputDevice) ? null : OutputDevice,
        OutputName = string.IsNullOrWhiteSpace(OutputDevice) ? null : OutputName,
        BufferMs = Math.Clamp(BufferMs, 6, 200),
        OutputDelayMs = Math.Clamp(OutputDelayMs, 0, 1000),
        MusicVolume = Math.Clamp(MusicVolume, 0, 100),
        GuideVolume = Math.Clamp(GuideVolume, 0, 100),
    };
}
