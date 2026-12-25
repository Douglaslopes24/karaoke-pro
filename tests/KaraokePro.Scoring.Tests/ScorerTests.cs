using System.IO.Compression;
using System.Text.Json;
using KaraokePro.Core.Music;
using KaraokePro.Core.Performances;

namespace KaraokePro.Scoring.Tests;

public sealed class ScorerTests
{
    /// <summary>Mi, Fá, Mi, Fá...</summary>
    private static readonly MelodyPart MiFa = new("", [.. Enumerable.Range(0, 48).Select(i => new MelodyNote(1000 + (i * 400), 1390 + (i * 400), 64 + (i % 2), NoteKind.Normal, i / 8, "la"))]);

    private readonly MelodyPart _song = Songs.Part(lines: 16);

    [Fact]
    public void Quem_canta_certo_ganha_nota_alta_e_cada_erro_desconta_na_sua_medida()
    {
        var totals = new[] { 0, 40, 80, 150, 250 }.Select(cents => Songs.Score(_song, new Singer { Unsure = cents }.Sing(_song.Notes)).Total!.Value).ToList();

        Assert.InRange(totals[0], 98, 100);
        Assert.InRange(totals[1], 90, 98);
        Assert.InRange(totals[2], 68, 85);
        Assert.InRange(totals[3], 40, 65);
        Assert.InRange(totals[4], 0, 40);
        Assert.All(totals.Zip(totals.Skip(1)), p => Assert.True(p.First > p.Second));
    }

    [Fact]
    public void Outra_oitava_e_vibrato_nao_custam_nada()
    {
        Assert.InRange(Songs.Score(_song, new Singer { Octaves = -1 }.Sing(_song.Notes)).Total!.Value, 98, 100);
        Assert.InRange(Songs.Score(_song, new Singer { Octaves = 1, Vibrato = 70 }.Sing(_song.Notes)).Total!.Value, 97, 100);
    }

    [Fact]
    public void Voz_que_nao_segue_a_melodia_quase_nao_pontua()
    {
        var others = new Dictionary<string, VoiceTrack>
        {
            ["uma nota só"] = new Singer { Drone = 64 }.Sing(_song.Notes),
            ["outra música"] = new Singer().Sing(Songs.Part(seed: 9, lines: 16).Notes),
            ["dois tons acima"] = new Singer { Cents = 400 }.Sing(_song.Notes),
        };
        foreach (var (name, track) in others)
        {
            Assert.True(Songs.Score(_song, track).Total < 25, name);
        }
    }

    [Fact]
    public void Silencio_e_voz_de_menos_nao_viram_numero()
    {
        foreach (var track in new[] { new Singer().Sing([], 90_000), new Singer().Sing(_song.Notes.Take(4), 90_000), new VoiceTrack() })
        {
            var card = Songs.Score(_song, track);
            Assert.Null(card.Total);
            Assert.Equal(Confidence.Unreliable, card.Confidence);
            Assert.Contains(ScoreIssue.TooLittleVoice, card.Issues);
        }
    }

    [Fact]
    public void Cada_criterio_cuida_do_seu_assunto()
    {
        var outOfTune = Songs.Score(_song, new Singer { Cents = 75 }.Sing(_song.Notes)).Criteria;
        Assert.InRange(outOfTune.Pitch, 0, 65);
        Assert.InRange(outOfTune.Rhythm!.Value, 95, 100);
        Assert.InRange(outOfTune.Continuity, 98, 100);

        var outOfTime = Songs.Score(_song, new Singer { LooseMs = 220 }.Sing(_song.Notes)).Criteria;
        Assert.InRange(outOfTime.Pitch, 90, 100);
        Assert.InRange(outOfTime.Rhythm!.Value, 50, 85);

        var halfSung = Songs.Score(_song, new Singer { Every = 2 }.Sing(_song.Notes));
        Assert.InRange(halfSung.Criteria.Pitch, 98, 100);
        Assert.InRange(halfSung.Criteria.Accuracy, 40, 60);
        Assert.InRange(halfSung.Criteria.Continuity, 50, 80);
        Assert.InRange(halfSung.Coverage, 0.45, 0.6);
        Assert.InRange(halfSung.Total!.Value, 40, 65);
    }

    [Theory]
    [InlineData(70)]
    [InlineData(-70)]
    public void Desafinar_sempre_para_o_mesmo_lado_nao_custa_ritmo_nem_nas_trocas_de_meio_tom(double cents)
    {
        // A 70 centésimos do tom, a voz fica mais perto da nota vizinha do que da certa.
        var card = Songs.Score(MiFa, new Singer { Cents = cents }.Sing(MiFa.Notes));
        Assert.InRange(card.Criteria.Rhythm!.Value, 98, 100);
        Assert.All(card.Notes, n => Assert.InRange(n.OnsetMs ?? 0, -40, 40));
    }

    [Fact]
    public void Voz_que_nao_mudou_de_altura_nao_tem_troca_para_medir()
    {
        // Parada entre o Mi e o Fá, caindo um pouco no fim de cada nota, como toda voz.
        var track = new VoiceTrack();
        for (var ms = 0.0; ms < MiFa.Notes[^1].EndMs + 500; ms += VoiceSample.StepMs)
        {
            var note = MiFa.Notes.LastOrDefault(n => n.StartMs <= ms && ms < n.EndMs);
            track.Add(note.EndMs > 0
                ? new VoiceSample(ms, -18, ms < note.EndMs - 90 ? 64.6 : 64.4, 0.95, SampleFlags.Voice)
                : new VoiceSample(ms, -60, 0, 0, SampleFlags.None));
        }

        // Só dá para medir a primeira entrada.
        Assert.Single(Songs.Score(MiFa, track).Notes, n => n.OnsetMs is not null);
    }

    [Fact]
    public void Quem_nunca_para_de_cantar_nao_ganha_o_ritmo()
    {
        var hum = new Singer().Sing([new MelodyNote(0, _song.Notes[^1].EndMs + 1000, 64, NoteKind.Normal, 0, "")]);
        Assert.InRange(Songs.Score(_song, hum).Criteria.Rhythm!.Value, 0, 10);
    }

    [Fact]
    public void Atraso_igual_na_musica_inteira_e_descontado_ate_onde_a_medicao_permite()
    {
        // Com as notas emendadas, a voz só troca de altura depois da consoante.
        var residue = Songs.Score(_song, new Singer { LateMs = 90, ConsonantMs = 20, RingMs = 35 }.Sing(_song.Notes));
        Assert.InRange(residue.AlignmentMs, 100, 120);
        Assert.InRange(residue.Total!.Value, 98, 100);

        // Um Bluetooth que ninguém mediu.
        var unmeasured = Songs.Score(_song, new Singer { LateMs = 300, ConsonantMs = 20, RingMs = 35 }.Sing(_song.Notes), isDelayMeasured: false);
        Assert.InRange(unmeasured.AlignmentMs, 310, 330);
        Assert.InRange(unmeasured.Total!.Value, 98, 100);

        // Com o atraso medido, trezentos milissegundos são de quem canta.
        var late = Songs.Score(_song, new Singer { LateMs = 300, ConsonantMs = 20, RingMs = 35 }.Sing(_song.Notes));
        Assert.InRange(late.AlignmentMs, 100, 120);
        Assert.InRange(late.Criteria.Rhythm!.Value, 0, 55);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void O_fim_de_cada_nota_soando_um_pouco_mais_nao_e_atraso(double lateMs)
    {
        // Notas separadas, como nos arquivos em grade: a voz ainda aparece no intervalo entre elas.
        var notes = Enumerable.Range(0, 64).Select(i => new MelodyNote(1000 + (i * 400), 1340 + (i * 400), 60 + (i * 5 % 8), NoteKind.Normal, i / 8, "la"));
        var song = new MelodyPart("", [.. notes]);
        var card = Songs.Score(song, new Singer { LateMs = lateMs, ConsonantMs = 20, RingMs = 35 }.Sing(song.Notes));
        Assert.Equal(lateMs, card.AlignmentMs);
    }

    [Theory]
    [InlineData(4, Confidence.Flagged)]
    [InlineData(25, Confidence.Unreliable)]
    public void Som_que_faltou_nao_conta_como_erro_mas_tira_a_confianca(int missingNotes, Confidence expected)
    {
        var (from, to) = (_song.Notes[30].StartMs - 5, _song.Notes[30 + missingNotes].StartMs - 5);
        var card = Songs.Score(_song, Without(new Singer().Sing(_song.Notes), from, to, SampleFlags.AfterBreak));

        Assert.Equal(expected, card.Confidence);
        Assert.Equal([ScoreIssue.MissingSound], card.Issues);
        Assert.Equal(missingNotes, card.Notes.Count(n => !n.IsHeard));
        Assert.InRange(card.Criteria.Accuracy, 98, 100);
        Assert.Equal(expected == Confidence.Flagged, card.Total is > 98);
    }

    [Fact]
    public void Musica_pulada_ou_repetida_fica_marcada()
    {
        var skipped = Songs.Score(_song, Without(new Singer().Sing(_song.Notes), _song.Notes[30].StartMs - 5, _song.Notes[35].StartMs - 5, SampleFlags.AfterSkip));
        Assert.Equal([ScoreIssue.SongSkipped], skipped.Issues);
        Assert.Equal(Confidence.Flagged, skipped.Confidence);
        Assert.InRange(skipped.Total!.Value, 98, 100);

        // Pular só a introdução não muda nada: nenhuma nota ficou para trás.
        var intro = Songs.Score(_song, Without(new Singer().Sing(_song.Notes), 500, 3000, SampleFlags.AfterSkip));
        Assert.Equal(Confidence.Reliable, intro.Confidence);

        // A primeira tentativa foi ruim; a música voltou, e vale a segunda.
        var track = new Singer { Cents = 300 }.Sing(_song.Notes, 30_000);
        track.Rewind(8000);
        Assert.InRange(track.UntilMs, 7980, 8000);
        var second = new Singer().Sing(_song.Notes);
        var first = second.IndexOf(8000);
        for (var i = first; i < second.Count; i++)
        {
            track.Add(second.Samples[i] with { Flags = second.Samples[i].Flags | (i == first ? SampleFlags.AfterReturn : 0) });
        }

        var repeated = Songs.Score(_song, track);
        Assert.Equal([ScoreIssue.SongRepeated], repeated.Issues);
        Assert.InRange(repeated.Total!.Value, 80, 99);
    }

    [Theory]
    [InlineData(20, Confidence.Flagged)]
    [InlineData(60, Confidence.Unreliable)]
    public void Entrada_estourada_tira_a_confianca(int percent, Confidence expected)
    {
        var track = new Singer().Sing(_song.Notes);
        for (var i = 0; i < track.Count; i++)
        {
            if (i % 100 < percent)
            {
                track.Samples[i] = track.Samples[i] with { Flags = track.Samples[i].Flags | SampleFlags.Clipped };
            }
        }

        var card = Songs.Score(_song, track);
        Assert.Equal((expected, true), (card.Confidence, card.Issues.SequenceEqual([ScoreIssue.Distorted])));
    }

    [Fact]
    public void Durante_a_musica_so_conta_o_que_ja_passou()
    {
        var track = new Singer { Unsure = 50, LooseMs = 40 }.Sing(_song.Notes);
        var half = _song.Notes[55];
        var analysis = new Analysis([new AnalyzedVoice(Songs.LaneOf(_song), track, true)], 0, new ScoringSettings());

        var live = Assert.Single(Scorer.Score(analysis, half.EndMs + 50));
        Assert.Equal(56, live.Notes.Count);
        Assert.Equal(8, live.Lines.Count);
        Assert.InRange(live.Total!.Value, 80, 98);
        Assert.Null(Assert.Single(Scorer.Score(analysis, _song.Notes[2].StartMs)).Total);

        // No fim, as linhas que já tinham sido avaliadas continuam com a mesma avaliação.
        var final = Assert.Single(Scorer.Score(analysis));
        Assert.Equal(16, final.Lines.Count);
        Assert.All(live.Lines.Zip(final.Lines), p => Assert.Equal(p.First.Score, p.Second.Score, 5.0));
    }

    [Fact]
    public void Pesos_e_tolerancias_mudam_a_conta()
    {
        var track = new Singer { Unsure = 60, LooseMs = 120 }.Sing(_song.Notes);
        var normal = Songs.Score(_song, track);
        var onlyRhythm = Songs.Score(_song, track, rules: new ScoringSettings { PitchWeight = 0, AccuracyWeight = 0, ContinuityWeight = 0 });
        Assert.Equal(onlyRhythm.Criteria.Rhythm!.Value, onlyRhythm.Total!.Value, 0.11);
        Assert.Equal(normal.Criteria, onlyRhythm.Criteria);

        var relaxed = Songs.Score(_song, track, rules: new ScoringSettings { PitchTolerance = 50, RhythmTolerance = 150 });
        var strict = Songs.Score(_song, track, rules: new ScoringSettings { PitchTolerance = 20, RhythmTolerance = 50 });
        Assert.True(relaxed.Criteria.Pitch > normal.Criteria.Pitch && normal.Criteria.Pitch > strict.Criteria.Pitch);
        Assert.True(relaxed.Criteria.Rhythm > normal.Criteria.Rhythm && normal.Criteria.Rhythm > strict.Criteria.Rhythm);

        var nothing = new ScoringSettings { PitchWeight = 0, AccuracyWeight = 0, RhythmWeight = 0, ContinuityWeight = -4, PitchTolerance = 900 }.Normalize();
        Assert.Equal((new ScoringSettings().PitchWeight, 80), (nothing.PitchWeight, nothing.PitchTolerance));
    }

    [Fact]
    public void Canta_se_com_a_afinacao_da_gravacao()
    {
        var track = new Singer { Cents = 45 }.Sing(_song.Notes);
        Assert.InRange(Songs.Score(_song, track, tuningCents: 45).Total!.Value, 98, 100);
        Assert.InRange(Songs.Score(_song, track).Criteria.Pitch, 60, 92);
    }

    [Fact]
    public void Nota_dourada_vale_em_dobro_a_falada_so_ritmo_e_a_livre_nada()
    {
        // A segunda metade é cantada errada: quanto mais ela vale, menor a nota.
        VoiceTrack Sing(MelodyPart part) => new Singer().Sing([.. part.Notes.Select((n, i) => i < 56 ? n : n with { Midi = n.Midi + 5 })]);
        double Total(NoteKind kind)
        {
            var part = new MelodyPart(null, [.. _song.Notes.Select((n, i) => i < 56 ? n : n with { Kind = kind })]);
            return Songs.Score(part, Sing(_song)).Total!.Value;
        }

        var (normal, golden, rap, free) = (Total(NoteKind.Normal), Total(NoteKind.Golden), Total(NoteKind.Rap), Total(NoteKind.Freestyle));
        Assert.True(golden < normal - 5, $"dourada {golden}, normal {normal}");
        Assert.InRange(rap, 98, 100);
        Assert.InRange(free, 98, 100);
    }

    [Fact]
    public void Refeita_a_partir_do_que_foi_guardado_a_nota_e_identica()
    {
        var alternative = Songs.Part(seed: 9, lines: 16);
        var first = new AnalyzedVoice(new Lane([new Passage([.. _song.Notes.Take(56)]), new Passage([.. _song.Notes.Skip(56)], [.. alternative.Notes.Skip(56)])]), new Singer { Unsure = 45, LooseMs = 60, LateMs = 41 }.Sing(_song.Notes), true);
        var second = new AnalyzedVoice(Songs.LaneOf(alternative), new Singer { Unsure = 90, LateMs = 230 }.Sing(alternative.Notes), false);
        var analysis = new Analysis([first, second], 12.34, new ScoringSettings { PitchTolerance = 33 }) { Verses = ["Minha terra tem palmeiras,", "Onde canta o sabiá;"] };

        var file = AnalysisFile.Write(analysis);
        var restored = AnalysisFile.Read(file);

        Assert.Equal(analysis.Rules, restored.Rules);
        Assert.Equal(analysis.Verses, restored.Verses);
        Assert.Equal(first.Track.Samples.ToArray(), restored.Voices[0].Track.Samples.ToArray());
        Assert.Equal(JsonSerializer.Serialize(Scorer.Score(analysis)), JsonSerializer.Serialize(Scorer.Score(restored)));
        Assert.InRange(file.Length, 1000, 60_000);

        Assert.Throws<InvalidDataException>(() => AnalysisFile.Read([]));
        Assert.Throws<InvalidDataException>(() => AnalysisFile.Read([9, 1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => AnalysisFile.Read(file[..(file.Length / 2)]));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void Analises_guardadas_por_versoes_antigas_continuam_abrindo(byte format, int missing)
    {
        // Os arquivos antigos só não tinham o que foi acrescentado no fim: a letra e, depois, se foi um de cada vez.
        var analysis = new Analysis([new AnalyzedVoice(Songs.LaneOf(_song), new Singer { Unsure = 45 }.Sing(_song.Notes), true)], 0, new ScoringSettings());
        using var content = new MemoryStream();
        using (var packed = new BrotliStream(new MemoryStream(AnalysisFile.Write(analysis)[1..]), CompressionMode.Decompress))
        {
            packed.CopyTo(content);
        }

        using var old = new MemoryStream();
        old.WriteByte(format);
        using (var packed = new BrotliStream(old, CompressionLevel.Fastest, leaveOpen: true))
        {
            packed.Write(content.ToArray().AsSpan(..^missing));
        }

        var restored = AnalysisFile.Read(old.ToArray());
        Assert.False(restored.InTurns);
        Assert.Empty(restored.Verses);
        Assert.Equal(JsonSerializer.Serialize(Scorer.Score(analysis)), JsonSerializer.Serialize(Scorer.Score(restored)));
    }

    private static VoiceTrack Without(VoiceTrack track, double fromMs, double toMs, SampleFlags after)
    {
        var rest = new VoiceTrack();
        var isAfter = false;
        foreach (var sample in track.Samples)
        {
            if (sample.SongMs >= fromMs && sample.SongMs < toMs)
            {
                isAfter = true;
                continue;
            }

            rest.Add(isAfter ? sample with { Flags = sample.Flags | after } : sample);
            isAfter = false;
        }

        return rest;
    }
}
