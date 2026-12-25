using KaraokePro.Core.Library.Import;

namespace KaraokePro.Core.Tests;

public sealed class SongNamesTests
{
    [Theory]
    [InlineData("Evidências (Karaokê)", "Evidências")]
    [InlineData("Karaokê - Evidências", "Evidências")]
    [InlineData("Evidências Karaokê HD", "Evidências")]
    [InlineData("Evidências - Versão Karaokê com letra", "Evidências")]
    [InlineData("Evidências [Official Video] (Ao Vivo)", "Evidências (Ao Vivo)")]
    [InlineData("Bohemian_Rhapsody_(Karaoke_Version)", "Bohemian Rhapsody")]
    [InlineData("Karaokê", "Karaokê")]
    public void Limpa_o_que_os_sites_acrescentam(string text, string expected) => Assert.Equal(expected, SongNames.Clean(text));

    [Theory]
    [InlineData("Queen - Bohemian Rhapsody", "Queen", "Bohemian Rhapsody")]
    [InlineData("SC8125-03 - Queen - Bohemian Rhapsody", "Queen", "Bohemian Rhapsody")]
    [InlineData("01 - Tom Jobim - Garota de Ipanema", "Tom Jobim", "Garota de Ipanema")]
    [InlineData("07. Tom Jobim – Garota de Ipanema (Playback)", "Tom Jobim", "Garota de Ipanema")]
    [InlineData("Legião Urbana - Tempo Perdido - Ao Vivo", "Legião Urbana", "Tempo Perdido - Ao Vivo")]
    [InlineData("LEGIÃO URBANA - TEMPO PERDIDO", "Legião Urbana", "Tempo Perdido")]
    [InlineData("tom_jobim_-_aguas_de_marco", "Tom Jobim", "Aguas de Marco")]
    [InlineData("Garota de Ipanema", null, "Garota de Ipanema")]
    [InlineData("99 Luftballons", null, "99 Luftballons")]
    [InlineData("02 Garota de Ipanema", null, "Garota de Ipanema")]
    [InlineData("Jean-Michel Jarre - Oxygène", "Jean-Michel Jarre", "Oxygène")]
    [InlineData("Artista - Título - Karaokê", "Artista", "Título")]
    public void Separa_artista_e_titulo(string stem, string? artist, string title)
        => Assert.Equal(new NameParts(artist, title), SongNames.FromFileName(stem, NameOrder.ArtistFirst));

    [Fact]
    public void Descobre_o_lado_do_artista_pela_pasta()
    {
        string[] titleFirst = ["Evidências - Chitãozinho & Xororó", "Fio de Cabelo - Chitãozinho e Xororó", "É o Amor - Zezé Di Camargo"];
        Assert.Equal(NameOrder.TitleFirst, SongNames.GuessOrder(titleFirst, "Sertanejo"));
        Assert.Equal(NameOrder.ArtistFirst, SongNames.GuessOrder(["Queen - Bohemian Rhapsody", "Queen - Love of My Life"], "Rock"));
        Assert.Equal(NameOrder.TitleFirst, SongNames.GuessOrder(["Garota de Ipanema - Tom Jobim"], "Tom Jobim"));
        Assert.Equal(new NameParts("Tom Jobim", "Garota de Ipanema"), SongNames.FromFileName("Garota de Ipanema - Tom Jobim", NameOrder.TitleFirst));
    }

    [Theory]
    [InlineData("Faixa 3", false)]
    [InlineData("Track 01", false)]
    [InlineData("www.baixarkaraoke.com.br", false)]
    [InlineData("Artista desconhecido", false)]
    [InlineData("   ", false)]
    [InlineData("Pista de Dança", true)]
    [InlineData("Trackademicks", true)]
    public void Reconhece_etiquetas_inuteis(string tag, bool usable) => Assert.Equal(usable, SongNames.IsUsable(tag));

    [Theory]
    [InlineData("SERTANEJO", "Sertanejo")]
    [InlineData("Karaoke", "Forró")]
    [InlineData(null, "Forró")]
    [InlineData("Tecnobrega", "Tecnobrega")]
    public void Genero_vem_da_etiqueta_ou_da_pasta(string? tag, string expected) => Assert.Equal(expected, SongNames.Genre(tag, ["Luiz Gonzaga", "forro", "Músicas"]));
}
