using KaraokePro.Core.Library;
using KaraokePro.Core.Music;
using KaraokePro.Core.Queue;
using static KaraokePro.Core.Music.LyricVoice;

namespace KaraokePro.Core.Tests;

public sealed class VoicePlanTests
{
    [Fact]
    public void Revezando_cada_um_canta_duas_linhas_e_a_estrofe_nova_passa_a_vez()
    {
        var song = Song((0, 2000, Any), (2100, 4000, Any), (4100, 6000, Any), (10_000, 12_000, Any), (12_100, 14_000, Any), (14_100, 16_000, Any));
        Assert.Equal([First, First, Second, First, First, Second], Voices(song, SingingMode.Duet, DuetKind.Alternating));
    }

    [Fact]
    public void Partes_escritas_no_arquivo_mandam()
    {
        var song = Song((0, 2000, First), (2100, 4000, Second), (4100, 6000, Both));
        Assert.Equal([First, Second, Both], Voices(song, SingingMode.Duet, DuetKind.Alternating));
        Assert.Equal([First, Second, Both], Voices(song, SingingMode.Duet, DuetKind.Parts));
    }

    [Fact]
    public void Juntos_ou_sozinho_a_letra_e_uma_so()
    {
        var song = Song((0, 2000, First), (2100, 4000, Second));
        Assert.Equal([Both, Both], Voices(song, SingingMode.Duet, DuetKind.Together));
        Assert.All([SingingMode.Solo, SingingMode.Duel, SingingMode.Group], mode => Assert.Equal([Any, Any], Voices(song, mode, null)));
    }

    [Fact]
    public void Vozes_diferentes_ao_mesmo_tempo_continuam_separadas_na_tela()
    {
        var song = Song((0, 3000, First), (1000, 4000, Second));
        Assert.True(VoicePlan.HasSimultaneousVoices(song));
        Assert.Equal([First, Second], Voices(song, SingingMode.Solo, null));
        Assert.Equal([First, Second], Voices(song, SingingMode.Duet, DuetKind.Together));
        // Uma entrar em cima do fim da outra não é cantar junto.
        Assert.False(VoicePlan.HasSimultaneousVoices(Song((0, 3000, First), (2800, 4000, Second))));
    }

    private static IEnumerable<LyricVoice> Voices(Lyrics lyrics, SingingMode mode, DuetKind? duet) => VoicePlan.Assign(lyrics, mode, duet).Lines.Select(l => l.Voice);

    private static Lyrics Song(params (double Start, double End, LyricVoice Voice)[] lines)
        => new(LyricsKind.Line, [.. lines.Select((l, i) => new LyricLine(l.Start, l.End, l.Voice, [new LyricSyllable(l.Start, l.End, $"linha {i}")]))]);
}
