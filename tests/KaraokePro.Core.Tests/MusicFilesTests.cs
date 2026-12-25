using System.Text;
using KaraokePro.Core.Library;
using KaraokePro.Core.Music;
using KaraokePro.Tests;
using KaraokePro.Tools;

namespace KaraokePro.Core.Tests;

public sealed class MusicFilesTests
{
    [Fact]
    public void Lrc_com_tempo_por_linha()
    {
        var file = LrcParser.Parse("[ti:Evidências]\r\n[ar:Chitãozinho & Xororó]\r\n[00:12.50]Quando eu digo\r\n[00:15.00]Que deixei de te amar\r\n[00:18.00]\r\n[00:40.00]É porque eu te amo");

        Assert.Equal(("Evidências", "Chitãozinho & Xororó"), (file.Title, file.Artist));
        Assert.Equal(LyricsKind.Line, file.Lyrics.Kind);
        Assert.Equal(["Quando eu digo", "Que deixei de te amar", "É porque eu te amo"], file.Lyrics.Lines.Select(l => l.Text));
        Assert.Equal((12500, 15000), (file.Lyrics.Lines[0].StartMs, file.Lyrics.Lines[0].EndMs));
        // A linha vazia marca o fim da anterior: ela não fica na tela durante o solo.
        Assert.Equal(18000, file.Lyrics.Lines[1].EndMs);
        Assert.Equal(49000, file.Lyrics.Lines[2].EndMs);
    }

    [Fact]
    public void Lrc_com_refrao_repetido_adiantamento_e_dueto()
    {
        var lines = LrcParser.Parse("[offset:500]\n[00:30.00][00:10.00]F: Refrão\n[00:20]M: Estrofe\n[00:40.5]D: Os dois").Lyrics.Lines;

        Assert.Equal([9500, 19500, 29500, 40000], lines.Select(l => l.StartMs));
        Assert.Equal([LyricVoice.Second, LyricVoice.First, LyricVoice.Second, LyricVoice.Both], lines.Select(l => l.Voice));
        Assert.Equal("Refrão", lines[0].Text);
    }

    [Fact]
    public void Lrc_com_tempo_por_palavra()
    {
        var lyrics = LrcParser.Parse("[00:01.00]<00:01.00>Olha <00:01.40>que <00:01.80>coisa<00:02.60>\n[00:03.00]<00:03.00>Mais <00:03.50>linda").Lyrics;

        Assert.Equal(LyricsKind.Word, lyrics.Kind);
        Assert.Equal("Olha que coisa", lyrics.Lines[0].Text);
        Assert.Equal([(1000, 1400), (1400, 1800), (1800, 2600)], lyrics.Lines[0].Syllables.Select(s => ((int)s.StartMs, (int)s.EndMs)));
        Assert.Equal(["Mais ", "linda"], lyrics.Lines[1].Syllables.Select(s => s.Text));
    }

    [Fact]
    public void UltraStar_vira_letra_por_silaba_e_melodia()
    {
        var song = UltraStarParser.Parse(SampleFiles.UltraStar("Canção", "Banda", "canção.mp3", "#GENRE:Pop\n#YEAR:1999\n#VIDEOGAP:-1,5\n"));

        Assert.Equal(("Canção", "Banda", "Pop", 1999, -1.5), (song.Title, song.Artist, song.Genre, song.Year, song.VideoGapSeconds));
        Assert.Equal("Esta é a canção", song.Lyrics.Lines[0].Text);
        Assert.Equal(6, song.Lyrics.Lines.Count);
        var notes = song.Melody.Parts.Single().Notes;
        Assert.Equal((36, 2000, 2437.5, 60), (notes.Count, notes[0].StartMs, notes[0].EndMs, notes[0].Midi));
        Assert.Equal(NoteKind.Golden, notes[5].Kind);
        Assert.Equal(1, notes[6].Line);
        Assert.Null(song.Melody.FindProblem(25_000));
    }

    [Fact]
    public void UltraStar_em_dueto_separa_as_vozes_e_junta_a_linha_cantada_pelas_duas()
    {
        var song = UltraStarParser.Parse("""
            #TITLE:Dueto
            #ARTIST:Dupla
            #P1:Ana
            #P2:Bia
            #BPM:300
            P1
            : 0 4 0 Só
            : 4 4 2  eu
            - 10
            : 40 4 4 Jun
            : 44 4 5 tas
            P2
            : 20 4 7 Só
            : 24 4 9  você
            - 30
            : 40 4 12 Jun
            : 44 4 14 tas
            E
            """);

        Assert.Equal(["Ana", "Bia"], song.Melody.Parts.Select(p => p.Name));
        Assert.Equal([("Só eu", LyricVoice.First), ("Só você", LyricVoice.Second), ("Juntas", LyricVoice.Both)], song.Lyrics.Lines.Select(l => (l.Text, l.Voice)));
    }

    [Fact]
    public void UltraStar_prolonga_silabas_com_til_e_aceita_tempos_relativos()
    {
        var song = UltraStarParser.Parse("#TITLE:A\n#ARTIST:B\n#BPM:150\n#RELATIVE:yes\n: 0 2 0 Can\n: 2 2 4 ~\n: 4 2 5 tar\n- 8 10\n: 0 2 0 De\n: 2 2 2  novo\nE\n");

        Assert.Equal(["Can", "tar"], song.Lyrics.Lines[0].Syllables.Select(s => s.Text));
        Assert.Equal((0, 400), (song.Lyrics.Lines[0].Syllables[0].StartMs, song.Lyrics.Lines[0].Syllables[0].EndMs));
        Assert.Equal(1000, song.Lyrics.Lines[1].StartMs);
    }

    [Theory]
    [InlineData("#TITLE:A\n#ARTIST:B\n: 0 2 0 x\n", "andamento")]
    [InlineData("#TITLE:A\n#BPM:100\n: 0 dois 0 x\n", "Linha 3")]
    [InlineData("#TITLE:A\n#BPM:100\nB 10 200\n", "mudança de andamento")]
    public void UltraStar_defeituoso_diz_o_que_falta(string text, string expected)
        => Assert.Contains(expected, Assert.Throws<FormatException>(() => UltraStarParser.Parse(text)).Message, StringComparison.Ordinal);

    [Fact]
    public void Texto_antigo_em_windows_1252_mantem_os_acentos()
    {
        var latin = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        Assert.Equal("Coração não", TextFile.Decode(latin.GetBytes("Coração não")));
        Assert.Equal("Coração não", TextFile.Decode(Encoding.UTF8.GetBytes("Coração não")));
        Assert.Equal("Coração", TextFile.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Coração")]));
        Assert.Contains("canção", MidiKaraokeReader.Read(MidiSong.Parse(SampleFiles.Karaoke(encoding: latin))).Lyrics.PlainText, StringComparison.Ordinal);
    }

    [Fact]
    public void Midi_aplica_mudancas_de_andamento_e_aceita_trilha_cortada()
    {
        var writer = new MidiWriter();
        var track = writer.AddTrack();
        track.Tempo(0, 120);
        track.Tempo(4, 60);
        track.Note(0, 1, 0, 60);
        track.Note(4, 1, 0, 62);
        track.Note(6, 2, 0, 64);
        var bytes = writer.ToArray();

        var song = MidiSong.Parse(bytes);
        Assert.Equal([(0, 500), (2000, 3000), (4000, 6000)], song.Notes.Select(n => ((int)n.StartMs, (int)n.EndMs)));

        // Sem os últimos bytes, o que veio antes continua valendo.
        Assert.Equal([60, 62], MidiSong.Parse(bytes.AsSpan(0, bytes.Length - 12)).Notes.Take(2).Select(n => n.Key));
        Assert.Throws<FormatException>(() => MidiSong.Parse("isto não é música"u8));
    }

    [Fact]
    public void Mensagem_de_fabricante_no_comeco_do_arquivo_nao_tira_a_musica_do_tempo()
    {
        // "GS Reset": quase todo arquivo .kar começa assim.
        var writer = new MidiWriter();
        var track = writer.AddTrack("Melodia");
        track.Exclusive(0, [0x41, 0x10, 0x42, 0x12, 0x40, 0x00, 0x7F, 0x00, 0x41]);
        track.Program(0, 0, 24);
        track.Note(1, 1, 0, 60);
        track.Exclusive(2, [0x43, 0x10, 0x4C, 0x00, 0x00, 0x7E, 0x00]);
        track.Note(3, 1, 0, 64);

        var song = MidiSong.Parse(writer.ToArray());

        Assert.Equal([(60, 500), (64, 1500)], song.Notes.Select(n => (n.Key, (int)n.StartMs)));
        Assert.Equal((0, (byte)24), song.Messages.Where(m => m.Command == 0xC0).Select(m => ((int)m.TimeMs, m.Data1)).Single());
    }

    [Fact]
    public void Kar_traz_titulo_letra_e_a_melodia_confirmada_pelas_silabas()
    {
        var kar = MidiKaraokeReader.Read(MidiSong.Parse(SampleFiles.Karaoke(named: false)));

        Assert.Equal(("Canção de Teste", "Banda do Teste"), (kar.Title, kar.Artist));
        Assert.Equal("Esta é a canção", kar.Lyrics.Lines[0].Text);
        Assert.Equal(2000, kar.Lyrics.Lines[0].StartMs, 3);
        Assert.Null(kar.Problem);
        var notes = kar.Melody!.Parts.Single().Notes;
        Assert.Equal((36, 60, "Es"), (notes.Count, notes[0].Midi, notes[0].Text));
        Assert.Null(kar.Melody.FindProblem(kar.DurationMs));
    }

    [Theory]
    [InlineData(true, false, true, true)] // sem letra, mas a trilha se chama Melodia
    [InlineData(false, false, true, false)] // sem letra e sem nome: não dá para saber
    [InlineData(true, true, false, false)] // só baixo e bateria
    public void Melodia_so_e_aceita_quando_da_para_comprovar(bool named, bool withLyrics, bool withMelody, bool accepted)
    {
        var kar = MidiKaraokeReader.Read(MidiSong.Parse(SampleFiles.Karaoke(named, withLyrics, withMelody)));
        Assert.Equal(accepted, kar.Melody is not null);
        Assert.Equal(accepted, kar.Problem is null);
    }

    [Fact]
    public void Midi_fora_de_sincronia_com_a_gravacao_nao_vira_referencia()
    {
        var kar = MidiKaraokeReader.Read(MidiSong.Parse(SampleFiles.Karaoke()));
        var audio = LrcParser.Parse(SampleFiles.Lrc(7, startSeconds: 2)).Lyrics;
        var shifted = LrcParser.Parse(SampleFiles.Lrc(7, startSeconds: 40)).Lyrics;

        Assert.Null(MidiKaraokeReader.CheckSync(kar, audio, 24_000));
        Assert.Contains("não acompanha", MidiKaraokeReader.CheckSync(kar, shifted, 70_000), StringComparison.Ordinal);
        Assert.Null(MidiKaraokeReader.CheckSync(kar, Lyrics.Empty, kar.DurationMs + 1000));
        Assert.Contains("duração diferente", MidiKaraokeReader.CheckSync(kar, Lyrics.Empty, kar.DurationMs + 30_000), StringComparison.Ordinal);
    }

    [Fact]
    public void Letra_e_melodia_voltam_iguais_do_json()
    {
        var song = UltraStarParser.Parse(SampleFiles.UltraStar("Canção \"nova\"", "Banda", "a.mp3"));

        var lyrics = Lyrics.FromJson(song.Lyrics.ToJson());
        Assert.Equal(song.Lyrics.PlainText, lyrics.PlainText);
        Assert.Equal((song.Lyrics.Kind, song.Lyrics.Lines[1].StartMs), (lyrics.Kind, lyrics.Lines[1].StartMs));

        var melody = Melody.FromJson(song.Melody.ToJson());
        Assert.Equal(song.Melody.Hash(), melody.Hash());
        Assert.Equal(song.Melody.Parts[0].Notes, melody.Parts[0].Notes);
    }

    [Fact]
    public void Melodia_curta_repetitiva_ou_longa_demais_e_recusada()
    {
        static Melody With(int count, Func<int, int> midi) => new([new MelodyPart(null, [.. Enumerable.Range(0, count).Select(i => new MelodyNote(i * 500, (i * 500) + 400, midi(i), NoteKind.Normal, 0, "lá"))])]);

        Assert.Contains("de menos", With(5, i => 60 + i).FindProblem(null), StringComparison.Ordinal);
        Assert.Contains("variação", With(30, _ => 60).FindProblem(null), StringComparison.Ordinal);
        Assert.Contains("fora do alcance", With(30, i => i % 2 == 0 ? 5 : 60 + i).FindProblem(null), StringComparison.Ordinal);
        Assert.Contains("mais longa", With(30, i => 60 + (i % 7)).FindProblem(5000), StringComparison.Ordinal);
        Assert.NotNull(new Melody([]).FindProblem(null));
    }
}
