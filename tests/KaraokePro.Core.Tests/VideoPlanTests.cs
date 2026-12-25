using KaraokePro.Core.Media;

namespace KaraokePro.Core.Tests;

public sealed class VideoPlanTests
{
    private const VideoCodecs Everything = (VideoCodecs)0xFF;

    [Theory]
    [InlineData("mov,mp4,m4a,3gp,3g2,mj2", "h264", "yuv420p", VideoStep.Direct, "video/mp4")]
    [InlineData("matroska,webm", "vp9", "yuv420p", VideoStep.Direct, "video/webm")]
    [InlineData("matroska,webm", "h264", "yuv420p", VideoStep.Repack, "video/mp4")]
    [InlineData("flv", "h264", "yuv420p", VideoStep.Repack, "video/mp4")]
    [InlineData("avi", "vp8", "yuv420p", VideoStep.Repack, "video/webm")]
    [InlineData("avi", "mpeg4", "yuv420p", VideoStep.Convert, "video/mp4")]
    [InlineData("mpeg", "mpeg2video", "yuv420p", VideoStep.Convert, "video/mp4")]
    // O navegador conhece o H.264, mas não com 10 bits nem com mais cores.
    [InlineData("matroska,webm", "h264", "yuv420p10le", VideoStep.Convert, "video/mp4")]
    [InlineData("mov,mp4,m4a,3gp,3g2,mj2", "h264", "yuv444p", VideoStep.Convert, "video/mp4")]
    // HEVC só passa direto quando a televisão diz que tem quem o abra.
    [InlineData("mov,mp4,m4a,3gp,3g2,mj2", "hevc", "yuv420p", VideoStep.Convert, "video/mp4")]
    public void Cada_arquivo_recebe_o_menor_trabalho_possivel(string container, string codec, string pixels, VideoStep step, string type)
    {
        var plan = VideoPlan.For(Info(container, codec, pixels), VideoPlan.Baseline);
        Assert.Equal((step, type), (plan.Step, plan.ContentType));
    }

    [Fact]
    public void Tela_que_abre_mais_formatos_recebe_o_original()
    {
        var film = Info("mov,mp4,m4a,3gp,3g2,mj2", "hevc", "yuv420p10le");
        Assert.Equal(VideoStep.Direct, VideoPlan.For(film, Everything).Step);
        Assert.Equal(VideoStep.Repack, VideoPlan.For(film with { Container = "matroska,webm" }, Everything).Step);
    }

    [Fact]
    public void Imagem_entrelacada_ou_recusada_e_refeita()
    {
        var dvd = Info("mov,mp4,m4a,3gp,3g2,mj2", "h264", "yuv420p") with { IsInterlaced = true };
        Assert.Equal(VideoStep.Convert, VideoPlan.For(dvd, Everything).Step);
        Assert.Equal(VideoStep.Convert, VideoPlan.For(dvd with { IsInterlaced = false }, Everything, mustConvert: true).Step);
        // Sem H.264 na tela, sobra o formato que todo navegador abre.
        Assert.Equal(VideoPlan.Simplest, VideoPlan.For(dvd, VideoCodecs.Vp8 | VideoCodecs.Vp9));
    }

    private static MediaInfo Info(string container, string codec, string pixels)
        => new() { DurationMs = 1000, Container = container, VideoCodec = codec, PixelFormat = pixels };
}
