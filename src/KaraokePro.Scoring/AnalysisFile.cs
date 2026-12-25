using System.IO.Compression;
using System.Text;
using System.Text.Json;
using KaraokePro.Core.Music;

namespace KaraokePro.Scoring;

/// <summary>
/// Guarda uma análise e a devolve igual, número por número, para a nota poder ser conferida depois. São só
/// medidas, a melodia e a letra: não há som gravado, nem como refazê-lo.
/// </summary>
public static class AnalysisFile
{
    /// <summary>O 1 não tinha a letra; o 2 não dizia se as vozes cantaram uma de cada vez.</summary>
    private const byte Format = 3;

    public static byte[] Write(Analysis analysis)
    {
        using var file = new MemoryStream();
        file.WriteByte(Format);
        using (var packed = new BrotliStream(file, CompressionLevel.Optimal, leaveOpen: true))
        using (var writer = new BinaryWriter(packed, Encoding.UTF8))
        {
            writer.Write(JsonSerializer.Serialize(analysis.Rules));
            writer.Write(analysis.TuningCents);
            writer.Write7BitEncodedInt(analysis.Voices.Count);
            foreach (var voice in analysis.Voices)
            {
                writer.Write(voice.IsDelayMeasured);
                Write(writer, voice.Lane);
                Write(writer, voice.Track);
            }

            writer.Write7BitEncodedInt(analysis.Verses.Count);
            foreach (var verse in analysis.Verses)
            {
                writer.Write(verse);
            }

            writer.Write(analysis.InTurns);
        }

        return file.ToArray();
    }

    /// <exception cref="InvalidDataException">Não é uma análise, ou veio de uma versão mais nova do programa.</exception>
    public static Analysis Read(byte[] data)
    {
        if (data.Length == 0 || data[0] is not (>= 1 and <= Format))
        {
            throw new InvalidDataException("Formato de análise desconhecido.");
        }

        try
        {
            using var packed = new BrotliStream(new MemoryStream(data, 1, data.Length - 1), CompressionMode.Decompress);
            using var reader = new BinaryReader(packed, Encoding.UTF8);
            var rules = JsonSerializer.Deserialize<ScoringSettings>(reader.ReadString())!;
            var tuning = reader.ReadDouble();
            var voices = new AnalyzedVoice[reader.Read7BitEncodedInt()];
            for (var i = 0; i < voices.Length; i++)
            {
                var isMeasured = reader.ReadBoolean();
                var lane = ReadLane(reader);
                voices[i] = new AnalyzedVoice(lane, ReadTrack(reader), isMeasured);
            }

            var verses = new string[data[0] < 2 ? 0 : reader.Read7BitEncodedInt()];
            for (var i = 0; i < verses.Length; i++)
            {
                verses[i] = reader.ReadString();
            }

            return new Analysis(voices, tuning, rules) { Verses = verses, InTurns = data[0] >= 3 && reader.ReadBoolean() };
        }
        catch (Exception e) when (e is EndOfStreamException or JsonException or FormatException or OverflowException or InvalidOperationException)
        {
            throw new InvalidDataException("A análise está danificada.", e);
        }
    }

    private static void Write(BinaryWriter writer, Lane lane)
    {
        writer.Write7BitEncodedInt(lane.Passages.Count);
        foreach (var passage in lane.Passages)
        {
            Write(writer, passage.Notes);
            writer.Write(passage.Alternative is not null);
            if (passage.Alternative is { } alternative)
            {
                Write(writer, alternative);
            }
        }
    }

    private static void Write(BinaryWriter writer, IReadOnlyList<MelodyNote> notes)
    {
        writer.Write7BitEncodedInt(notes.Count);
        foreach (var note in notes)
        {
            writer.Write(note.StartMs);
            writer.Write(note.EndMs);
            writer.Write((byte)note.Midi);
            writer.Write((byte)note.Kind);
            writer.Write7BitEncodedInt(note.Line);
            writer.Write(note.Text);
        }
    }

    private static Lane ReadLane(BinaryReader reader)
    {
        var passages = new Passage[reader.Read7BitEncodedInt()];
        for (var i = 0; i < passages.Length; i++)
        {
            var notes = ReadNotes(reader);
            passages[i] = new Passage(notes, reader.ReadBoolean() ? ReadNotes(reader) : null);
        }

        return new Lane(passages);
    }

    private static MelodyNote[] ReadNotes(BinaryReader reader)
    {
        var notes = new MelodyNote[reader.Read7BitEncodedInt()];
        for (var i = 0; i < notes.Length; i++)
        {
            notes[i] = new MelodyNote(reader.ReadDouble(), reader.ReadDouble(), reader.ReadByte(), (NoteKind)reader.ReadByte(), reader.Read7BitEncodedInt(), reader.ReadString());
        }

        return notes;
    }

    // Cada medida é parecida com a anterior: guardar só a diferença, uma grandeza de cada vez, ocupa dez vezes menos.
    private static void Write(BinaryWriter writer, VoiceTrack track)
    {
        writer.Write7BitEncodedInt(track.Count);
        Differences(writer, track.Samples, s => s.Tenths);
        Differences(writer, track.Samples, s => s.Cents);
        Differences(writer, track.Samples, s => s.HalfDb);
        Differences(writer, track.Samples, s => s.Certainty);
        Differences(writer, track.Samples, s => (int)s.Flags);
    }

    private static VoiceTrack ReadTrack(BinaryReader reader)
    {
        var count = reader.Read7BitEncodedInt();
        var (tenths, cents, levels, certainties, flags) = (Sums(reader, count), Sums(reader, count), Sums(reader, count), Sums(reader, count), Sums(reader, count));
        var track = new VoiceTrack();
        for (var i = 0; i < count; i++)
        {
            track.Add(new VoiceSample(tenths[i], (ushort)cents[i], (byte)levels[i], (byte)certainties[i], (SampleFlags)flags[i]));
        }

        return track;
    }

    private static void Differences(BinaryWriter writer, ReadOnlySpan<VoiceSample> samples, Func<VoiceSample, int> value)
    {
        var previous = 0;
        foreach (var sample in samples)
        {
            var difference = value(sample) - previous;
            previous += difference;
            writer.Write7BitEncodedInt((difference << 1) ^ (difference >> 31));
        }
    }

    private static int[] Sums(BinaryReader reader, int count)
    {
        var (values, sum) = (new List<int>(), 0);
        for (var i = 0; i < count; i++)
        {
            var packed = reader.Read7BitEncodedInt();
            sum += (int)((uint)packed >> 1) ^ -(packed & 1);
            values.Add(sum);
        }

        return [.. values];
    }
}
