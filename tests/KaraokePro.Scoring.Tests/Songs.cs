using KaraokePro.Core.Library;
using KaraokePro.Core.Music;

namespace KaraokePro.Scoring.Tests;

/// <summary>Uma pessoa cantando uma melodia, com os defeitos que o teste pedir. Mede o que um microfone mediria.</summary>
internal sealed record Singer
{
    private readonly Random _random = new(11);

    /// <summary>Quanto canta acima do tom, em centésimos.</summary>
    public double Cents { get; init; }

    /// <summary>Cada nota sai num tom um pouco diferente: desvio-padrão em centésimos.</summary>
    public double Unsure { get; init; }

    public double Vibrato { get; init; } = 25;

    /// <summary>Atraso igual na música inteira.</summary>
    public double LateMs { get; init; }

    /// <summary>Cada nota entra um pouco antes ou depois: desvio-padrão.</summary>
    public double LooseMs { get; init; }

    public int Octaves { get; init; }

    /// <summary>Canta tudo numa nota só.</summary>
    public double? Drone { get; init; }

    /// <summary>De cada quantas notas canta uma.</summary>
    public int Every { get; init; } = 1;

    public double LevelDb { get; init; } = -18;

    /// <summary>Consoantes e respiração: quanto falta no começo de cada nota.</summary>
    public double ConsonantMs { get; init; } = 35;

    /// <summary>Quanto a voz ainda é medida depois do fim de cada nota.</summary>
    public double RingMs { get; init; }

    /// <summary>O que o microfone mediu do começo ao fim da música.</summary>
    public VoiceTrack Sing(IEnumerable<MelodyNote> melody, double? untilMs = null)
    {
        var sung = melody.Where((_, i) => i % Every == 0).Select(n =>
        {
            var (start, off) = (LateMs + (LooseMs * Normal()), (Cents + (Unsure * Normal())) / 100);
            return (Start: n.StartMs + start + ConsonantMs, End: n.EndMs + LateMs + (LooseMs * Normal() * 0.5) + RingMs, Note: (Drone ?? n.Midi) + off + (12 * Octaves));
        }).ToList();
        var track = new VoiceTrack();
        var until = untilMs ?? sung.Max(s => s.End) + 2000;
        for (var ms = 3.7; ms < until; ms += VoiceSample.StepMs)
        {
            var at = sung.FindLastIndex(s => ms >= s.Start && ms < s.End);
            track.Add(at < 0
                ? new VoiceSample(ms, -60, 0, 0, SampleFlags.None)
                : new VoiceSample(ms, LevelDb, sung[at].Note + (Vibrato / 100 * Math.Sin(Math.Tau * 5.5 * ms / 1000)), 0.95, SampleFlags.Voice));
        }

        return track;
    }

    private double Normal() => Math.Sqrt(-2 * Math.Log(1 - _random.NextDouble())) * Math.Cos(Math.Tau * _random.NextDouble());
}

/// <summary>Músicas de mentira com melodia de verdade.</summary>
internal static class Songs
{
    private static readonly int[] Steps = [0, 2, 4, 5, 7, 9, 11, 12];

    /// <summary>Frases de sete notas com uma respiração entre elas.</summary>
    public static MelodyPart Part(int seed = 5, int lines = 12, double startMs = 4000, double beatMs = 380, int key = 60, string? name = null)
    {
        var random = new Random(seed);
        var notes = new List<MelodyNote>();
        var (at, step) = (startMs, 2);
        for (var line = 0; line < lines; line++)
        {
            for (var i = 0; i < 7; i++)
            {
                var length = i == 6 ? beatMs * 2.5 : beatMs * random.Next(1, 3);
                notes.Add(new MelodyNote(at, at + (length * 0.95), key + Steps[step], NoteKind.Normal, line, "lá"));
                at += length;
                step = Math.Clamp(step + (random.Next(1, 3) * (random.Next(2) == 0 ? -1 : 1)), 0, Steps.Length - 1);
                if (notes.Count > 1 && notes[^1].Midi == notes[^2].Midi)
                {
                    step = (step + 3) % Steps.Length;
                }
            }

            at += 900;
        }

        return new MelodyPart(name, notes);
    }

    public static Melody Of(params MelodyPart[] parts) => new(parts);

    /// <summary>A letra com uma linha por frase.</summary>
    public static Lyrics LyricsOf(params (MelodyPart Part, LyricVoice Voice)[] parts) => new(LyricsKind.Word, [.. parts
        .SelectMany(p => p.Part.Notes.GroupBy(n => n.Line).Select(g => new LyricLine(g.First().StartMs, g.Last().EndMs, p.Voice, [.. g.Select(n => new LyricSyllable(n.StartMs, n.EndMs, n.Text))])))
        .OrderBy(l => l.StartMs)]);

    public static Lane LaneOf(MelodyPart part) => new([new Passage(part.Notes)]);

    public static ScoreCard Score(MelodyPart part, VoiceTrack track, bool isDelayMeasured = true, ScoringSettings? rules = null, double tuningCents = 0)
        => Assert.Single(Scorer.Score(new Analysis([new AnalyzedVoice(LaneOf(part), track, isDelayMeasured)], tuningCents, rules ?? new ScoringSettings())));
}
