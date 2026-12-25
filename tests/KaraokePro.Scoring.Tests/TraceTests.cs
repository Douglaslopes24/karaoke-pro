using KaraokePro.Core.Music;

namespace KaraokePro.Scoring.Tests;

public sealed class TraceTests
{
    private readonly MelodyPart _song = Songs.Part(lines: 6);

    [Fact]
    public void A_linha_da_voz_cai_em_cima_da_melodia_mesmo_atrasada_e_em_outra_oitava()
    {
        var track = new Singer { LateMs = 200, Octaves = -1, Vibrato = 60 }.Sing(_song.Notes);
        var points = Draw(track, alignmentMs: 200);

        Assert.True(points.Count > 1000);
        Assert.InRange(points.Count(p => p.IsHit) / (double)points.Count, 0.97, 1);
        foreach (var note in _song.Notes)
        {
            var mine = points.Where(p => p.SongMs > note.StartMs + 80 && p.SongMs < note.EndMs - 80).ToList();
            Assert.NotEmpty(mine);
            Assert.All(mine, p => Assert.Equal(note.Midi, p.Note, 0.2));
        }
    }

    [Fact]
    public void Fora_do_tom_ela_aparece_onde_a_voz_esta()
    {
        var points = Draw(new Singer { Cents = 150, Vibrato = 0 }.Sing(_song.Notes));
        Assert.All(points, p => Assert.False(p.IsHit));
        var note = _song.Notes[10];
        Assert.Equal(note.Midi + 1.5, points.First(p => p.SongMs > (note.StartMs + note.EndMs) / 2).Note, 0.05);
    }

    [Fact]
    public void Um_pedaco_do_meio_e_igual_ao_mesmo_pedaco_da_musica_inteira()
    {
        var track = new Singer { Unsure = 40 }.Sing(_song.Notes);
        var whole = Draw(track).Where(p => p.SongMs is >= 9000 and <= 9600);
        Assert.Equal(whole, Draw(track, from: 9000, to: 9600));
        Assert.InRange(Draw(track, every: 4).Count, whole.Count(), Draw(track).Count / 3);
    }

    [Fact]
    public void O_que_vazou_do_outro_microfone_nao_e_desenhado()
    {
        var ana = new Singer().Sing(_song.Notes);
        var leaked = new Singer { LevelDb = -40 }.Sing(_song.Notes);
        Assert.NotEmpty(Draw(leaked));
        Assert.Empty(Draw(leaked, other: ana));
        Assert.NotEmpty(Draw(ana, other: leaked));
    }

    [Fact]
    public void A_copia_acompanha_o_original_sem_refazer_o_que_ja_tem()
    {
        var source = new Singer().Sing(_song.Notes);
        var (original, copy) = (new VoiceTrack(), new VoiceTrack());
        foreach (var sample in source.Samples)
        {
            original.Add(sample);
        }

        copy.Follow(original, 0);
        original.Rewind(8000);
        var same = original.Count;
        original.Add(new VoiceSample(8000, -10, 61, 1, SampleFlags.Voice | SampleFlags.AfterReturn));
        copy.Follow(original, same);
        Assert.Equal(original.Samples.ToArray(), copy.Samples.ToArray());
    }

    private IReadOnlyList<TracePoint> Draw(VoiceTrack track, VoiceTrack? other = null, double alignmentMs = 0, double from = 0, double to = 90_000, int every = 1)
        => VoiceTrace.Draw(new AnalyzedVoice(Songs.LaneOf(_song), track, true), other, alignmentMs, 0, new ScoringSettings(), from, to, every);
}
