using KaraokePro.Core.Library;
using KaraokePro.Core.Music;
using KaraokePro.Core.Queue;

namespace KaraokePro.Scoring;

/// <summary>Um trecho da melodia.</summary>
/// <param name="Alternative">
/// Onde a música tem duas vozes diferentes ao mesmo tempo, quem canta sozinho pode seguir qualquer uma:
/// vale a que combinar melhor com o que foi cantado.
/// </param>
public sealed record Passage(IReadOnlyList<MelodyNote> Notes, IReadOnlyList<MelodyNote>? Alternative = null);

/// <summary>O que se espera de uma voz do começo ao fim da música. A linha de cada nota é a da letra na tela.</summary>
public sealed record Lane(IReadOnlyList<Passage> Passages)
{
    /// <summary>Quando acaba a última nota que vale pontos.</summary>
    public double EndMs => Passages.SelectMany(p => p.Notes.Concat(p.Alternative ?? [])).Where(n => n.Kind != NoteKind.Freestyle).Select(n => n.EndMs).DefaultIfEmpty().Max();

    /// <summary>Há alguma nota que vale pontos entre estes dois pontos da música?</summary>
    public bool HasNotes(double fromMs, double toMs)
        => Passages.SelectMany(p => p.Notes.Concat(p.Alternative ?? [])).Any(n => n.Kind != NoteKind.Freestyle && n.EndMs > fromMs && n.StartMs < toMs);
}

/// <summary>Distribui a melodia entre os microfones pela mesma regra que pinta a letra na televisão.</summary>
public static class Casting
{
    /// <summary>Notas de partes diferentes que começam juntas, na mesma altura, são a mesma nota.</summary>
    private const double SameNoteMs = 120;

    /// <summary>Sobreposição menor que isto é só uma parte entrando em cima da respiração da outra.</summary>
    private const double SimultaneousMs = 400;

    /// <param name="melody">Já com o acerto de tempo da música.</param>
    /// <param name="lyrics">A letra como o arquivo a escreveu, com o mesmo acerto.</param>
    /// <param name="voices">Quantos microfones serão avaliados.</param>
    public static IReadOnlyList<Lane> Assign(Melody melody, Lyrics lyrics, SingingMode mode, DuetKind? duet, int voices)
    {
        lyrics = lyrics.Lines.Count > 0 ? lyrics : PhrasesOf(melody);
        var sheet = VoicePlan.Assign(lyrics, mode, duet).Lines;
        if (mode == SingingMode.Duet && voices > 1)
        {
            if (melody.Parts.Count > 1 && VoicePlan.FollowsParts(lyrics, duet))
            {
                return [.. Voices.Select((voice, i) => new Lane([new Passage(Place(melody.Parts[i], sheet, voice))]))];
            }

            if (duet == DuetKind.Alternating)
            {
                var whole = Whole(melody, sheet);
                return [.. Voices.Select(voice => LinesOf(voice, whole, sheet))];
            }
        }

        return [.. Enumerable.Repeat(Whole(melody, sheet), voices)];
    }

    private static LyricVoice[] Voices => [LyricVoice.First, LyricVoice.Second];

    /// <summary>A melodia inteira para uma voz só.</summary>
    private static Lane Whole(Melody melody, IReadOnlyList<LyricLine> sheet)
    {
        if (melody.Parts.Count < 2)
        {
            return new Lane([.. melody.Parts.Select(p => new Passage(Place(p, sheet, LyricVoice.Any)))]);
        }

        // Frases das duas partes que se cruzam no tempo formam um trecho com duas opções.
        var phrases = Voices
            .SelectMany((voice, i) => Place(melody.Parts[i], sheet, voice).GroupBy(n => n.Line).Select(g => (Part: i, Notes: g.ToList())))
            .OrderBy(p => p.Notes[0].StartMs)
            .ToList();
        var passages = new List<Passage>();
        for (var next = 0; next < phrases.Count;)
        {
            var options = new List<MelodyNote>[] { [], [] };
            var end = double.NegativeInfinity;
            do
            {
                options[phrases[next].Part].AddRange(phrases[next].Notes);
                end = Math.Max(end, phrases[next].Notes[^1].EndMs);
                next++;
            }
            while (next < phrases.Count && end - phrases[next].Notes[0].StartMs > SimultaneousMs);

            passages.Add(options switch
            {
                [var first, []] => new Passage(first),
                [[], var second] => new Passage(second),
                _ => AreSame(options[0], options[1]) ? new Passage(options[0]) : new Passage(options[0], options[1]),
            });
        }

        return new Lane(passages);
    }

    private static bool AreSame(List<MelodyNote> a, List<MelodyNote> b)
        => a.Count == b.Count && a.Zip(b).All(p => Math.Abs(p.First.StartMs - p.Second.StartMs) <= SameNoteMs && (p.First.Midi - p.Second.Midi) % 12 == 0);

    /// <summary>Só o que está nas linhas desta voz.</summary>
    private static Lane LinesOf(LyricVoice voice, Lane lane, IReadOnlyList<LyricLine> sheet)
    {
        List<MelodyNote> Mine(IEnumerable<MelodyNote> notes) => [.. notes.Where(n => IsFor(voice, sheet[n.Line]))];
        return new Lane([.. lane.Passages
            .Select(p => new Passage(Mine(p.Notes), p.Alternative is null ? null : Mine(p.Alternative)))
            .Where(p => p.Notes.Count > 0 || p.Alternative is { Count: > 0 })]);
    }

    private static bool IsFor(LyricVoice voice, LyricLine line) => voice == LyricVoice.Any || line.Voice is LyricVoice.Any or LyricVoice.Both || line.Voice == voice;

    /// <summary>Liga cada nota à linha da letra que está na tela quando ela soa.</summary>
    private static List<MelodyNote> Place(MelodyPart part, IReadOnlyList<LyricLine> sheet, LyricVoice voice)
    {
        var lines = Enumerable.Range(0, sheet.Count).Where(i => IsFor(voice, sheet[i])).ToList();
        if (lines.Count == 0)
        {
            lines = [.. Enumerable.Range(0, sheet.Count)];
        }

        var next = 0;
        var notes = new List<MelodyNote>(part.Notes.Count);
        foreach (var note in part.Notes)
        {
            var middle = (note.StartMs + note.EndMs) / 2;
            while (next + 1 < lines.Count && Distance(sheet[lines[next + 1]], middle) <= Distance(sheet[lines[next]], middle))
            {
                next++;
            }

            notes.Add(note with { Line = lines[next] });
        }

        return notes;
    }

    private static double Distance(LyricLine line, double ms) => Math.Max(0, Math.Max(line.StartMs - ms, ms - line.EndMs));

    /// <summary>Sem letra, as frases da própria melodia fazem o papel das linhas.</summary>
    private static Lyrics PhrasesOf(Melody melody) => new(LyricsKind.None, [.. melody.Parts
        .SelectMany((part, i) => part.Notes.GroupBy(n => n.Line).Select(g => new LyricLine(
            g.Min(n => n.StartMs), g.Max(n => n.EndMs), melody.Parts.Count > 1 ? Voices[i] : LyricVoice.Any, [])))
        .OrderBy(l => l.StartMs)]);
}
