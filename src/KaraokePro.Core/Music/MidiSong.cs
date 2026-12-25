using System.Buffers.Binary;

namespace KaraokePro.Core.Music;

public readonly record struct MidiNote(int Track, int Channel, int Key, int Velocity, double StartMs, double EndMs);

/// <summary>Uma ordem para o sintetizador, no instante em que deve ser cumprida.</summary>
public readonly record struct MidiMessage(double TimeMs, int Track, byte Channel, byte Command, byte Data1, byte Data2);

public readonly record struct MidiText(int Track, bool IsLyric, double TimeMs, byte[] Bytes);

/// <summary>
/// Leitura de um arquivo MIDI: notas e textos já em milissegundos, com o mapa de andamentos
/// aplicado. Trilhas truncadas, comuns em arquivos antigos, são aproveitadas até onde dá.
/// </summary>
public sealed class MidiSong
{
    private const int DefaultTempo = 500_000;

    private MidiSong(IReadOnlyList<MidiMessage> messages, IReadOnlyList<MidiNote> notes, IReadOnlyList<MidiText> texts, IReadOnlyDictionary<int, string> trackNames, double durationMs)
    {
        Messages = messages;
        Notes = notes;
        Texts = texts;
        TrackNames = trackNames;
        DurationMs = durationMs;
    }

    /// <summary>Tudo o que os canais recebem, em ordem de execução.</summary>
    public IReadOnlyList<MidiMessage> Messages { get; }

    public IReadOnlyList<MidiNote> Notes { get; }

    public IReadOnlyList<MidiText> Texts { get; }

    public IReadOnlyDictionary<int, string> TrackNames { get; }

    public double DurationMs { get; }

    public static MidiSong Read(string path) => Parse(File.ReadAllBytes(path));

    /// <exception cref="FormatException">Não é um arquivo MIDI.</exception>
    public static MidiSong Parse(ReadOnlySpan<byte> file)
    {
        // Alguns arquivos .mid vêm embrulhados em RIFF; o conteúdo começa no "MThd".
        var start = file.IndexOf("MThd"u8);
        if (start < 0 || start > 4096 || file.Length < start + 14)
        {
            throw new FormatException("O arquivo não é um MIDI.");
        }

        file = file[start..];
        var headerLength = BinaryPrimitives.ReadInt32BigEndian(file[4..]);
        var division = BinaryPrimitives.ReadInt16BigEndian(file[12..]);
        var position = 8 + Math.Max(6, headerLength);

        var tracks = new List<Track>();
        while (position + 8 <= file.Length)
        {
            var length = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(file[(position + 4)..]), (uint)(file.Length - position - 8));
            if (file[position..].StartsWith("MTrk"u8))
            {
                tracks.Add(ReadTrack(file.Slice(position + 8, length)));
            }

            position += 8 + length;
        }

        var toMs = TimeMap(tracks.SelectMany(t => t.Tempos), division);
        var messages = new List<MidiMessage>();
        var notes = new List<MidiNote>();
        var texts = new List<MidiText>();
        var names = new Dictionary<int, string>();
        var lastTick = 0L;
        for (var i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i];
            lastTick = Math.Max(lastTick, track.EndTick);
            if (track.Name is { Length: > 0 })
            {
                names[i] = TextFile.Decode(track.Name).Trim();
            }

            messages.AddRange(track.Messages.Select(m => new MidiMessage(toMs(m.Tick), i, (byte)(m.Status & 0x0F), (byte)(m.Status & 0xF0), m.Data1, m.Data2)));
            notes.AddRange(track.Notes.Select(n => new MidiNote(i, n.Channel, n.Key, n.Velocity, toMs(n.Start), toMs(n.End))));
            texts.AddRange(track.Texts.Select(t => new MidiText(i, t.IsLyric, toMs(t.Tick), t.Bytes)));
        }

        // A música acaba na última nota; muitos arquivos têm compassos vazios depois dela.
        var end = notes.Count > 0 ? notes.Max(n => n.EndMs) + 1500 : toMs(lastTick);
        return new MidiSong([.. messages.OrderBy(m => m.TimeMs)], [.. notes.OrderBy(n => n.StartMs)], [.. texts.OrderBy(t => t.TimeMs)], names, end);
    }

    private static Track ReadTrack(ReadOnlySpan<byte> data)
    {
        var track = new Track();
        var open = new Dictionary<(int Channel, int Key), (long Start, int Velocity)>();
        var tick = 0L;
        var position = 0;
        byte running = 0;

        try
        {
            while (position < data.Length)
            {
                tick += ReadVariable(data, ref position);
                var status = data[position];
                if (status < 0x80)
                {
                    status = running;
                }
                else
                {
                    position++;
                }

                switch (status)
                {
                    case 0xFF:
                        var type = data[position++];
                        var length = (int)ReadVariable(data, ref position);
                        ReadMeta(track, tick, type, data.Slice(position, length));
                        position += length;
                        if (type == 0x2F)
                        {
                            position = data.Length;
                        }

                        break;

                    case 0xF0 or 0xF7:
                        // Mensagem de fabricante, como o "GS Reset": só o tamanho interessa, para pular.
                        var skipped = (int)ReadVariable(data, ref position);
                        position += skipped;
                        break;

                    case >= 0x80 and < 0xF0:
                        running = status;
                        var channel = status & 0x0F;
                        var first = data[position++];
                        var second = (status & 0xF0) is 0xC0 or 0xD0 ? (byte)0 : data[position++];
                        track.Messages.Add((tick, status, first, second));
                        if ((status & 0xF0) == 0x90 && second > 0)
                        {
                            Close(track, open, channel, first, tick);
                            open[(channel, first)] = (tick, second);
                        }
                        else if ((status & 0xF0) is 0x80 or 0x90)
                        {
                            Close(track, open, channel, first, tick);
                        }

                        break;

                    default:
                        // Dado solto: fora de sincronia, não há como continuar esta trilha.
                        position = data.Length;
                        break;
                }
            }
        }
        catch (Exception error) when (error is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            // Trilha cortada no meio: vale o que foi lido.
        }

        foreach (var ((channel, key), _) in open.ToList())
        {
            Close(track, open, channel, key, tick);
        }

        track.EndTick = tick;
        return track;
    }

    private static void Close(Track track, Dictionary<(int, int), (long Start, int Velocity)> open, int channel, int key, long tick)
    {
        if (open.Remove((channel, key), out var note) && tick > note.Start)
        {
            track.Notes.Add((channel, key, note.Velocity, note.Start, tick));
        }
    }

    private static void ReadMeta(Track track, long tick, byte type, ReadOnlySpan<byte> data)
    {
        switch (type)
        {
            case 0x01 or 0x05:
                track.Texts.Add((type == 0x05, tick, data.ToArray()));
                break;
            case 0x03 when track.Name is null:
                track.Name = data.ToArray();
                break;
            case 0x51 when data.Length >= 3:
                track.Tempos.Add((tick, (data[0] << 16) | (data[1] << 8) | data[2]));
                break;
        }
    }

    private static uint ReadVariable(ReadOnlySpan<byte> data, ref int position)
    {
        var value = 0u;
        for (var i = 0; i < 4; i++)
        {
            var part = data[position++];
            value = (value << 7) | (uint)(part & 0x7F);
            if (part < 0x80)
            {
                break;
            }
        }

        return value;
    }

    private static Func<long, double> TimeMap(IEnumerable<(long Tick, int Tempo)> changes, short division)
    {
        if (division < 0)
        {
            // Tempo contado em quadros de vídeo, sem andamento.
            var frames = -(division >> 8);
            var perSecond = (frames == 29 ? 29.97 : frames) * (division & 0xFF);
            return tick => tick * 1000 / perSecond;
        }

        var perQuarter = Math.Max(1, (int)division);
        var segments = new List<(long Tick, double Ms, double MsPerTick)> { (0, 0, DefaultTempo / 1000.0 / perQuarter) };
        foreach (var (tick, tempo) in changes.OrderBy(c => c.Tick))
        {
            var last = segments[^1];
            var ms = last.Ms + ((tick - last.Tick) * last.MsPerTick);
            var segment = (tick, ms, Math.Max(1, tempo) / 1000.0 / perQuarter);
            if (last.Tick == tick)
            {
                segments[^1] = segment;
            }
            else
            {
                segments.Add(segment);
            }
        }

        var starts = segments.Select(s => s.Tick).ToArray();
        return tick =>
        {
            var index = Array.BinarySearch(starts, tick);
            var segment = segments[index >= 0 ? index : ~index - 1];
            return segment.Ms + ((tick - segment.Tick) * segment.MsPerTick);
        };
    }

    private sealed class Track
    {
        public List<(long Tick, byte Status, byte Data1, byte Data2)> Messages { get; } = [];

        public List<(int Channel, int Key, int Velocity, long Start, long End)> Notes { get; } = [];

        public List<(bool IsLyric, long Tick, byte[] Bytes)> Texts { get; } = [];

        public List<(long Tick, int Tempo)> Tempos { get; } = [];

        public byte[]? Name { get; set; }

        public long EndTick { get; set; }
    }
}
