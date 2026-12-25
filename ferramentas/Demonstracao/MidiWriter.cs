using System.Text;

namespace KaraokePro.Tools;

/// <summary>Monta um arquivo MIDI. Os tempos são em semínimas a partir do começo.</summary>
public sealed class MidiWriter(int ticksPerQuarter = 480)
{
    private readonly List<MidiTrackWriter> _tracks = [];

    public MidiTrackWriter AddTrack(string? name = null)
    {
        var track = new MidiTrackWriter(ticksPerQuarter);
        if (name is not null)
        {
            track.Meta(0, 0x03, Encoding.UTF8.GetBytes(name));
        }

        _tracks.Add(track);
        return track;
    }

    public byte[] ToArray()
    {
        using var file = new MemoryStream();
        file.Write("MThd"u8);
        Write32(file, 6);
        Write16(file, _tracks.Count > 1 ? 1 : 0);
        Write16(file, _tracks.Count);
        Write16(file, ticksPerQuarter);
        foreach (var data in _tracks.Select(t => t.ToArray()))
        {
            file.Write("MTrk"u8);
            Write32(file, data.Length);
            file.Write(data);
        }

        return file.ToArray();
    }

    private static void Write16(Stream file, int value) => file.Write([(byte)(value >> 8), (byte)value]);

    private static void Write32(Stream file, int value) => file.Write([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);
}

public sealed class MidiTrackWriter(int ticksPerQuarter)
{
    // No mesmo instante, a nota que acaba vem antes da que começa.
    private readonly List<(long Tick, int Order, byte[] Data)> _events = [];

    public void Tempo(double beat, double bpm)
    {
        var tempo = (int)Math.Round(60_000_000 / bpm);
        Meta(beat, 0x51, [(byte)(tempo >> 16), (byte)(tempo >> 8), (byte)tempo]);
    }

    public void Text(double beat, string text, Encoding? encoding = null) => Meta(beat, 0x01, (encoding ?? Encoding.UTF8).GetBytes(text));

    public void Lyric(double beat, string text, Encoding? encoding = null) => Meta(beat, 0x05, (encoding ?? Encoding.UTF8).GetBytes(text));

    public void Meta(double beat, byte type, byte[] data) => Add(beat, 1, [0xFF, type, .. Variable(data.Length), .. data]);

    /// <summary>Mensagem exclusiva de um fabricante, sem o F0 e o F7 das pontas.</summary>
    public void Exclusive(double beat, byte[] data) => Add(beat, 0, [0xF0, .. Variable(data.Length + 1), .. data, 0xF7]);

    public void Program(double beat, int channel, int program) => Add(beat, 1, [(byte)(0xC0 | channel), (byte)program]);

    public void Control(double beat, int channel, int controller, int value) => Add(beat, 1, [(byte)(0xB0 | channel), (byte)controller, (byte)value]);

    public void Note(double beat, double beats, int channel, int key, int velocity = 90)
    {
        Add(beat, 2, [(byte)(0x90 | channel), (byte)key, (byte)velocity]);
        Add(beat + beats, 0, [(byte)(0x80 | channel), (byte)key, 0]);
    }

    public byte[] ToArray()
    {
        using var data = new MemoryStream();
        var last = 0L;
        foreach (var (tick, _, bytes) in _events.Select((e, i) => (e, i)).OrderBy(x => x.e.Tick).ThenBy(x => x.e.Order).ThenBy(x => x.i).Select(x => x.e))
        {
            data.Write(Variable(tick - last));
            data.Write(bytes);
            last = tick;
        }

        data.Write([0x00, 0xFF, 0x2F, 0x00]);
        return data.ToArray();
    }

    private void Add(double beat, int order, byte[] data) => _events.Add(((long)Math.Round(beat * ticksPerQuarter), order, data));

    private static byte[] Variable(long value)
    {
        var bytes = new List<byte> { (byte)(value & 0x7F) };
        while ((value >>= 7) > 0)
        {
            bytes.Insert(0, (byte)((value & 0x7F) | 0x80));
        }

        return [.. bytes];
    }
}
