using System.Globalization;
using System.Text;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Library;
using KaraokePro.Core.Performances;
using KaraokePro.Server.Performances;
using KaraokePro.Server.Stage;
using KaraokePro.Tests;

namespace KaraokePro.Server.Tests;

/// <summary>A sala simulada com gente cantando: três músicas e vozes que acompanham o que sai da caixa.</summary>
public abstract class SingingRoom : SimulatedRoom
{
    /// <summary>Da caixa de som ao microfone.</summary>
    private const double RoomMs = 25;

    protected static readonly int[] First = [60, 62, 64, 65, 67, 65, 64, 62, 64, 65, 67, 69, 67, 65, 64, 65, 67, 65, 64, 62, 60, 62, 64, 60];
    protected static readonly int[] Second = [67, 65, 67, 69, 71, 69, 67, 65, 60, 60, 62, 64, 62, 60, 60, 62, 64, 62, 60, 59, 57, 59, 60, 64];

    private protected static readonly SungVoice FirstPart = Singing(First);
    private protected static readonly SungVoice SecondPart = Singing(Second);

    private readonly Lock _speakerLock = new();
    private (TestServer Server, SongPlayer Player, VirtualBackend.VirtualOutput Speaker)? _music;

    protected override void CreateSongs(string folder)
    {
        // A banda toca um acorde do começo ao fim e, por cima, a própria melodia: o pior caso para o
        // microfone que ouve a caixa.
        double[] chord = [48, 55, 64];
        void Write(string title, string? notes)
        {
            var path = Path.Combine(folder, $"Banda - {title}");
            SampleFiles.Wav(path + ".wav", 16, t => chord.Sum(note => 0.08 * Tone(note, t)) + (0.5 * (FirstPart.NoteAt(t * 1000) is { } sung ? Tone(Math.Round(sung), t) : 0)));
            if (notes is not null)
            {
                File.WriteAllText(path + ".txt", $"#TITLE:{title}\n#ARTIST:Banda\n#MP3:Banda - {title}.wav\n#BPM:300\n#GAP:1000\n{notes}E\n");
            }
        }

        static double Tone(double note, double t) => Math.Sin(Math.Tau * Audio.Voice.Notes.ToHertz(note) * t);

        Write("Escala", UltraStar(First));
        Write("Duas vozes", $"P1\n{UltraStar(First)}P2\n{UltraStar(Second)}");
        Write("Sem melodia", null);
    }

    /// <summary>Três linhas de oito notas; cada nota dura 350 ms e a seguinte começa 50 ms depois.</summary>
    private protected static SungVoice Singing(int[] notes) => new([.. notes.Select((note, i) => new Sung(1000 + (UnitOf(i) * 50), 1000 + ((UnitOf(i) + 7) * 50), note))]);

    private static string UltraStar(int[] notes)
    {
        var text = new StringBuilder();
        for (var i = 0; i < notes.Length; i++)
        {
            text.Append(i > 0 && i % 8 == 0 ? string.Create(CultureInfo.InvariantCulture, $"- {UnitOf(i) - 8}\n") : "");
            // Palavras de duas sílabas: "lala lala…".
            text.Append(CultureInfo.InvariantCulture, $": {UnitOf(i)} 7 {notes[i] - 60} {(i % 8 > 0 && i % 2 == 0 ? " " : "")}l{"aei"[i / 8]}\n");
        }

        return text.ToString();
    }

    private static int UnitOf(int note) => (note * 8) + (note / 8 * 16);

    private protected static SungVoice Lines(SungVoice voice, params int[] lines) => new([.. voice.Notes.Where((_, i) => lines.Contains(i / 8))]);

    /// <summary>Canta acompanhando a música, como quem ouve a caixa de som.</summary>
    private protected Func<double, double> At(SungVoice voice, double cents = 0, int octaves = 0)
    {
        var sung = octaves == 0 ? voice : new SungVoice([.. voice.Notes.Select(n => n with { Note = n.Note + (12 * octaves) })]);
        return ms => Music().Player.PositionAt(ms - RoomMs) is { IsMoving: true } position ? sung.At(position.Ms, cents) : 0;
    }

    private protected VirtualSound Sings(SungVoice voice, double cents = 0) => Hears(At(voice, cents));

    /// <summary>O microfone ouve a pessoa e, mais baixo, a caixa de som.</summary>
    protected VirtualSound Hears(Func<double, double> voice, double leak = 0.05) => new((ms, _) => voice(ms) + (leak * Music().Speaker.HeardAt(ms - RoomMs)));

    protected VirtualSound Listens(double leak) => Hears(_ => 0, leak);

    private (TestServer Server, SongPlayer Player, VirtualBackend.VirtualOutput Speaker) Music()
    {
        if (_music is { } music && music.Server == Server && !music.Speaker.IsStopped)
        {
            return music;
        }

        lock (_speakerLock)
        {
            // Enquanto a caixa troca de cabo não há saída nenhuma, e vale a última.
            if (Sound.Outputs is [var speaker, ..])
            {
                _music = (Server, Server.Get<SongPlayer>(), speaker);
            }

            return _music!.Value;
        }
    }

    protected async Task<string> AddSingerAsync(VirtualSound sound, string device = "usb")
    {
        Sound.AddMicrophone(device, sound, device);
        return await AddAsync(device);
    }

    protected Task SingAsync(string title, long person) => SingAsync(title, "solo", null, person);

    protected async Task SingAsync(string title, string mode, string? duet, params long[] people)
    {
        await Tablet.PostAsync("/api/queue", new { songId = SongId(title), mode, duet, singers = people.Select(p => new { participantId = p }) });
        await Tablet.PostAsync("/api/stage/play");
        await UntilStageAsync(StagePhase.Playing);
        await Server.UntilAsync(() => Stage is { Loading: false }, "a música abrir");
    }

    /// <summary>Deixa a música seguir até a apresentação dela aparecer no histórico.</summary>
    protected async Task<Performance> ResultAsync()
    {
        var judge = Server.Get<PerformanceJudge>();
        var take = Stage.Take;
        for (var i = 0; i < 100 && !(judge.State is { Result: not null } state && state.Take == take); i++)
        {
            // Enquanto a música toca, o tempo pode andar em passos largos.
            await AdvanceAsync(Stage.Phase == StagePhase.Playing ? 2000 : 100);
        }

        var result = judge.State!.Result!;
        var saved = Server.Get<PerformanceRepository>().Find(result.Id)!;

        // O palco conta mais uma vez tocada enquanto a nota é gravada: tanto faz qual dos dois chega primeiro.
        Assert.Equivalent(result with { Song = result.Song with { PlayCount = saved.Song.PlayCount } }, saved);
        return result;
    }
}
