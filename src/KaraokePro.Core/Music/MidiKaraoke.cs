using System.Text.RegularExpressions;
using KaraokePro.Core.Library;

namespace KaraokePro.Core.Music;

/// <summary>O que um MIDI ou KAR oferece ao karaokê.</summary>
/// <param name="Problem">Por que não há melodia de referência, quando ela falta.</param>
public sealed record MidiKaraoke(string? Title, string? Artist, Lyrics Lyrics, Melody? Melody, string? Problem, double DurationMs)
{
    /// <summary>Trilha e canal de cada voz da melodia, para baixar a guia na reprodução.</summary>
    public IReadOnlyList<(int Track, int Channel)> MelodyChannels { get; init; } = [];
}

/// <summary>
/// Tira a letra e a melodia de um MIDI. A melodia só é aceita quando dá para comprovar qual trilha
/// é a da voz: pelas sílabas, que precisam cair junto com as notas, ou pelo nome da trilha.
/// </summary>
public static partial class MidiKaraokeReader
{
    private const int DrumChannel = 9;
    private const double OnsetToleranceMs = 95;
    private const double LineGapMs = 1100;

    [GeneratedRegex(@"\b(melod\w*|vocals?|voz(es)?|voices?|sing(er)?|canto|solista|lead\s*vo\w*|cantor\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VoiceTrackName();

    /// <summary>"Voz 1" e "Voz 2", "Vocal A" e "Vocal B": quem fez o arquivo separou as partes.</summary>
    [GeneratedRegex(@"\b(?:melod\w*|vocals?|voz|voices?|singer|cantor\w*)\s*[-_#]?\s*(1|2|a|b|i|ii|um|uma|dois|duas)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedVoice();

    public static MidiKaraoke Read(string path) => Read(MidiSong.Read(path));

    public static MidiKaraoke Read(MidiSong song)
    {
        var (title, artist) = ReadCredits(song);
        var lyrics = ReadLyrics(song);
        var (melody, voices, problem) = FindMelody(song, lyrics);
        if (melody is not null)
        {
            lyrics = AssignVoices(lyrics, melody);
        }

        return new MidiKaraoke(title, artist, lyrics, melody, problem, song.DurationMs) { MelodyChannels = [.. voices.Select(v => (v.Notes[0].Track, v.Notes[0].Channel))] };
    }

    /// <summary>
    /// Confere se a melodia de um MIDI acompanha a gravação ao lado dele. Sem isso, um MIDI de outro
    /// arranjo daria notas ruins a quem cantou bem.
    /// </summary>
    public static string? CheckSync(MidiKaraoke midi, Lyrics audioLyrics, double audioDurationMs)
    {
        if (midi.Melody is null)
        {
            return midi.Problem;
        }

        var onsets = midi.Melody.Parts.SelectMany(p => p.Notes).Select(n => n.StartMs).Order().ToArray();
        if (audioLyrics.Lines.Count >= 6)
        {
            // Cada linha da letra da gravação precisa começar junto de uma nota.
            var matched = audioLyrics.Lines.Count(l => HasOnset(onsets, l.StartMs, 350));
            return matched >= audioLyrics.Lines.Count * 0.7 ? null : "A melodia do MIDI não acompanha a letra desta gravação.";
        }

        return Math.Abs(midi.DurationMs - audioDurationMs) <= Math.Max(4000, audioDurationMs * 0.025)
            ? null
            : "O MIDI tem duração diferente da gravação; não dá para garantir que estão sincronizados.";
    }

    private static (string? Title, string? Artist) ReadCredits(MidiSong song)
    {
        // Arquivos .kar trazem "@T" duas ou três vezes no começo: título, artista e quem fez.
        var lines = song.Texts.Where(t => !t.IsLyric && t.TimeMs < 1).Select(t => TextFile.Decode(t.Bytes).Trim())
            .Where(t => t.StartsWith("@T", StringComparison.Ordinal)).Select(t => t[2..].Trim()).Where(t => t.Length > 0).ToList();
        return (lines.ElementAtOrDefault(0), lines.ElementAtOrDefault(1));
    }

    private static Lyrics ReadLyrics(MidiSong song)
    {
        // A letra está inteira numa trilha só; ganha a que tem mais sílabas.
        var source = song.Texts
            .Where(t => t.Bytes.Length > 0 && t.Bytes[0] != '@')
            .GroupBy(t => (t.Track, t.IsLyric))
            .Select(g => g.OrderBy(t => t.TimeMs).ToList())
            .Where(g => g.Count(t => t.TimeMs > 0) >= 8)
            .OrderByDescending(g => g.Count)
            .FirstOrDefault();
        if (source is null)
        {
            return Lyrics.Empty;
        }

        // A codificação é decidida pelo conjunto: uma sílaba sozinha quase nunca denuncia nada.
        var all = source.SelectMany(t => t.Bytes.Append((byte)'\u0001')).ToArray();
        var decoded = TextFile.Decode(all).Split('\u0001');
        var lines = new List<List<(double Time, string Text)>> { new() };
        for (var i = 0; i < source.Count; i++)
        {
            var text = decoded[i];
            var time = source[i].TimeMs;
            // "\" e "/" abrem parágrafo e linha no .kar; quebras de linha fazem o mesmo no .mid.
            if (text.Length > 0 && text[0] is '\\' or '/' or '\r' or '\n')
            {
                lines.Add([]);
            }

            var closes = text.Length > 1 && text[^1] is '\r' or '\n' or '/';
            var clean = text.Trim('\\', '/', '\r', '\n');
            if (clean.Length > 0)
            {
                lines[^1].Add((time, clean));
            }

            if (closes)
            {
                lines.Add([]);
            }
        }

        lines.RemoveAll(l => l.Count == 0 || l.All(s => s.Text.Trim().Length == 0));
        if (lines.Count < 3)
        {
            // Sem quebras escritas: separa pelas respirações.
            lines = SplitByGaps(lines.SelectMany(l => l));
        }

        var starts = lines.SelectMany(l => l).Select(s => s.Time).Order().ToArray();
        var result = new List<LyricLine>();
        foreach (var line in lines)
        {
            var syllables = new List<LyricSyllable>();
            foreach (var (time, text) in line)
            {
                var next = starts.FirstOrDefault(s => s > time + 1, time + 900);
                syllables.Add(new LyricSyllable(time, Math.Min(next, time + 1800), syllables.Count == 0 ? text.TrimStart() : text));
            }

            result.Add(new LyricLine(syllables[0].StartMs, syllables[^1].EndMs, LyricVoice.Any, syllables));
        }

        return result.Count == 0 ? Lyrics.Empty : new Lyrics(LyricsKind.Word, [.. result.OrderBy(l => l.StartMs)]);
    }

    private static List<List<(double Time, string Text)>> SplitByGaps(IEnumerable<(double Time, string Text)> syllables)
    {
        var lines = new List<List<(double Time, string Text)>>();
        foreach (var syllable in syllables)
        {
            var last = lines.LastOrDefault();
            var isLong = last is not null && last.Sum(s => s.Text.Length) > 34 && syllable.Text.StartsWith(' ');
            if (last is null || syllable.Time - last[^1].Time > LineGapMs || isLong)
            {
                lines.Add([]);
            }

            lines[^1].Add(syllable);
        }

        return lines;
    }

    private static (Melody? Melody, List<Candidate> Voices, string? Problem) FindMelody(MidiSong song, Lyrics lyrics)
    {
        var syllables = lyrics.Lines.SelectMany(l => l.Syllables).Where(s => s.Text.Any(char.IsLetterOrDigit)).Select(s => s.StartMs).Order().ToArray();
        var candidates = song.Notes
            .Where(n => n.Channel != DrumChannel)
            .GroupBy(n => (n.Track, n.Channel))
            .Select(g => Evaluate(song, [.. g.OrderBy(n => n.StartMs).ThenBy(n => n.Key)], syllables))
            .Where(c => c.Notes.Count >= 12 && c.Monophony >= 0.85 && c.MedianKey is >= 43 and <= 88)
            .ToList();

        var hasLyrics = syllables.Length >= 12;
        if (hasLyrics && FindWrittenDuet(candidates, syllables) is { Count: 2 } written)
        {
            return (new Melody([.. written.Select(c => ToPart(c, lyrics))]), written, null);
        }

        var accepted = candidates
            .Where(c => hasLyrics
                ? c.Recall >= (c.IsNamed ? 0.6 : 0.72) && c.Precision >= (c.IsNamed ? 0.45 : 0.6)
                : c.IsNamed)
            .OrderByDescending(c => c.Recall + c.Precision + (c.IsNamed ? 0.5 : 0))
            .ToList();

        if (accepted.Count == 0)
        {
            var duet = hasLyrics ? FindDuet(candidates, syllables) : [];
            return duet.Count > 0
                ? (new Melody([.. duet.Select(c => ToPart(c, lyrics))]), duet, null)
                : (null, [], song.Notes.Count == 0 ? "O MIDI não tem notas." : "Nenhuma trilha do MIDI pôde ser confirmada como a melodia da voz.");
        }

        return (new Melody([ToPart(accepted[0], lyrics)]), [accepted[0]], null);
    }

    /// <summary>
    /// Duas partes numeradas por quem fez o arquivo. Mesmo que uma delas sozinha cubra quase toda a
    /// letra, as duas são cantadas: ficar só com a maior tiraria a referência do segundo cantor.
    /// </summary>
    private static List<Candidate> FindWrittenDuet(List<Candidate> candidates, double[] syllables)
    {
        var numbered = candidates
            .Where(c => c.Precision >= 0.6 && c.Recall >= 0.2 && NumberedVoice().IsMatch(c.Name))
            .GroupBy(c => NumberedVoice().Match(c.Name).Groups[1].Value.ToUpperInvariant() is "1" or "A" or "I" or "UM" or "UMA")
            .Select(g => (IsFirst: g.Key, Best: g.MaxBy(c => c.Recall)!))
            .ToList();
        return numbered.Count == 2 && Cover([.. numbered.Select(n => n.Best)], syllables) >= 0.6
            ? [.. numbered.OrderByDescending(n => n.IsFirst).Select(n => n.Best)]
            : [];
    }

    /// <summary>Quanto da letra tem nota em pelo menos uma das trilhas.</summary>
    private static double Cover(List<Candidate> voices, double[] syllables)
    {
        var together = voices.SelectMany(c => c.Notes).Select(n => n.StartMs).Order().ToArray();
        return syllables.Count(s => HasOnset(together, s, OnsetToleranceMs)) / (double)syllables.Length;
    }

    /// <summary>Duas trilhas nomeadas de voz que, juntas, cobrem a letra: um dueto escrito.</summary>
    private static List<Candidate> FindDuet(List<Candidate> candidates, double[] syllables)
    {
        var named = candidates.Where(c => c.IsNamed && c.Precision >= 0.6 && c.Recall >= 0.2).OrderByDescending(c => c.Recall).Take(2).ToList();
        return named.Count == 2 && Cover(named, syllables) >= 0.72 ? [.. named.OrderBy(c => c.Notes[0].Track)] : [];
    }

    private static Candidate Evaluate(MidiSong song, List<MidiNote> notes, double[] syllables)
    {
        var overlapping = 0;
        for (var i = 1; i < notes.Count; i++)
        {
            var overlap = notes[i - 1].EndMs - notes[i].StartMs;
            var shortest = Math.Min(notes[i - 1].EndMs - notes[i - 1].StartMs, notes[i].EndMs - notes[i].StartMs);
            if (overlap > shortest * 0.4)
            {
                overlapping++;
            }
        }

        var onsets = notes.Select(n => n.StartMs).ToArray();
        var keys = notes.Select(n => n.Key).Order().ToArray();
        var name = song.TrackNames.GetValueOrDefault(notes[0].Track, "");
        return new Candidate(
            notes,
            name,
            VoiceTrackName().IsMatch(name),
            1 - ((double)overlapping / Math.Max(1, notes.Count - 1)),
            keys[keys.Length / 2],
            syllables.Length == 0 ? 0 : syllables.Count(s => HasOnset(onsets, s, OnsetToleranceMs)) / (double)syllables.Length,
            onsets.Count(o => HasOnset(syllables, o, OnsetToleranceMs)) / (double)onsets.Length);
    }

    private static MelodyPart ToPart(Candidate candidate, Lyrics lyrics)
    {
        var notes = new List<MelodyNote>();
        var syllables = lyrics.Lines.SelectMany((l, index) => l.Syllables.Select(s => (Line: index, s.StartMs, s.Text))).OrderBy(s => s.StartMs).ToList();
        var line = 0;
        for (var i = 0; i < candidate.Notes.Count; i++)
        {
            var note = candidate.Notes[i];
            // Uma nota só: a próxima encerra a anterior.
            var end = i + 1 < candidate.Notes.Count ? Math.Min(note.EndMs, candidate.Notes[i + 1].StartMs) : note.EndMs;
            if (end - note.StartMs < 20)
            {
                continue;
            }

            var text = "";
            if (syllables.Count > 0)
            {
                var nearest = syllables.MinBy(s => Math.Abs(s.StartMs - note.StartMs));
                line = Math.Abs(nearest.StartMs - note.StartMs) <= OnsetToleranceMs ? nearest.Line : line;
                text = Math.Abs(nearest.StartMs - note.StartMs) <= OnsetToleranceMs ? nearest.Text.Trim() : "~";
            }
            else if (notes.Count > 0 && note.StartMs - notes[^1].EndMs > LineGapMs)
            {
                line++;
            }

            notes.Add(new MelodyNote(note.StartMs, end, note.Key, NoteKind.Normal, line, text));
        }

        return new MelodyPart(candidate.Name.Length > 0 ? candidate.Name : null, notes);
    }

    private static Lyrics AssignVoices(Lyrics lyrics, Melody melody)
    {
        if (melody.Parts.Count < 2)
        {
            return lyrics;
        }

        var onsets = melody.Parts.Select(p => p.Notes.Select(n => n.StartMs).ToArray()).ToArray();
        return lyrics with
        {
            Lines = [.. lyrics.Lines.Select(line =>
            {
                var hits = onsets.Select(o => line.Syllables.Count(s => HasOnset(o, s.StartMs, OnsetToleranceMs)) / (double)line.Syllables.Count).ToArray();
                return line with { Voice = hits[0] > 0.5 && hits[1] > 0.5 ? LyricVoice.Both : hits[0] >= hits[1] ? LyricVoice.First : LyricVoice.Second };
            })],
        };
    }

    private static bool HasOnset(double[] sorted, double time, double tolerance)
    {
        var index = Array.BinarySearch(sorted, time - tolerance);
        index = index < 0 ? ~index : index;
        return index < sorted.Length && sorted[index] <= time + tolerance;
    }

    private sealed record Candidate(List<MidiNote> Notes, string Name, bool IsNamed, double Monophony, int MedianKey, double Recall, double Precision);
}
