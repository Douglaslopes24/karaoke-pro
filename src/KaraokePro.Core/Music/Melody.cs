using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KaraokePro.Core.Music;

public enum NoteKind
{
    Normal,

    /// <summary>Nota de destaque: vale mais.</summary>
    Golden,

    /// <summary>Trecho livre: aparece na tela e não conta pontos.</summary>
    Freestyle,

    /// <summary>Trecho falado: só o ritmo conta.</summary>
    Rap,
}

/// <summary>Uma nota que deveria ser cantada. <paramref name="Midi"/> 69 é o lá de 440 Hz.</summary>
public readonly record struct MelodyNote(double StartMs, double EndMs, int Midi, NoteKind Kind, int Line, string Text)
{
    public double DurationMs => EndMs - StartMs;
}

/// <summary>A linha melódica de uma voz, em ordem de tempo.</summary>
public sealed record MelodyPart(string? Name, IReadOnlyList<MelodyNote> Notes);

/// <summary>
/// Melodia de referência: o que a voz deveria fazer. Vem de um arquivo UltraStar ou de uma trilha
/// de melodia validada em um MIDI; nunca é estimada a partir da gravação.
/// </summary>
public sealed record Melody(IReadOnlyList<MelodyPart> Parts)
{
    /// <summary>O quanto as notas podem passar do fim da música: gravações cortadas logo depois do último verso são comuns.</summary>
    public const double MostBeyondMs = 5000;

    public const string TooLong = "A melodia de referência é mais longa que a música.";

    private const int Version = 1;

    public int NoteCount => Parts.Sum(p => p.Notes.Count);

    public double EndMs => Parts.SelectMany(p => p.Notes).Select(n => n.EndMs).DefaultIfEmpty().Max();

    /// <summary>A mesma melodia, mais tarde (ou mais cedo, se negativo).</summary>
    public Melody Shift(double ms) => ms == 0 ? this : new Melody([.. Parts.Select(p => p with { Notes = [.. p.Notes.Select(n => n with { StartMs = n.StartMs + ms, EndMs = n.EndMs + ms })] })]);

    public string ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteNumber("v", Version);
            json.WriteStartArray("parts");
            foreach (var part in Parts)
            {
                json.WriteStartObject();
                json.WriteString("name", part.Name);
                json.WriteStartArray("notes");
                foreach (var note in part.Notes)
                {
                    json.WriteStartArray();
                    json.WriteNumberValue(Math.Round(note.StartMs, 1));
                    json.WriteNumberValue(Math.Round(note.EndMs, 1));
                    json.WriteNumberValue(note.Midi);
                    json.WriteNumberValue((int)note.Kind);
                    json.WriteNumberValue(note.Line);
                    json.WriteStringValue(note.Text);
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

    public static Melody FromJson(string text)
    {
        using var document = JsonDocument.Parse(text);
        return new Melody([.. document.RootElement.GetProperty("parts").EnumerateArray().Select(part => new MelodyPart(
            part.GetProperty("name").GetString(),
            [.. part.GetProperty("notes").EnumerateArray().Select(n => new MelodyNote(
                n[0].GetDouble(), n[1].GetDouble(), n[2].GetInt32(), (NoteKind)n[3].GetInt32(), n[4].GetInt32(), n[5].GetString() ?? ""))]))]);
    }

    /// <returns>Nulo quando o que foi guardado não se entende.</returns>
    public static Melody? TryFromJson(string text)
    {
        try
        {
            return FromJson(text);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Identifica a referência usada numa apresentação, para poder conferir a nota depois.</summary>
    public string Hash() => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ToJson())))[..32];

    /// <summary>Por que esta melodia não serve para dar nota; nulo quando ela é confiável.</summary>
    public string? FindProblem(double? songDurationMs)
    {
        foreach (var part in Parts)
        {
            var pitched = part.Notes.Where(n => n.Kind is NoteKind.Normal or NoteKind.Golden).ToList();
            if (pitched.Count < 12)
            {
                return "A melodia de referência tem notas de menos.";
            }

            if (pitched.Select(n => n.Midi).Distinct().Count() < 3)
            {
                return "A melodia de referência não tem variação de notas.";
            }

            if (pitched.Any(n => n.Midi is < 24 or > 108))
            {
                return "A melodia de referência tem notas fora do alcance da voz.";
            }
        }

        if (Parts.Count == 0)
        {
            return "O arquivo não tem melodia.";
        }

        return songDurationMs is { } duration && EndMs > duration + MostBeyondMs
            ? TooLong
            : null;
    }
}
