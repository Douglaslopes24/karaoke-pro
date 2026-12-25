using System.Globalization;
using System.Text.RegularExpressions;
using KaraokePro.Core.Library;

namespace KaraokePro.Core.Music;

public sealed record LrcFile(Lyrics Lyrics, string? Title, string? Artist, string? Album);

/// <summary>
/// Letra no formato LRC. Aceita vários tempos por linha, tempo por palavra
/// (<c>&lt;mm:ss.xx&gt;</c>), a etiqueta <c>offset</c> e as marcas de dueto <c>M:</c>, <c>F:</c> e <c>D:</c>.
/// </summary>
public static partial class LrcParser
{
    /// <summary>Uma linha sem fim marcado não fica na tela durante um solo inteiro.</summary>
    private const double LongestOpenLineMs = 9000;

    [GeneratedRegex(@"\G\s*\[(\d{1,3}):(\d{1,2})(?:[.:,](\d{1,3}))?\]")]
    private static partial Regex LineTime();

    [GeneratedRegex(@"<(\d{1,3}):(\d{1,2})(?:[.:,](\d{1,3}))?>")]
    private static partial Regex WordTime();

    [GeneratedRegex(@"^\s*\[(?<key>[a-zA-Z#]+)\s*:(?<value>.*)\]\s*$")]
    private static partial Regex Tag();

    public static bool LooksLikeLrc(string text) => text.Split('\n').Count(l => LineTime().IsMatch(l)) >= 3;

    public static LrcFile Parse(string text)
    {
        string? title = null, artist = null, album = null;
        var offset = 0.0;
        var raw = new List<(double Time, string Text, LyricVoice Voice)>();
        var voice = LyricVoice.Any;

        foreach (var line in text.Split('\n'))
        {
            var clean = line.Trim('\r', '\uFEFF');
            var times = new List<double>();
            var position = 0;
            for (var match = LineTime().Match(clean, position); match.Success; match = LineTime().Match(clean, position))
            {
                times.Add(ToMs(match));
                position = match.Index + match.Length;
            }

            if (times.Count == 0)
            {
                if (Tag().Match(clean) is { Success: true } tag)
                {
                    var value = tag.Groups["value"].Value.Trim();
                    switch (tag.Groups["key"].Value.ToLowerInvariant())
                    {
                        case "ti":
                            title = value;
                            break;
                        case "ar":
                            artist = value;
                            break;
                        case "al":
                            album = value;
                            break;
                        case "offset" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms):
                            // Positivo adianta a letra.
                            offset = ms;
                            break;
                    }
                }

                continue;
            }

            var (lineVoice, content) = ReadVoice(clean[position..]);
            voice = lineVoice ?? voice;
            raw.AddRange(times.Select(time => (time, content, voice)));
        }

        var ordered = raw.OrderBy(l => l.Time).ToList();
        var hasWords = false;
        var lines = new List<LyricLine>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var (time, content, lineVoice) = ordered[i];
            if (WordTime().Replace(content, "").Trim().Length == 0)
            {
                // Linha vazia: só marca o fim da anterior.
                continue;
            }

            var next = ordered.Skip(i + 1).FirstOrDefault(l => l.Time > time, (Time: double.PositiveInfinity, Text: "", Voice: LyricVoice.Any)).Time;
            var end = Math.Min(next, time + LongestOpenLineMs);
            var syllables = SplitWords(content, time, end);
            hasWords |= syllables.Count > 1;
            lines.Add(new LyricLine(
                Math.Max(0, syllables[0].StartMs - offset),
                Math.Max(0, Math.Max(syllables[^1].EndMs, syllables.Count > 1 ? 0 : end) - offset),
                lineVoice,
                [.. syllables.Select(s => new LyricSyllable(Math.Max(0, s.StartMs - offset), Math.Max(0, s.EndMs - offset), s.Text))]));
        }

        var kind = lines.Count == 0 ? LyricsKind.None : hasWords ? LyricsKind.Word : LyricsKind.Line;
        return new LrcFile(new Lyrics(kind, lines), Empty(title), Empty(artist), Empty(album));
    }

    private static List<LyricSyllable> SplitWords(string content, double lineStart, double lineEnd)
    {
        var marks = WordTime().Matches(content);
        if (marks.Count == 0)
        {
            return [new LyricSyllable(lineStart, lineEnd, content.Trim())];
        }

        var words = new List<LyricSyllable>();
        if (content[..marks[0].Index].Trim() is { Length: > 0 } lead)
        {
            words.Add(new LyricSyllable(lineStart, ToMs(marks[0]), lead + " "));
        }

        for (var i = 0; i < marks.Count; i++)
        {
            var from = marks[i].Index + marks[i].Length;
            var to = i + 1 < marks.Count ? marks[i + 1].Index : content.Length;
            var word = content[from..to];
            if (word.Trim().Length == 0)
            {
                continue;
            }

            var start = ToMs(marks[i]);
            var end = i + 1 < marks.Count ? ToMs(marks[i + 1]) : Math.Min(lineEnd, start + 1500);
            words.Add(new LyricSyllable(start, Math.Max(start, end), word.TrimStart()));
        }

        words[^1] = words[^1] with { Text = words[^1].Text.TrimEnd() };
        return words;
    }

    private static (LyricVoice? Voice, string Text) ReadVoice(string content)
    {
        var text = content.TrimStart();
        LyricVoice? voice = text.Length > 2 && text[1] == ':' ? char.ToUpperInvariant(text[0]) switch
        {
            'M' => LyricVoice.First,
            'F' => LyricVoice.Second,
            'D' => LyricVoice.Both,
            _ => null,
        } : null;
        return voice is null ? (null, content) : (voice, text[2..]);
    }

    private static double ToMs(Match match)
    {
        var fraction = match.Groups[3].Value;
        var ms = fraction.Length == 0 ? 0 : int.Parse(fraction, CultureInfo.InvariantCulture) * Math.Pow(10, 3 - fraction.Length);
        return (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 60_000) + (int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * 1000) + ms;
    }

    private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
