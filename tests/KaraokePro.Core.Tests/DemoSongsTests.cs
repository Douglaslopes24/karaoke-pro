using KaraokePro.Core.Library;
using KaraokePro.Core.Music;
using KaraokePro.Tools;

namespace KaraokePro.Core.Tests;

public sealed class DemoSongsTests
{
    public static TheoryData<string> Names => [.. DemoSongs.All().Select(s => s.FileName)];

    [Theory]
    [MemberData(nameof(Names))]
    public void A_musica_de_demonstracao_tem_letra_por_silaba_e_melodia_que_vale_pontos(string name)
    {
        var song = Read(name);

        Assert.Equal(LyricsKind.Word, song.Lyrics.Kind);
        Assert.NotNull(song.Melody);
        Assert.Null(song.Melody.FindProblem(song.DurationMs));
        Assert.InRange(song.DurationMs, 40_000, 150_000);
        foreach (var note in song.Melody.Parts.SelectMany(p => p.Notes))
        {
            // Uma extensão que quase todo mundo canta sem forçar.
            Assert.InRange(note.Midi, 55, 72);
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Cada_silaba_comeca_junto_com_uma_nota(string name)
    {
        var song = Read(name);
        var onsets = song.Melody!.Parts.SelectMany(p => p.Notes).Select(n => n.StartMs).ToHashSet();

        Assert.All(song.Lyrics.Lines.SelectMany(l => l.Syllables), s => Assert.Contains(onsets, o => Math.Abs(o - s.StartMs) < 1));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void O_arquivo_do_repositorio_e_o_que_o_gerador_escreve(string name)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "demonstracao", name);

        Assert.True(File.ReadAllBytes(file).AsSpan().SequenceEqual(DemoSongs.All().Single(s => s.FileName == name).Data), "Rode: dotnet run --project ferramentas/Demonstracao");
    }

    [Fact]
    public void O_dueto_tem_uma_melodia_por_voz_e_versos_marcados()
    {
        var song = Read("Ode à Alegria.kar");

        Assert.Equal(["Voz 1", "Voz 2"], song.Melody!.Parts.Select(p => p.Name));
        LyricVoice[] stanza = [LyricVoice.First, LyricVoice.First, LyricVoice.Second, LyricVoice.Second, LyricVoice.First, LyricVoice.First, LyricVoice.Both, LyricVoice.Both];
        Assert.Equal([.. stanza, .. Enumerable.Repeat(LyricVoice.Both, 8)], song.Lyrics.Lines.Select(l => l.Voice));
        Assert.Equal("Quando a música começa,", string.Concat(song.Lyrics.Lines[0].Syllables.Select(s => s.Text)));
        // Juntas, cada voz tem as próprias notas.
        var together = song.Melody.Parts[0].Notes.Join(song.Melody.Parts[1].Notes, n => n.StartMs, n => n.StartMs, (a, b) => a.Midi - b.Midi).ToList();
        Assert.True(together.Count > 60);
        Assert.True(together.Count(d => d is >= 3 and <= 7) > together.Count * 0.9);
    }

    [Fact]
    public void Trilhas_de_apoio_sem_numero_nao_viram_segunda_voz()
    {
        var writer = new MidiWriter();
        var (melody, backing) = (writer.AddTrack("Melody"), writer.AddTrack("Backing Vocals"));
        for (var i = 0; i < 24; i++)
        {
            melody.Note(i, 0.8, 0, 60 + (i % 5));
            melody.Lyric(i, i % 8 == 0 ? "\nla" : "la");
            if (i % 3 == 0)
            {
                backing.Note(i, 0.8, 1, 67);
            }
        }

        var song = MidiKaraokeReader.Read(MidiSong.Parse(writer.ToArray()));

        Assert.Equal("Melody", Assert.Single(song.Melody!.Parts).Name);
    }

    private static MidiKaraoke Read(string name) => MidiKaraokeReader.Read(MidiSong.Parse(DemoSongs.All().Single(s => s.FileName == name).Data));
}
