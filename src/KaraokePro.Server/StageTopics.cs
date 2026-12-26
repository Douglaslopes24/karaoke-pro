using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Library;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server;

/// <summary>Publica o palco, o som e a leitura da biblioteca, e leva as configurações de som até a saída.</summary>
public sealed class StageTopics
{
    private readonly SettingsStore _settings;
    private readonly AudioOutput _output;
    private readonly MusicTone _tone;
    private readonly VoiceBus _voices;
    private readonly GuideVolume _guide;
    private readonly LibraryService _library;
    private readonly IAudioBackend _backend;

    public StageTopics(
        RealtimeHub hub,
        StageService stage,
        AudioOutput output,
        MusicTone tone,
        VoiceBus voices,
        GuideVolume guide,
        SyncTest syncTest,
        IAudioBackend backend,
        LibraryService library,
        VideoStore videos,
        SettingsStore settings)
    {
        _settings = settings;
        _output = output;
        _tone = tone;
        _voices = voices;
        _guide = guide;
        _backend = backend;
        _library = library;

        var anyone = new AccessRule(DeviceRole.Guest, AllowDisplay: true);
        var admin = new AccessRule(DeviceRole.Admin, AllowDisplay: false);
        hub.DefineTopic(Topics.Stage, anyone, () => stage.State);
        hub.DefineTopic(Topics.Sound, anyone, Sound);
        hub.DefineTopic(Topics.Screen, anyone, () =>
        {
            var screen = settings.Get<ScreenSettings>();
            return new { screen.LyricsSize, screen.Margin, screen.PictureLagMs, syncTest = syncTest.IsOn };
        });
        hub.DefineTopic(Topics.Import, admin, Import);
        hub.DefineTopic(Topics.AudioDevices, admin, AudioDevices);

        stage.StateChanged += () => hub.PublishLive(Topics.Stage, stage.Announce());
        stage.SongFailed += (item, message) => hub.Notify(Topics.Stage, "song-failed", new { title = item.Song.Title, message });
        videos.Finished += () => hub.Notify(Topics.Stage, "sheet-changed", new { });
        syncTest.Changed += () => hub.Publish(Topics.Screen);
        output.StatusChanged += () => hub.Publish(Topics.Sound);
        backend.DevicesChanged += () => hub.Publish(Topics.AudioDevices);
        library.StateChanged += () => hub.Publish(Topics.Import);
        settings.Changed += section =>
        {
            if (section == SoundSettings.SectionName || section == MixSettings.SectionName)
            {
                Apply();
                hub.Publish(Topics.Sound);
            }
            else if (section == LibrarySettings.SectionName)
            {
                hub.Publish(Topics.Import);
            }
            else if (section == ScreenSettings.SectionName)
            {
                hub.Publish(Topics.Screen);
            }
        };

        Apply();
    }

    public object Sound()
    {
        var settings = _settings.Get<SoundSettings>();
        var status = _output.Status;
        return new
        {
            musicVolume = settings.MusicVolume,
            guideVolume = settings.GuideVolume,
            mix = _settings.Get<MixSettings>(),
            device = status.Device?.Name,
            connection = status.Device?.Connection,
            exclusive = status.IsExclusive,
            latencyMs = Math.Round(status.LatencyMs),
            outputDelayMs = settings.OutputDelayMs,
            problem = status.Problem,
        };
    }

    public object Import() => new
    {
        folders = _library.Folders().Select(f => new { path = f.Path, order = f.Order, present = Directory.Exists(f.Path) }),
        demoSongs = _settings.Get<LibrarySettings>().DemoSongs,
        scan = _library.State,
        hasMediaTools = _library.HasMediaTools,
        hasSoundFont = _library.HasSoundFont,
    };

    public object AudioDevices() => new { outputs = _backend.Devices(AudioDirection.Output), inputs = _backend.Devices(AudioDirection.Input) };

    internal static OutputChoice ToChoice(SoundSettings s) => new(s.OutputDevice, s.OutputName, s.Exclusive, s.BufferMs, s.OutputDelayMs);

    /// <summary>De um volume de 0 a 100, em passos que o ouvido percebe como iguais, para o que multiplica o som.</summary>
    internal static float ToLinear(int volume) => (float)Math.Pow(volume / 100.0, 2);

    private void Apply()
    {
        var settings = _settings.Get<SoundSettings>();
        _output.Choose(ToChoice(settings));
        _guide.Value = settings.GuideVolume / 100f;

        var mix = _settings.Get<MixSettings>();
        _tone.Set(mix.Bass, mix.Treble, [.. mix.Equalizer.Select(db => (double)db)]);
        _voices.Set(new Ambience(ToLinear(mix.Echo), mix.EchoMs, mix.EchoRepeats / 100f, ToLinear(mix.Reverb), mix.ReverbSeconds), mix.CutsHowl);
    }
}
