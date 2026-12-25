using System.Text;

namespace KaraokePro.Audio.Tests;

/// <summary>Um SoundFont mínimo: um só instrumento, que é uma onda senoidal afinada no lá de 440 Hz.</summary>
internal static class TinySoundFont
{
    private const int Rate = 44_000;
    private const int Cycle = Rate / 440;

    public static void Write(string path)
    {
        var samples = new short[(Cycle * 20) + 46];
        for (var i = 0; i < Cycle * 20; i++)
        {
            samples[i] = (short)(Math.Sin(2 * Math.PI * i / Cycle) * 20000);
        }

        var info = List("INFO", Chunk("ifil", [2, 0, 1, 0]), Chunk("isng", Name("EMU8000", 8)), Chunk("INAM", Name("Teste", 6)));
        var data = List("sdta", Chunk("smpl", [.. samples.SelectMany(BitConverter.GetBytes)]));
        var end = Cycle * 20;
        var presets = List(
            "pdta",
            Chunk("phdr", [.. Preset("Senoide", 0), .. Preset("EOP", 1)]),
            Chunk("pbag", [.. Bag(0, 0), .. Bag(1, 0)]),
            Chunk("pmod", new byte[10]),
            Chunk("pgen", [.. Generator(41, 0), .. Generator(0, 0)]),
            Chunk("inst", [.. Name("Senoide", 20), .. Short(0), .. Name("EOI", 20), .. Short(1)]),
            Chunk("ibag", [.. Bag(0, 0), .. Bag(3, 0)]),
            Chunk("imod", new byte[10]),
            // Repetição contínua, nota de origem e a amostra.
            Chunk("igen", [.. Generator(54, 1), .. Generator(58, 69), .. Generator(53, 0), .. Generator(0, 0)]),
            Chunk("shdr", [.. Sample("Senoide", 0, end, Cycle * 2, Cycle * 18), .. Sample("EOS", 0, 0, 0, 0)]));

        byte[] body = [.. "sfbk"u8, .. info, .. data, .. presets];
        File.WriteAllBytes(path, Chunk("RIFF", body));
    }

    private static byte[] Chunk(string id, byte[] data) => [.. Encoding.ASCII.GetBytes(id), .. BitConverter.GetBytes(data.Length), .. data, .. new byte[data.Length % 2]];

    private static byte[] List(string id, params byte[][] chunks) => Chunk("LIST", [.. Encoding.ASCII.GetBytes(id), .. chunks.SelectMany(c => c)]);

    private static byte[] Name(string text, int size) => [.. Encoding.ASCII.GetBytes(text), .. new byte[size - text.Length]];

    private static byte[] Short(int value) => BitConverter.GetBytes((ushort)value);

    private static byte[] Preset(string name, int bag) => [.. Name(name, 20), .. Short(0), .. Short(0), .. Short(bag), .. new byte[12]];

    private static byte[] Bag(int generator, int modulator) => [.. Short(generator), .. Short(modulator)];

    private static byte[] Generator(int kind, int value) => [.. Short(kind), .. Short(value)];

    private static byte[] Sample(string name, int start, int end, int loopStart, int loopEnd) =>
    [
        .. Name(name, 20), .. BitConverter.GetBytes(start), .. BitConverter.GetBytes(end), .. BitConverter.GetBytes(loopStart), .. BitConverter.GetBytes(loopEnd),
        .. BitConverter.GetBytes(Rate), 69, 0, .. Short(0), .. Short(1),
    ];
}
