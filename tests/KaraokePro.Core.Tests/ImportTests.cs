using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.Library.Import;
using KaraokePro.Core.Media;
using KaraokePro.Core.Music;
using KaraokePro.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Core.Tests;

public sealed class ImportTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly SongRepository _songs;
    private readonly LibraryScanner _scanner;
    private readonly DataFolder _data;
    private readonly string _music;

    public ImportTests()
    {
        var database = _folder.CreateDatabase();
        _data = new DataFolder(_folder.Path);
        _songs = new SongRepository(database);
        // Sem FFmpeg: a importação precisa funcionar mesmo se ele faltar.
        var tools = new MediaTools(null, null);
        var covers = new CoverStore(_data, tools);
        _scanner = new LibraryScanner(database, _songs, new SongReader(tools, covers), covers, NullLogger<LibraryScanner>.Instance);
        _music = Directory.CreateDirectory(_folder.File("musicas")).FullName;
    }

    [Fact]
    public async Task Arquivos_de_mesmo_nome_viram_uma_musica_com_letra_e_capa()
    {
        Wav("Sertanejo/Chitãozinho & Xororó - Evidências (Karaokê).wav", 30);
        Write("Sertanejo/Chitãozinho & Xororó - Evidências (Karaokê).lrc", SampleFiles.Lrc(8));
        Bytes("Sertanejo/capa.png", SampleFiles.Png);

        var result = await ScanAsync();

        Assert.Equal((1, 1, 0), (result.Songs, result.Added, result.Failed));
        var song = _songs.Search(new SongQuery()).Items.Single();
        Assert.Equal(("Evidências", "Chitãozinho & Xororó", "Sertanejo", 30_000), (song.Title, song.Artist, song.Genre, song.DurationMs));
        Assert.Equal((MediaKind.Audio, LyricsKind.Line, 0), (song.Media, song.Lyrics, song.Parts));
        Assert.True(File.Exists(Path.Combine(_data.Covers, song.Cover!)));
        Assert.Equal(8, Lyrics.FromJson(_songs.LyricsData(song.Id)!).Lines.Count);
        Assert.Equal("Evidências", _songs.Search(new SongQuery { Text = "linha numero" }).Items.Single().Title);
        Assert.Null(_songs.Reference(song.Id));
    }

    [Fact]
    public async Task UltraStar_traz_melodia_e_usa_o_audio_que_cita()
    {
        Wav("Queen - Song/audio original.wav", 25);
        Write("Queen - Song/Queen - Song.txt", SampleFiles.UltraStar("Song", "Queen", "audio original.wav"));
        Write("Queen - Song/leia-me.txt", "Baixado de um site qualquer");

        await ScanAsync();

        var song = _songs.Search(new SongQuery { OnlyScored = true }).Items.Single();
        Assert.Equal(("Song", "Queen", LyricsKind.Word, 1), (song.Title, song.Artist, song.Lyrics, song.Parts));
        var reference = _songs.Reference(song.Id)!;
        Assert.Equal(("ultrastar", 36), (reference.Source, reference.NoteCount));
        Assert.Equal(reference.Hash, Melody.FromJson(reference.Data).Hash());
        Assert.EndsWith("audio original.wav", _songs.Media(song.Id)!.Sound!.Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Midi_toca_sozinho_e_serve_de_referencia_para_a_gravacao_ao_lado()
    {
        Bytes("Canção.kar", SampleFiles.Karaoke());
        Wav("Gravada.wav", 22);
        Bytes("Gravada.mid", SampleFiles.Karaoke());
        Wav("Outra versão.wav", 90);
        Bytes("Outra versão.mid", SampleFiles.Karaoke());

        await ScanAsync();

        var all = _songs.Search(new SongQuery()).Items;
        var midi = all.Single(s => s.Media == MediaKind.Midi);
        Assert.Equal(("Canção de Teste", "Banda do Teste", 1, LyricsKind.Word), (midi.Title, midi.Artist, midi.Parts, midi.Lyrics));

        var recorded = all.Where(s => s.Media == MediaKind.Audio).OrderBy(s => s.DurationMs).ToList();
        Assert.Equal((1, LyricsKind.Word), (recorded[0].Parts, recorded[0].Lyrics));
        // De outro arranjo: a música entra, mas sem nota, e o motivo fica guardado.
        Assert.Equal((0, LyricsKind.None), (recorded[1].Parts, recorded[1].Lyrics));
        Assert.Contains("duração diferente", _songs.Reference(recorded[1].Id)!.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cdg_precisa_do_audio_e_o_motivo_aparece()
    {
        Wav("Artista - Com som.wav", 20);
        Bytes("Artista - Com som.cdg", new byte[24 * 300]);
        Bytes("Artista - Sem som.cdg", new byte[24 * 300]);
        Bytes("Quebrado.mid", [1, 2, 3, 4]);
        Bytes("Vazio.mp3", new byte[2000]);

        var result = await ScanAsync();

        var song = _songs.Search(new SongQuery()).Items.Single();
        Assert.Equal((MediaKind.Cdg, LyricsKind.Embedded), (song.Media, song.Lyrics));
        Assert.Equal(3, result.Failed);
        var problems = _scanner.Problems().ToDictionary(p => Path.GetFileName(p.Path), p => p.Reason);
        Assert.Contains("precisa de um arquivo de áudio", problems["Artista - Sem som.cdg"], StringComparison.Ordinal);
        Assert.Contains("MIDI não pôde ser lido", problems["Quebrado.mid"], StringComparison.Ordinal);
        Assert.Contains("Vazio.mp3", problems.Keys);

        // Corrigido o arquivo, o problema some da lista.
        Wav("Artista - Sem som.wav", 20);
        Bytes("Quebrado.mid", SampleFiles.Karaoke());
        File.Delete(Path.Combine(_music, "Vazio.mp3"));
        Assert.Equal((0, 3), ((await ScanAsync()).Failed, _songs.Count()));
        Assert.Empty(_scanner.Problems());
    }

    [Fact]
    public async Task Varredura_seguinte_so_le_o_que_mudou()
    {
        Wav("A - Um.wav", 10);
        Wav("A - Dois.wav", 10);
        await ScanAsync();

        Assert.Equal((0, 0), Counts(await ScanAsync()));

        Write("A - Um.lrc", SampleFiles.Lrc(4));
        Wav("A - Três.wav", 10);
        Assert.Equal((1, 1), Counts(await ScanAsync()));
        Assert.Equal((0, 3), Counts(await _scanner.ScanAsync([new LibraryFolder(_music)], rereadAll: true)));

        static (int, int) Counts(ScanResult result) => (result.Added, result.Updated);
    }

    [Fact]
    public async Task Musica_que_some_volta_com_favorita_e_historico_mesmo_em_outra_pasta()
    {
        Wav("Artista - Título.wav", 12);
        await ScanAsync();
        var id = _songs.Search(new SongQuery()).Items.Single().Id;
        _songs.SetFavorite(id, null, true);
        _songs.CountPlay(id, DateTimeOffset.UtcNow);
        _songs.SetMeasured(id, 11_900, -3.5);

        File.Move(Path.Combine(_music, "Artista - Título.wav"), _folder.File("fora.wav"));
        Assert.Equal((0, 1), ((await ScanAsync()).Songs, _songs.Search(new SongQuery { IncludeUnavailable = true }).Total));

        Directory.CreateDirectory(Path.Combine(_music, "Nova pasta"));
        File.Move(_folder.File("fora.wav"), Path.Combine(_music, "Nova pasta", "Artista - Título.wav"));
        await ScanAsync();

        var back = _songs.Search(new SongQuery()).Items.Single();
        Assert.Equal((id, true, 1, 11_900), (back.Id, back.Favorite, back.PlayCount, back.DurationMs));
        Assert.Equal(-3.5, _songs.Media(id)!.GainDb);
        Assert.Contains("Nova pasta", _songs.Media(id)!.Sound!.Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arquivo_mais_curto_do_que_diz_perde_a_nota_e_consertado_volta_a_ter()
    {
        // Baixada pela metade, a música ainda declara a duração inteira: só ouvindo se sabe.
        Wav("Banda - Cortada.wav", 25);
        Write("Banda - Cortada.txt", SampleFiles.UltraStar("Cortada", "Banda", "Banda - Cortada.wav"));
        await ScanAsync();
        var id = _songs.Search(new SongQuery()).Items.Single().Id;
        Assert.Null(_songs.Reference(id)!.Problem);

        _songs.SetMeasured(id, 12_000, 0);
        Assert.Contains("mais longa que a música", _songs.Reference(id)!.Problem, StringComparison.Ordinal);
        Assert.Equal(0, _songs.Search(new SongQuery()).Items.Single().Parts);

        _songs.SetMeasured(id, 24_000, 0);
        Assert.Null(_songs.Reference(id)!.Problem);
        Assert.Equal(1, _songs.Search(new SongQuery()).Items.Single().Parts);
    }

    [Fact]
    public async Task Pasta_ausente_guarda_as_musicas_ate_ela_voltar()
    {
        Wav("Artista - Título.wav", 12);
        await ScanAsync();
        var parked = _folder.File("pendrive");
        Directory.Move(_music, parked);

        var away = await ScanAsync();
        Assert.Equal((0, 1), (away.Songs, away.Missing));
        Assert.Equal([_music], away.AbsentFolders);

        Directory.Move(parked, _music);
        Assert.Equal((1, 1, 0), ((await ScanAsync()) is var back ? (back.Songs, back.Restored, back.Added) : default));
    }

    [Fact]
    public async Task Correcao_feita_a_mao_sobrevive_a_varredura()
    {
        Wav("Evidências - Chitãozinho & Xororó.wav", 12);
        await ScanAsync();
        var id = _songs.Search(new SongQuery()).Items.Single().Id;

        Assert.True(_songs.Edit(id, new SongEdit("Evidências", "Chitãozinho & Xororó", "Cowboy do Asfalto", "Sertanejo", 1990, 120)));
        Write("Evidências - Chitãozinho & Xororó.lrc", SampleFiles.Lrc(4));
        await ScanAsync();

        var song = _songs.Search(new SongQuery { Text = "evidencias cowboy" }).Items.Single();
        Assert.Equal(("Evidências", "Chitãozinho & Xororó", LyricsKind.Line), (song.Title, song.Artist, song.Lyrics));
        Assert.Equal(120, _songs.Media(id)!.LyricsOffsetMs);
    }

    [Fact]
    public async Task Ordem_dos_nomes_segue_a_pasta_ou_a_escolha_de_quem_configura()
    {
        Wav("Evidências - Chitãozinho & Xororó.wav", 5);
        Wav("Fio de Cabelo - Chitãozinho & Xororó.wav", 5);
        await ScanAsync();
        Assert.Equal(["Chitãozinho & Xororó"], _songs.Search(new SongQuery()).Items.Select(s => s.Artist).Distinct());

        await _scanner.ScanAsync([new LibraryFolder(_music, NameOrder.ArtistFirst)]);
        Assert.Equal(["Evidências", "Fio de Cabelo"], _songs.Search(new SongQuery()).Items.Select(s => s.Artist).Order());
    }

    [Fact]
    public async Task Capas_sem_uso_sao_apagadas()
    {
        Wav("A - Um.wav", 5);
        Bytes("A - Um.png", SampleFiles.Png);
        await ScanAsync();
        Assert.Single(Directory.GetFiles(_data.Covers));

        File.Delete(Path.Combine(_music, "A - Um.png"));
        await ScanAsync();
        Assert.Empty(Directory.GetFiles(_data.Covers));
        Assert.Null(_songs.Search(new SongQuery()).Items.Single().Cover);
    }

    [Fact]
    public async Task Cancelar_no_meio_nao_perde_o_que_ja_foi_lido_nem_impede_a_proxima()
    {
        for (var i = 0; i < 120; i++)
        {
            Wav($"Artista {i % 7} - Música {i}.wav", 0.2);
        }

        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _scanner.ScanAsync([new LibraryFolder(_music)], progress: p =>
        {
            if (p.Done > 0)
            {
                stop.Cancel();
            }
        }, cancellation: stop.Token));

        Assert.InRange(_songs.Count(), 1, 119);
        Assert.Equal(120, (await ScanAsync()).Songs);
    }

    public void Dispose() => _folder.Dispose();

    private Task<ScanResult> ScanAsync() => _scanner.ScanAsync([new LibraryFolder(_music)]);

    private string Prepare(string name)
    {
        var path = Path.Combine(_music, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private void Wav(string name, double seconds) => SampleFiles.Wav(Prepare(name), seconds, rate: 8000);

    private void Write(string name, string text) => File.WriteAllText(Prepare(name), text);

    private void Bytes(string name, byte[] data) => File.WriteAllBytes(Prepare(name), data);
}
