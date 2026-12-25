using System.Globalization;
using KaraokePro.Core.Library;

namespace KaraokePro.Core.Music;

/// <summary>Uma música no formato UltraStar: letra por sílaba e melodia anotada nota a nota.</summary>
public sealed record UltraStarSong
{
    public required string Title { get; init; }

    public required string Artist { get; init; }

    public string? Album { get; init; }

    public string? Genre { get; init; }

    public string? Language { get; init; }

    public int? Year { get; init; }

    /// <summary>Quanto o vídeo está adiantado em relação ao áudio, em segundos.</summary>
    public double VideoGapSeconds { get; init; }

    public required Lyrics Lyrics { get; init; }

    public required Melody Melody { get; init; }
}

/// <summary>Os arquivos que o cabeçalho de um TXT cita.</summary>
public sealed record UltraStarHead(string? Audio, string? Video, string? Cover);

public static class UltraStarParser
{
    /// <summary>Reconhece o formato pelo cabeçalho, sem confundir com um TXT qualquer da pasta.</summary>
    public static bool LooksLikeUltraStar(string text)
    {
        var head = text.AsSpan(0, Math.Min(text.Length, 4096));
        return head.TrimStart('\uFEFF').TrimStart().StartsWith("#")
            && head.Contains("#BPM:", StringComparison.OrdinalIgnoreCase)
            && head.Contains("#TITLE:", StringComparison.OrdinalIgnoreCase);
    }

    public static UltraStarHead ReadHead(string text)
    {
        string? audio = null, video = null, cover = null;
        foreach (var source in text.Split('\n'))
        {
            var line = source.Trim('\r', '\uFEFF', ' ');
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] != '#')
            {
                break;
            }

            var colon = line.IndexOf(':');
            if (colon < 2 || line[(colon + 1)..].Trim() is not { Length: > 0 } value)
            {
                continue;
            }

            switch (line[1..colon].Trim().ToUpperInvariant())
            {
                case "AUDIO":
                    audio = value;
                    break;
                case "MP3":
                    audio ??= value;
                    break;
                case "VIDEO":
                    video = value;
                    break;
                case "COVER":
                    cover = value;
                    break;
            }
        }

        return new UltraStarHead(audio, video, cover);
    }

    /// <exception cref="FormatException">O arquivo não segue o formato; a mensagem diz onde.</exception>
    public static UltraStarSong Parse(string text)
    {
        var header = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var voices = new List<Singer> { new() };
        var current = new List<Singer> { voices[0] };
        var number = 0;

        foreach (var source in text.Split('\n'))
        {
            number++;
            var line = source.Trim('\r', '\uFEFF');
            if (line.Length == 0)
            {
                continue;
            }

            switch (line[0])
            {
                case '#':
                    var colon = line.IndexOf(':');
                    if (colon > 1)
                    {
                        header.TryAdd(line[1..colon].Trim(), line[(colon + 1)..].Trim());
                    }

                    break;

                case ':' or '*' or 'F' or 'R' or 'G':
                    AddNote(line, number, header, current);
                    break;

                case '-':
                    var marks = line[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var isRelative = IsRelative(header);
                    foreach (var voice in current)
                    {
                        voice.BreakLine();
                        if (isRelative && marks.Length > 0 && int.TryParse(marks[^1], out var shift))
                        {
                            voice.Origin += shift;
                        }
                    }

                    break;

                case 'P':
                    current = line[1..].Trim() switch
                    {
                        "1" => [Voice(voices, 0)],
                        "2" => [Voice(voices, 1)],
                        "3" => [Voice(voices, 0), Voice(voices, 1)],
                        _ => throw Invalid(number, $"voz desconhecida \"{line}\""),
                    };
                    break;

                case 'B':
                    throw Invalid(number, "mudança de andamento no meio da música não é aceita");

                case 'E':
                    break;
            }
        }

        var bpm = Number(header, "BPM") ?? throw new FormatException("Falta o andamento (#BPM).");
        if (bpm <= 0)
        {
            throw new FormatException("O andamento (#BPM) precisa ser maior que zero.");
        }

        // O formato conta em quartos de tempo.
        var beat = 60_000 / (bpm * 4);
        var gap = Number(header, "GAP") ?? 0;
        double ToMs(int position) => gap + (position * beat);

        var sung = voices.Where(v => v.Notes.Count > 0).ToList();
        var parts = sung.Select((voice, index) => new MelodyPart(
            Text(header, index == 0 ? "P1" : "P2") ?? Text(header, index == 0 ? "DUETSINGERP1" : "DUETSINGERP2"),
            [.. voice.Notes.OrderBy(n => n.Start).Select(n => new MelodyNote(ToMs(n.Start), ToMs(n.Start + n.Length), 60 + n.Pitch, n.Kind, n.Line, n.Text.Trim()))])).ToList();

        return new UltraStarSong
        {
            Title = Text(header, "TITLE") ?? throw new FormatException("Falta o título (#TITLE)."),
            Artist = Text(header, "ARTIST") ?? "",
            Album = Text(header, "ALBUM"),
            Genre = Text(header, "GENRE"),
            Language = Text(header, "LANGUAGE"),
            Year = Number(header, "YEAR") is { } year and > 1000 and < 3000 ? (int)year : null,
            VideoGapSeconds = Number(header, "VIDEOGAP") ?? 0,
            Lyrics = BuildLyrics(sung, ToMs),
            Melody = new Melody(parts),
        };
    }

    private static void AddNote(string line, int number, Dictionary<string, string> header, List<Singer> current)
    {
        // ": início duração nota texto". O texto começa logo após um espaço; um segundo espaço faz
        // parte dele e indica que começa uma palavra nova.
        var rest = line.AsSpan(1).TrimStart();
        var fields = new int[3];
        for (var i = 0; i < 3; i++)
        {
            var end = rest.IndexOf(' ');
            var field = end < 0 ? rest : rest[..end];
            if (!int.TryParse(field, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out fields[i]))
            {
                // "Fim", "Refrão" e outras anotações soltas começam com letras que também marcam notas.
                if (line[0] is 'F' or 'R' or 'G')
                {
                    return;
                }

                throw Invalid(number, "nota incompleta");
            }

            rest = end < 0 ? [] : i < 2 ? rest[(end + 1)..].TrimStart() : rest[(end + 1)..];
        }

        if (fields[1] <= 0)
        {
            return;
        }

        var kind = line[0] switch
        {
            '*' => NoteKind.Golden,
            'F' => NoteKind.Freestyle,
            'R' or 'G' => NoteKind.Rap,
            _ => NoteKind.Normal,
        };
        foreach (var voice in current)
        {
            var origin = IsRelative(header) ? voice.Origin : 0;
            voice.Notes.Add(new RawNote(origin + fields[0], fields[1], fields[2], kind, voice.Line, rest.ToString()));
        }
    }

    private static Lyrics BuildLyrics(List<Singer> voices, Func<int, double> toMs)
    {
        var lines = new List<LyricLine>();
        for (var index = 0; index < voices.Count; index++)
        {
            var owner = voices.Count == 1 ? LyricVoice.Any : index == 0 ? LyricVoice.First : LyricVoice.Second;
            foreach (var group in voices[index].Notes.GroupBy(n => n.Line).OrderBy(g => g.Min(n => n.Start)))
            {
                var syllables = new List<LyricSyllable>();
                foreach (var note in group.OrderBy(n => n.Start))
                {
                    var end = toMs(note.Start + note.Length);
                    // O til prolonga a sílaba anterior em outra nota.
                    var text = note.Text.Replace("~", "", StringComparison.Ordinal);
                    if (text.Trim().Length == 0 && syllables.Count > 0)
                    {
                        syllables[^1] = syllables[^1] with { EndMs = end, Text = syllables[^1].Text + text };
                    }
                    else if (text.Length > 0)
                    {
                        syllables.Add(new LyricSyllable(toMs(note.Start), end, syllables.Count == 0 ? text.TrimStart() : text));
                    }
                }

                if (syllables.Count > 0 && syllables.Any(s => s.Text.Trim().Length > 0))
                {
                    lines.Add(new LyricLine(syllables[0].StartMs, syllables[^1].EndMs, owner, syllables));
                }
            }
        }

        lines = [.. lines.OrderBy(l => l.StartMs)];
        // Quando as duas vozes cantam a mesma linha juntas, ela aparece uma vez só.
        for (var i = lines.Count - 1; i > 0; i--)
        {
            var (a, b) = (lines[i - 1], lines[i]);
            if (a.Voice != b.Voice && Math.Abs(a.StartMs - b.StartMs) < 250 && string.Equals(a.Text, b.Text, StringComparison.OrdinalIgnoreCase))
            {
                lines[i - 1] = a with { Voice = LyricVoice.Both, EndMs = Math.Max(a.EndMs, b.EndMs) };
                lines.RemoveAt(i);
            }
        }

        return lines.Count == 0 ? Lyrics.Empty : new Lyrics(LyricsKind.Word, lines);
    }

    private static Singer Voice(List<Singer> voices, int index)
    {
        while (voices.Count <= index)
        {
            voices.Add(new Singer());
        }

        return voices[index];
    }

    private static bool IsRelative(Dictionary<string, string> header) => Text(header, "RELATIVE")?.ToUpperInvariant() is "YES" or "TRUE" or "1";

    private static string? Text(Dictionary<string, string> header, string key) => header.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

    private static double? Number(Dictionary<string, string> header, string key)
        => Text(header, key) is { } text && double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static FormatException Invalid(int line, string reason) => new($"Linha {line}: {reason}.");

    private readonly record struct RawNote(int Start, int Length, int Pitch, NoteKind Kind, int Line, string Text);

    private sealed class Singer
    {
        public List<RawNote> Notes { get; } = [];

        public int Line { get; private set; }

        /// <summary>Início da linha atual, no formato antigo em que os tempos são relativos a ela.</summary>
        public int Origin { get; set; }

        public void BreakLine()
        {
            if (Notes.Count > 0 && Notes[^1].Line == Line)
            {
                Line++;
            }
        }
    }
}
