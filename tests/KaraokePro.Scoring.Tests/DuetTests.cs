using KaraokePro.Core.Music;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;

namespace KaraokePro.Scoring.Tests;

public sealed class DuetTests
{
    private readonly MelodyPart _first = Songs.Part(seed: 5, lines: 12, name: "Ana");
    private readonly MelodyPart _second = Songs.Part(seed: 8, lines: 12, key: 65, name: "Beto");

    [Fact]
    public void Com_partes_escritas_cada_um_responde_pela_sua()
    {
        var lyrics = Songs.LyricsOf((_first, LyricVoice.First), (_second, LyricVoice.Second));
        var lanes = Casting.Assign(Songs.Of(_first, _second), lyrics, SingingMode.Duet, DuetKind.Parts, 2);
        Assert.Equal([_first.Notes.Select(n => n.Midi), _second.Notes.Select(n => n.Midi)], lanes.Select(l => l.Passages.SelectMany(p => p.Notes).Select(n => n.Midi)));
        Assert.All(lanes[1].Passages[0].Notes, n => Assert.Equal(LyricVoice.Second, lyrics.Lines[n.Line].Voice));

        var right = Score(lanes, new Singer().Sing(_first.Notes), new Singer { Unsure = 70 }.Sing(_second.Notes));
        Assert.InRange(right[0].Total!.Value, 98, 100);
        Assert.InRange(right[1].Total!.Value, 70, 92);
        Assert.InRange(Scorer.Combine(right)!.Value, right[1].Total!.Value, right[0].Total!.Value);

        // Trocar de parte não vale.
        Assert.All(Score(lanes, new Singer().Sing(_second.Notes), new Singer().Sing(_first.Notes)), c => Assert.True(c.Total < 35));
    }

    [Fact]
    public void Revezando_a_melodia_e_dividida_como_a_letra_na_tela()
    {
        var melody = Songs.Of(_first);
        var lyrics = Songs.LyricsOf((_first, LyricVoice.Any));
        var lanes = Casting.Assign(melody, lyrics, SingingMode.Duet, DuetKind.Alternating, 2);

        var sheet = VoicePlan.Assign(lyrics, SingingMode.Duet, DuetKind.Alternating);
        foreach (var (lane, voice) in lanes.Zip([LyricVoice.First, LyricVoice.Second]))
        {
            Assert.All(lane.Passages.SelectMany(p => p.Notes), n => Assert.Equal(voice, sheet.Lines[n.Line].Voice));
        }

        Assert.Equal(_first.Notes.Count, lanes.Sum(l => l.Passages.Sum(p => p.Notes.Count)));

        // Cantar na vez do outro não ajuda nem atrapalha.
        var cards = Score(lanes, new Singer().Sing(_first.Notes), new Singer { LevelDb = -20 }.Sing(lanes[1].Passages[0].Notes));
        Assert.All(cards, c => Assert.InRange(c.Total!.Value, 97, 100));

        // Só um cantou: a dupla não tem nota.
        var alone = Score(lanes, new Singer().Sing(_first.Notes), new Singer().Sing([], 60_000));
        Assert.NotNull(alone[0].Total);
        Assert.Null(alone[1].Total);
        Assert.Null(Scorer.Combine(alone));
    }

    [Fact]
    public void Juntos_ou_em_duelo_os_dois_cantam_tudo()
    {
        var lyrics = Songs.LyricsOf((_first, LyricVoice.Any));
        foreach (var (mode, duet) in new[] { (SingingMode.Duet, (DuetKind?)DuetKind.Together), (SingingMode.Duel, null) })
        {
            var lanes = Casting.Assign(Songs.Of(_first), lyrics, mode, duet, 2);
            Assert.All(lanes, l => Assert.Equal(_first.Notes.Count, l.Passages.Sum(p => p.Notes.Count)));
            var cards = Score(lanes, new Singer().Sing(_first.Notes), new Singer { Unsure = 100, Octaves = -1 }.Sing(_first.Notes));
            Assert.True(cards[0].Total > cards[1].Total + 10);
        }
    }

    [Fact]
    public void Voz_do_outro_ouvida_de_longe_nao_vale_para_quem_esta_calado()
    {
        var lyrics = Songs.LyricsOf((_first, LyricVoice.Any));
        var lanes = Casting.Assign(Songs.Of(_first), lyrics, SingingMode.Duet, DuetKind.Together, 2);
        var ana = new Singer().Sing(_first.Notes);

        var silent = Score(lanes, ana, new Singer { LevelDb = -42, LateMs = 12 }.Sing(_first.Notes));
        Assert.InRange(silent[0].Total!.Value, 98, 100);
        Assert.Null(silent[1].Total);
        Assert.Contains(ScoreIssue.TooLittleVoice, silent[1].Issues);

        // Em uníssono, com cada um no seu microfone, as duas vozes valem.
        Assert.All(Score(lanes, ana, new Singer { LevelDb = -25 }.Sing(_first.Notes)), c => Assert.InRange(c.Total!.Value, 98, 100));
    }

    [Fact]
    public void Um_de_cada_vez_ninguem_e_confundido_com_quem_cantou_antes()
    {
        // As mesmas medidas do caso anterior: agora, a voz fraca é de quem cantou sozinho e longe do microfone.
        var lane = Songs.LaneOf(_first);
        var turns = new Analysis([new(lane, new Singer().Sing(_first.Notes), true), new(lane, new Singer { LevelDb = -42, LateMs = 12 }.Sing(_first.Notes), true)], 0, new ScoringSettings()) { InTurns = true };
        Assert.All(Scorer.Score(turns), c => Assert.InRange(c.Total!.Value, 98, 100));
        Assert.Null(Scorer.Score(turns with { InTurns = false })[1].Total);
        Assert.True(AnalysisFile.Read(AnalysisFile.Write(turns)).InTurns);
    }

    [Fact]
    public void Sozinho_numa_musica_de_duas_vozes_pode_seguir_qualquer_uma()
    {
        // As quatro primeiras linhas são iguais para as duas vozes; nas outras, cada uma tem a sua melodia.
        var second = new MelodyPart("Beto", [.. _second.Notes.Zip(_first.Notes).Select(p => p.First.Line < 4 ? p.Second with { Midi = p.Second.Midi - 12 } : p.First)]);
        var lyrics = Songs.LyricsOf((_first, LyricVoice.First), (second, LyricVoice.Second));
        var lane = Assert.Single(Casting.Assign(Songs.Of(_first, second), lyrics, SingingMode.Solo, null, 1));
        Assert.Contains(lane.Passages, p => p.Alternative is null);
        Assert.Contains(lane.Passages, p => p.Alternative is not null);

        foreach (var part in new[] { _first, second })
        {
            var card = Assert.Single(Score([lane], new Singer().Sing(part.Notes)));
            Assert.InRange(card.Total!.Value, 97, 100);
            Assert.Equal(part.Notes.Count, card.Notes.Count);
        }

        // Uma melodia que não é de nenhuma das duas continua errada.
        Assert.True(Score([lane], new Singer { Cents = 300 }.Sing(_first.Notes))[0].Total < 35);
    }

    [Fact]
    public void Sem_letra_as_frases_da_melodia_marcam_a_vez()
    {
        var lanes = Casting.Assign(Songs.Of(_first), Lyrics.Empty, SingingMode.Duet, DuetKind.Alternating, 2);
        Assert.Equal([0, 1, 4, 5, 8, 9], lanes[0].Passages.SelectMany(p => p.Notes).Select(n => n.Line).Distinct());
        Assert.Equal([2, 3, 6, 7, 10, 11], lanes[1].Passages.SelectMany(p => p.Notes).Select(n => n.Line).Distinct());
    }

    private static IReadOnlyList<ScoreCard> Score(IReadOnlyList<Lane> lanes, params VoiceTrack[] tracks)
        => Scorer.Score(new Analysis([.. lanes.Zip(tracks, (lane, track) => new AnalyzedVoice(lane, track, true))], 0, new ScoringSettings()));
}
