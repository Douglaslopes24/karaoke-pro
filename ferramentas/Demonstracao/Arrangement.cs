using System.Globalization;
using System.Text.RegularExpressions;

namespace KaraokePro.Tools;

/// <summary>Arranjo de uma música de demonstração. Os tempos são em semínimas a partir do começo.</summary>
/// <remarks>
/// A parte cantada é escrita em texto: "nota:duração sílaba", uma linha por verso. Hífen no fim da
/// sílaba continua a palavra, "~" segura a sílaba anterior em outra nota, "_" é um espaço dentro da
/// sílaba e "r" é pausa. Uma linha vazia separa as estrofes.
/// </remarks>
internal sealed partial class Arrangement
{
    private const int DrumChannel = 9;

    private readonly MidiWriter _midi = new();
    private readonly MidiTrackWriter _words;
    private readonly Dictionary<string, (MidiTrackWriter Track, int Channel)> _parts = [];
    private readonly MidiTrackWriter _drums;
    private int _nextChannel;

    public Arrangement(string title, string artist, double bpm, int beatsPerBar)
    {
        var conductor = _midi.AddTrack(title);
        conductor.Tempo(0, bpm);
        conductor.Meta(0, 0x58, [(byte)beatsPerBar, 2, 24, 8]);

        _words = _midi.AddTrack("Words");
        _words.Text(0, "@KMIDI KARAOKE FILE");
        _words.Text(0, "@LPORT");
        _words.Text(0, $"@T{title}");
        _words.Text(0, $"@T{artist}");
        _drums = _midi.AddTrack("Bateria");
    }

    public byte[] ToArray() => _midi.ToArray();

    /// <summary>Cria a trilha de um instrumento, com volume e posição no estéreo de 0 a 127.</summary>
    public void Instrument(string name, int program, int volume, int pan = 64, int reverb = 40)
    {
        var channel = _nextChannel++;
        if (channel == DrumChannel)
        {
            channel = _nextChannel++;
        }

        var track = _midi.AddTrack(name);
        track.Program(0, channel, program);
        track.Control(0, channel, 7, volume);
        track.Control(0, channel, 10, pan);
        track.Control(0, channel, 91, reverb);
        _parts[name] = (track, channel);
    }

    public void Play(string instrument, double beat, double beats, int key, int velocity = 80)
    {
        var (track, channel) = _parts[instrument];
        track.Note(beat, beats, channel, key, velocity);
    }

    public void Hit(double beat, int drum, int velocity) => _drums.Note(beat, 0.2, DrumChannel, drum, velocity);

    /// <summary>Escreve uma parte cantada e devolve onde ela acaba. Sem "writeWords", só as notas.</summary>
    public double Sing(string voice, double beat, string score, int transpose = 0, bool writeWords = true)
    {
        var opensParagraph = true;
        foreach (var row in score.ReplaceLineEndings("\n").Split('\n'))
        {
            var tokens = row.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                opensParagraph = true;
                continue;
            }

            var prefix = opensParagraph ? "\\" : "/";
            for (var i = 0; i < tokens.Length; i++)
            {
                var (key, beats) = Note(tokens[i]);
                if (key is null)
                {
                    beat += beats;
                    continue;
                }

                var syllable = tokens[++i];
                // Um respiro curto entre as notas, para as repetidas se separarem.
                Play(voice, beat, beats - Math.Min(0.08, beats * 0.12), key.Value + transpose, 96);
                if (syllable != "~" && writeWords)
                {
                    _words.Text(beat, prefix + syllable.TrimEnd('-').Replace('_', ' '));
                }

                if (syllable != "~")
                {
                    prefix = syllable.EndsWith('-') ? "" : " ";
                }

                beat += beats;
            }

            opensParagraph = false;
        }

        return beat;
    }

    /// <summary>Percorre "C:2 G7:2 …" chamando o desenho do acompanhamento em cada acorde.</summary>
    public static double Chords(double beat, string chords, Action<double, double, Chord> pattern)
    {
        foreach (var token in chords.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = token.Split(':');
            var beats = double.Parse(parts[1], CultureInfo.InvariantCulture);
            pattern(beat, beats, Chord.Parse(parts[0]));
            beat += beats;
        }

        return beat;
    }

    private static (int? Key, double Beats) Note(string token)
    {
        var parts = token.Split(':');
        var beats = double.Parse(parts[1], CultureInfo.InvariantCulture);
        if (parts[0] == "r")
        {
            return (null, beats);
        }

        var match = NoteName().Match(parts[0]);
        return match.Success
            ? (Chord.Pitch(match.Groups[1].Value) + (12 * (int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) + 1)), beats)
            : throw new FormatException($"Nota desconhecida: {token}");
    }

    [GeneratedRegex("^([A-G][#b]?)([0-9])$")]
    private static partial Regex NoteName();
}

/// <param name="Root">Fundamental, de 0 (dó) a 11 (si).</param>
/// <param name="Bass">Nota do baixo; igual à fundamental fora das inversões.</param>
internal sealed partial record Chord(int Root, int Bass, int[] Intervals)
{
    public static Chord Parse(string text)
    {
        var match = Name().Match(text);
        if (!match.Success)
        {
            throw new FormatException($"Acorde desconhecido: {text}");
        }

        var root = Pitch(match.Groups[1].Value);
        int[] intervals = match.Groups[2].Value switch
        {
            "m" => [0, 3, 7],
            "7" => [0, 4, 7, 10],
            "m7" => [0, 3, 7, 10],
            _ => [0, 4, 7],
        };
        return new Chord(root, match.Groups[3].Success ? Pitch(match.Groups[3].Value) : root, intervals);
    }

    public static int Pitch(string name) => ("C D EF G A B".IndexOf(name[0]) + (name.EndsWith('#') ? 1 : name.EndsWith('b') ? -1 : 0) + 12) % 12;

    /// <summary>As notas do acorde na região a partir de "from", da mais grave para a mais aguda.</summary>
    public int[] Voicing(int from) => [.. Intervals.Select(i => Above(from, Root + i)).Order()];

    public int BassKey(int from) => Above(from, Bass);

    public int Fifth(int from) => Above(from, Root + 7);

    private static int Above(int from, int pitch) => from + ((((pitch - from) % 12) + 12) % 12);

    [GeneratedRegex("^([A-G][#b]?)(m7|m|7)?(?:/([A-G][#b]?))?$")]
    private static partial Regex Name();
}
