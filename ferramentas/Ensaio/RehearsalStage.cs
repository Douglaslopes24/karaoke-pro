using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Library;
using KaraokePro.Core.Music;
using KaraokePro.Core.Time;
using KaraokePro.Server.Stage;
using KaraokePro.Tests;
using Microsoft.Extensions.DependencyInjection;

namespace KaraokePro.Tools;

/// <summary>Uma sala de mentira: três vozes, três dispositivos e uma caixa de som que vaza nos microfones.</summary>
internal sealed class RehearsalStage
{
    /// <summary>Do cabo da caixa até o microfone.</summary>
    private const double RoomDelayMs = 38;

    private const double Leak = 0.05;

    private readonly Voice[] _voices = [new(0), new(1), new(2)];
    private readonly Dictionary<string, Action> _plug;
    private volatile VirtualBackend.VirtualOutput? _speaker;

    public RehearsalStage()
    {
        Backend = new VirtualBackend(SystemMonotonicClock.Instance);
        Backend.Add("caixa", name: "Caixa de som simulada", isDefault: true);
        _plug = new Dictionary<string, Action>
        {
            ["usb"] = () => Backend.AddMicrophone("usb", Hears(_voices[0]), "Microfone USB simulado"),
            ["interface"] = () => Backend.AddMicrophone("interface", Hears(_voices[1], _voices[2]), "Interface de áudio simulada", channels: 2, sampleRate: 44_100),
            ["bluetooth"] = () => Backend.AddMicrophone("bluetooth", Hears(_voices[0]) with { BurstMs = 60, JitterMs = 8 }, "Fone Bluetooth simulado", sampleRate: 16_000, connection: AudioConnection.Bluetooth),
        };
        foreach (var plug in _plug.Values)
        {
            plug();
        }
    }

    public VirtualBackend Backend { get; }

    /// <summary>As vozes passam a cantar o que estiver no palco.</summary>
    public void Follow(IServiceProvider services)
    {
        var stage = services.GetRequiredService<StageService>();
        var songs = services.GetRequiredService<SongRepository>();
        var player = services.GetRequiredService<SongPlayer>();
        long? learned = null;
        void Learn()
        {
            _speaker = Backend.Outputs.Count > 0 ? Backend.Outputs[0] : null;
            var songId = stage.State.Item?.Song.Id;
            if (songId == learned)
            {
                return;
            }

            learned = songId;
            var melody = songId is { } id && songs.Reference(id) is { Problem: null } reference ? Melody.FromJson(reference.Data) : null;
            foreach (var voice in _voices)
            {
                voice.Learn(melody, player);
            }
        }

        stage.StateChanged += Learn;
        Learn();
    }

    public bool Obey(string command)
    {
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (words)
        {
            case ["cantar", var number, ..] when Find(number) is { } voice:
                voice.Sing(Number(words, 2), Number(words, 3));
                return true;
            case ["calar", var number] when Find(number) is { } voice:
                voice.Hush();
                return true;
            case ["desligar", var device] when _plug.ContainsKey(device):
                Backend.Remove(device);
                return true;
            case ["ligar", var device] when _plug.TryGetValue(device, out var plug):
                plug();
                return true;
            case ["limpar"]:
                // A parte demorada corre ao lado do programa, como nas limpezas que ele faz sozinho: a música não pode
                // parar por causa da medida. O que acabou de nascer sai antes, porque ela não olha para isso.
                var before = GC.GetGCMemoryInfo(GCKind.Background).Index;
                GC.Collect(1, GCCollectionMode.Forced, blocking: true);
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false);
                return SpinWait.SpinUntil(() => GC.GetGCMemoryInfo(GCKind.Background).Index > before, 10_000);
            default:
                return false;
        }
    }

    private VirtualSound Hears(params Voice[] voices) => new((ms, channel) => voices[channel].At(ms) + (Leak * (_speaker?.HeardAt(ms - RoomDelayMs) ?? 0)));

    private Voice? Find(string number) => int.TryParse(number, out var n) && n >= 1 && n <= _voices.Length ? _voices[n - 1] : null;

    private static double Number(string[] words, int index) => index < words.Length && double.TryParse(words[index], out var value) ? value : 0;

    /// <summary>Quem canta: ouve a música e repete a melodia da sua parte.</summary>
    private sealed class Voice(int part)
    {
        private volatile Song? _song;
        private volatile bool _isHushed;
        private double _cents;
        private double _lateMs;

        public void Learn(Melody? melody, SongPlayer player)
        {
            _song = melody is null ? null : new Song(
                new SungVoice([.. melody.Parts[part % melody.Parts.Count].Notes.Where(n => n.Kind != NoteKind.Rap).Select(n => new Sung(n.StartMs, n.EndMs, n.Midi))]),
                player);
        }

        public void Sing(double cents, double lateMs)
        {
            _cents = cents;
            _lateMs = lateMs;
            _isHushed = false;
        }

        public void Hush() => _isHushed = true;

        public double At(double ms)
        {
            if (_isHushed || _song is not { } song)
            {
                return 0;
            }

            var position = song.Player.PositionAt(ms - _lateMs);
            return position.IsMoving ? song.Singer.At(position.Ms, _cents) : 0;
        }

        private sealed record Song(SungVoice Singer, SongPlayer Player);
    }
}
