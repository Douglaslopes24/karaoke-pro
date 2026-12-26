using KaraokePro.Core.Media;

namespace KaraokePro.Core.Settings;

/// <summary>Como a televisão mostra a festa.</summary>
public sealed record ScreenSettings : ISettingsSection<ScreenSettings>
{
    public static string SectionName => "screen";

    /// <summary>Tamanho da letra em relação ao normal, em porcento.</summary>
    public int LyricsSize { get; init; } = 100;

    /// <summary>Borda livre, em porcento da tela: muitas televisões cortam as beiradas da imagem.</summary>
    public int Margin { get; init; }

    /// <summary>Quanto a televisão demora para mostrar a imagem depois que o PC a envia. A imagem sai adiantada nessa medida.</summary>
    public int PictureLagMs { get; init; }

    public ScreenSettings Normalize() => this with
    {
        LyricsSize = Math.Clamp(LyricsSize, 70, 130),
        Margin = Math.Clamp(Margin, 0, 8),
        PictureLagMs = Math.Clamp(PictureLagMs, 0, 500),
    };
}

/// <summary>O que a última televisão ligada sabia mostrar: os vídeos já ficam prontos antes de ela conectar.</summary>
public sealed record KnownScreen : ISettingsSection<KnownScreen>
{
    public static string SectionName => "screen-codecs";

    public static bool AppliesAtOnce => true;

    public VideoCodecs Plays { get; init; } = VideoPlan.Baseline;

    public KnownScreen Normalize() => this;
}
