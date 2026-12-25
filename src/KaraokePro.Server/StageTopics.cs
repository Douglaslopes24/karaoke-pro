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
    private readonly GuideVolume _guide;
    private readonly LibraryService _library;
    private readonly IAudioBackend _backend;

    public StageTopics(RealtimeHub hub, StageService stage, SongPlayer player, AudioOutput output, GuideVolume guide, IAudioBackend backend, LibraryService library, VideoStore videos, SettingsStore settings)
    {
        _settings = settings;
        _output = output;
        _guide = guide;
        _backend = backend;
        _library = library;

        var anyone = new AccessRule(DeviceRole.Guest, AllowDisplay: true);
        var admin = new AccessRule(DeviceRole.Admin, AllowDisplay: false);
        hub.DefineTopic(Topics.Stage, anyone, () => stage.State);
        hub.DefineTopic(Topics.Sound, anyone, Sound);
        hub.DefineTopic(Topics.Screen, anyone, () => settings.Get<ScreenSettings>());
        hub.DefineTopic(Topics.Import, admin, Import);
        hub.DefineTopic(Topics.AudioDevices, admin, AudioDevices);

        stage.StateChanged += () => hub.PublishLive(Topics.Stage, stage.Announce());
        stage.SongFailed += (item, message) => hub.Notify(Topics.Stage, "song-failed", new { title = item.Song.Title, message });
        videos.Finished += () => hub.Notify(Topics.Stage, "sheet-changed", new { });
        output.StatusChanged += () => hub.Publish(Topics.Sound);
        backend.DevicesChanged += () => hub.Publish(Topics.AudioDevices);
        library.StateChanged += () => hub.Publish(Topics.Import);
        settings.Changed += section =>
        {
            if (section == SoundSettings.SectionName)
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

        output.Attach(player);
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
            device = status.Device?.Name,
            connection = status.Device?.Connection,
            exclusive = status.IsExclusive,
            latencyMs = Math.Round(status.LatencyMs),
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

    public object AudioDevices() => new { outputs = _backend.Devices(AudioDirection.Output) };

    internal static OutputChoice ToChoice(SoundSettings s) => new(s.OutputDevice, s.OutputName, s.Exclusive, s.BufferMs, s.OutputDelayMs);

    private void Apply()
    {
        var settings = _settings.Get<SoundSettings>();
        _output.Choose(ToChoice(settings));
        _guide.Value = settings.GuideVolume / 100f;
    }
}
