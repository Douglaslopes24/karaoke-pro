using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KaraokePro.Core.Library;

namespace KaraokePro.Core.Music;

/// <summary>De quem é a linha em um dueto escrito.</summary>
public enum LyricVoice
{
    /// <summary>A letra não diz; vale para quem estiver cantando.</summary>
    Any,
    First,
    Second,
    Both,
}

/// <summary>Pedaço da letra com o próprio tempo. O espaço entre palavras faz parte do texto.</summary>
public sealed record LyricSyllable(double StartMs, double EndMs, string Text);

public sealed record LyricLine(double StartMs, double EndMs, LyricVoice Voice, IReadOnlyList<LyricSyllable> Syllables)
{
    public string Text => string.Concat(Syllables.Select(s => s.Text)).Trim();
}

/// <summary>Letra com tempos, na linha de tempo da música.</summary>
public sealed record Lyrics(LyricsKind Kind, IReadOnlyList<LyricLine> Lines)
{
    public static Lyrics Empty { get; } = new(LyricsKind.None, []);

    /// <summary>A mesma letra mais tarde, ou mais cedo com um valor negativo.</summary>
    public Lyrics Shift(double ms) => ms == 0 ? this : this with
    {
        Lines = [.. Lines.Select(l => l with
        {
            StartMs = l.StartMs + ms,
            EndMs = l.EndMs + ms,
            Syllables = [.. l.Syllables.Select(s => s with { StartMs = s.StartMs + ms, EndMs = s.EndMs + ms })],
        })],
    };

    /// <summary>Só o texto, para a busca por trecho.</summary>
    public string PlainText => string.Join('\n', Lines.Select(l => l.Text).Distinct());

    /// <summary>Formato compacto do banco e da televisão: cada sílaba é [início, fim, texto].</summary>
    public string ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("kind", Kind.ToString().ToLowerInvariant());
            json.WriteStartArray("lines");
            foreach (var line in Lines)
            {
                json.WriteStartObject();
                json.WriteNumber("start", Math.Round(line.StartMs));
                json.WriteNumber("end", Math.Round(line.EndMs));
                json.WriteString("voice", line.Voice.ToString().ToLowerInvariant());
                json.WriteStartArray("syllables");
                foreach (var syllable in line.Syllables)
                {
                    json.WriteStartArray();
                    json.WriteNumberValue(Math.Round(syllable.StartMs));
                    json.WriteNumberValue(Math.Round(syllable.EndMs));
                    json.WriteStringValue(syllable.Text);
                    json.WriteEndArray();
                }

                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static Lyrics FromJson(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        return new Lyrics(
            Enum.Parse<LyricsKind>(root.GetProperty("kind").GetString()!, ignoreCase: true),
            [.. root.GetProperty("lines").EnumerateArray().Select(l => new LyricLine(
                l.GetProperty("start").GetDouble(),
                l.GetProperty("end").GetDouble(),
                Enum.Parse<LyricVoice>(l.GetProperty("voice").GetString()!, ignoreCase: true),
                [.. l.GetProperty("syllables").EnumerateArray().Select(s => new LyricSyllable(s[0].GetDouble(), s[1].GetDouble(), s[2].GetString() ?? ""))]))]);
    }
}
