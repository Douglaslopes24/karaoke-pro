namespace KaraokePro.Core.Media;

/// <summary>Formatos de vídeo que uma tela sabe mostrar. "Deep" é a versão de 10 bits por cor.</summary>
[Flags]
public enum VideoCodecs
{
    None = 0,
    H264 = 1,
    Vp8 = 2,
    Vp9 = 4,
    Vp9Deep = 8,
    Av1 = 16,
    Av1Deep = 32,
    Hevc = 64,
    HevcDeep = 128,
}

public enum VideoStep
{
    /// <summary>O arquivo original vai direto para a tela.</summary>
    Direct,

    /// <summary>Só troca a embalagem, sem mexer na imagem: leva segundos.</summary>
    Repack,

    /// <summary>Refaz a imagem num formato que a tela conhece.</summary>
    Convert,
}

/// <summary>O que fazer com um vídeo para a tela conseguir mostrá-lo.</summary>
/// <param name="Codec">O formato que chega à tela.</param>
/// <param name="IsWebM">A embalagem que chega à tela: WebM ou MP4.</param>
public sealed record VideoPlan(VideoStep Step, VideoCodecs Codec, bool IsWebM)
{
    /// <summary>O que o navegador do Windows 10 e 11 abre em qualquer computador.</summary>
    public const VideoCodecs Baseline = VideoCodecs.H264 | VideoCodecs.Vp8 | VideoCodecs.Vp9;

    /// <summary>O VP8 não depende de nada do Windows, e todo navegador abre.</summary>
    public static VideoPlan Simplest { get; } = new(VideoStep.Convert, VideoCodecs.Vp8, IsWebM: true);

    public string ContentType => IsWebM ? "video/webm" : "video/mp4";

    public string Extension => IsWebM ? ".webm" : ".mp4";

    /// <param name="mustConvert">A tela já tentou o original e não conseguiu.</param>
    public static VideoPlan For(MediaInfo info, VideoCodecs plays, bool mustConvert = false)
    {
        var codec = CodecOf(info);
        if (mustConvert || info.IsInterlaced || codec == VideoCodecs.None || !plays.HasFlag(codec))
        {
            return plays.HasFlag(VideoCodecs.H264)
                ? new VideoPlan(VideoStep.Convert, VideoCodecs.H264, IsWebM: false)
                : Simplest;
        }

        var fitsWebM = codec is not (VideoCodecs.H264 or VideoCodecs.Hevc or VideoCodecs.HevcDeep);
        var containers = info.Container.Split(',');
        if (containers.Contains("mp4") && codec != VideoCodecs.Vp8)
        {
            return new VideoPlan(VideoStep.Direct, codec, IsWebM: false);
        }

        if (containers.Contains("webm") && fitsWebM)
        {
            return new VideoPlan(VideoStep.Direct, codec, IsWebM: true);
        }

        return new VideoPlan(VideoStep.Repack, codec, fitsWebM);
    }

    private static VideoCodecs CodecOf(MediaInfo info) => (info.VideoCodec, info.PixelFormat) switch
    {
        ("h264", "yuv420p" or "yuvj420p") => VideoCodecs.H264,
        ("vp8", _) => VideoCodecs.Vp8,
        ("vp9", "yuv420p") => VideoCodecs.Vp9,
        ("vp9", "yuv420p10le") => VideoCodecs.Vp9Deep,
        ("av1", "yuv420p") => VideoCodecs.Av1,
        ("av1", "yuv420p10le") => VideoCodecs.Av1Deep,
        ("hevc", "yuv420p" or "yuvj420p") => VideoCodecs.Hevc,
        ("hevc", "yuv420p10le") => VideoCodecs.HevcDeep,
        _ => VideoCodecs.None,
    };
}
