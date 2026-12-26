using KaraokePro.Core.Library;
using KaraokePro.Tests;

namespace KaraokePro.Core.Tests;

public sealed class CatalogTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly SongRepository _songs;
    private readonly IReadOnlyList<long> _ids;

    public CatalogTests()
    {
        _songs = new SongRepository(_folder.CreateDatabase());
        _ids = Samples.Fill(_songs);
    }

    [Theory]
    [InlineData("Zezé Di Camargo & Luciano", "zeze di camargo luciano")]
    [InlineData("  D'Água   (Ao Vivo)! ", "dagua ao vivo")]
    [InlineData("ÇÃÕ ñandú", "cao nandu")]
    [InlineData("???", "???")]
    public void Chave_ignora_acento_pontuacao_e_caixa(string text, string expected) => Assert.Equal(expected, TextKey.Of(text));

    [Theory]
    [InlineData("evidencias", "Evidências")]
    [InlineData("EVID chita", "Evidências")]
    [InlineData("agua marc", "Águas de Março")]
    [InlineData("coisa mais linda", "Garota de Ipanema")]
    [InlineData("ze camargo", "É o Amor")]
    [InlineData("a", "Águas de Março")]
    public void Busca_sem_acento_por_pedacos_e_pela_letra(string text, string expected)
        => Assert.Equal(expected, _songs.Search(new SongQuery { Text = text, Sort = SongSort.Relevance }).Items[0].Title);

    [Fact]
    public void Busca_pela_letra_mostra_o_trecho_e_pelo_titulo_nao()
    {
        Assert.Contains("coisa mais linda", _songs.Search(new SongQuery { Text = "coisa linda" }).Items.Single().Snippet, StringComparison.Ordinal);
        Assert.Null(_songs.Search(new SongQuery { Text = "evidencias" }).Items.Single().Snippet);
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("AND OR NOT")]
    [InlineData("título:x* (")]
    [InlineData("'; DROP TABLE songs; --")]
    [InlineData("***")]
    public void Busca_com_simbolos_nao_quebra(string text) => Assert.Empty(_songs.Search(new SongQuery { Text = text }).Items);

    [Fact]
    public void Filtros_combinam_e_o_total_nao_depende_da_pagina()
    {
        var page = _songs.Search(new SongQuery { Genre = "Sertanejo", Limit = 1 });
        Assert.Equal((3, 1), (page.Total, page.Items.Count));
        Assert.Equal(["Águas de Março", "É o Amor", "Evidências"], _songs.Search(new SongQuery { OnlyScored = true }).Items.Select(s => s.Title));
        Assert.Equal("99 Problemas", _songs.Search(new SongQuery { Letter = "#" }).Items.Single().Title);
        Assert.Equal(2, _songs.Search(new SongQuery { Letter = "E" }).Total);
        Assert.Equal("Águas de Março", _songs.Search(new SongQuery { Media = MediaKind.Video }).Items.Single().Title);
    }

    [Fact]
    public void Grafias_do_mesmo_artista_ficam_juntas()
    {
        var artists = _songs.Artists().Items;
        Assert.Equal(["Banda D'Água", "Chitãozinho & Xororó", "Tom Jobim", "Zezé Di Camargo & Luciano"], artists.Select(a => a.Name));
        Assert.Equal(2, artists[1].Songs);
        Assert.Single(_songs.Artists("Chitãozinho e Xo").Items);
        Assert.Equal(2, _songs.Search(new SongQuery { Text = "chitaozinho e xororo" }).Total);

        _songs.Save(Samples.Song("Wave", "TOM JOBIM"));
        Assert.Equal(3, _songs.Artists("jobim").Items.Single().Songs);
        Assert.Empty(_songs.Artists("obim").Items);
    }

    [Fact]
    public void Importar_de_novo_mantem_a_mesma_musica_com_favoritas_e_contagem()
    {
        _songs.SetFavorite(_ids[0], null, true);
        _songs.CountPlay(_ids[0], DateTimeOffset.UtcNow);

        var again = _songs.Save(Samples.Song("Evidências", "Chitãozinho & Xororó", "Romântica") with { DurationMs = 250_000 });

        Assert.Equal(_ids[0], again);
        var song = _songs.Find(again)!;
        Assert.Equal((true, 1, 250_000, "Romântica"), (song.Favorite, song.PlayCount, song.DurationMs, song.Genre));
        Assert.Equal(6, _songs.Count());
        Assert.Empty(_songs.Search(new SongQuery { Text = "deixei de te amar" }).Items);
    }

    [Fact]
    public void Referencia_com_problema_nao_vale_pontos()
    {
        var id = _songs.Save(Samples.Song("Sem Melodia", "Teste") with { Reference = new SongReference("midi", 1, 0, "h", "O arquivo não tem uma trilha de melodia.", "{}") });
        Assert.Equal(0, _songs.Find(id)!.Parts);
        Assert.DoesNotContain(_songs.Search(new SongQuery { OnlyScored = true }).Items, s => s.Id == id);
        Assert.Equal("O arquivo não tem uma trilha de melodia.", _songs.Reference(id)!.Problem);
    }

    [Fact]
    public void Favoritas_da_casa_e_de_cada_participante_sao_separadas()
    {
        using var folder = new TempFolder();
        var database = folder.CreateDatabase();
        var songs = new SongRepository(database);
        var ids = Samples.Fill(songs);
        var bia = new KaraokePro.Core.People.ParticipantRepository(database).Add("Bia", "tablet");

        songs.SetFavorite(ids[0], null, true);
        songs.SetFavorite(ids[1], bia.Id, true);
        songs.SetFavorite(ids[1], bia.Id, true);

        Assert.Equal(ids[0], songs.Search(new SongQuery { OnlyFavorites = true }).Items.Single().Id);
        Assert.Equal(ids[1], songs.Search(new SongQuery { OnlyFavorites = true, FavoritesOf = bia.Id }).Items.Single().Id);
    }

    [Fact]
    public void Quem_rola_a_lista_segue_de_onde_estava_mesmo_que_entrem_musicas_no_meio()
    {
        var first = _songs.Search(new SongQuery { Limit = 3 }).Items;
        Assert.Equal(["99 Problemas", "Águas de Março", "É o Amor"], first.Select(s => s.Title));
        _songs.Save(Samples.Song("Ainda Bem", "Marisa Monte"));
        _songs.Save(Samples.Song("É o Amor", "Zizi Possi"));
        _songs.Save(Samples.Song("Falando Sério", "Roberto Carlos"));

        // Pela posição, "É o Amor" viria de novo: ela agora é a quarta.
        Assert.Equal(first[^1].Id, _songs.Search(new SongQuery { Offset = 3, Limit = 3 }).Items[0].Id);
        var next = _songs.Search(new SongQuery { Offset = 3, After = first[^1].Id, Limit = 3 });
        Assert.Equal(9, next.Total);
        Assert.Equal(["É o Amor de Zizi Possi", "Evidências de Chitãozinho & Xororó", "Falando Sério de Roberto Carlos"], next.Items.Select(s => $"{s.Title} de {s.Artist}"));

        var artists = _songs.Artists(limit: 2).Items;
        _songs.Save(Samples.Song("Meu Bem Querer", "Adriana Calcanhotto"));
        Assert.Equal(["Marisa Monte", "Roberto Carlos"], _songs.Artists(offset: 2, limit: 2, after: artists[^1].Id).Items.Select(a => a.Name));
    }

    [Fact]
    public void Sem_a_ultima_musica_ou_em_outra_ordem_a_lista_segue_pela_posicao()
    {
        Assert.Equal("É o Amor", _songs.Search(new SongQuery { Offset = 2, After = 12345 }).Items[0].Title);
        Assert.Equal("Tom Jobim", _songs.Artists(offset: 2, after: 12345).Items[0].Name);
        var newest = _songs.Search(new SongQuery { Sort = SongSort.Added, Offset = 1, After = _ids[0] }).Items;
        Assert.Equal(5, newest.Count);
    }

    [Fact]
    public void Busca_continua_rapida_com_vinte_mil_musicas()
    {
        using var folder = new TempFolder();
        var database = folder.CreateDatabase();
        var songs = new SongRepository(database);
        database.Write(c =>
        {
            for (var i = 0; i < 20_000; i++)
            {
                SongRepository.Save(c, Samples.Song($"Canção número {i} do verão", $"Artista {i % 900}", $"Gênero {i % 20}", lyrics: $"palavra{i % 500} no refrão"));
            }
        });

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(20_000, songs.Search(new SongQuery { Text = "can ver", Sort = SongSort.Relevance }).Total);
        Assert.Single(songs.Search(new SongQuery { Text = "19999", Sort = SongSort.Relevance }).Items);
        Assert.Equal(60, songs.Search(new SongQuery { Offset = 19_900, Limit = 60 }).Items.Count);
        Assert.Equal(900, songs.Artists().Total);
        Assert.True(clock.ElapsedMilliseconds < 3000, $"Demorou {clock.ElapsedMilliseconds} ms");
    }

    public void Dispose() => _folder.Dispose();
}
