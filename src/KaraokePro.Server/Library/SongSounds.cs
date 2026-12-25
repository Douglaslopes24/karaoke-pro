using KaraokePro.Audio.Playback;
using KaraokePro.Core.Library;
using KaraokePro.Core.Media;

namespace KaraokePro.Server.Library;

/// <summary>Sabe como tocar cada tipo de música.</summary>
public sealed class SongSounds(MediaTools tools, SoundFontStore fonts, GuideVolume guide)
{
    /// <exception cref="SongSoundException">A música não tem mais o arquivo de som.</exception>
    public ISongSound Create(SongMedia media, bool isBackground = false) => media.Sound switch
    {
        { Role: SongFileRole.Midi } midi => new MidiSound(fonts, midi.Path, isBackground ? new GuideVolume() : guide),
        { } file => new FfmpegSound(tools, file.Path, followVideo: file.Role == SongFileRole.Video) { IsBackground = isBackground },
        null => throw new SongSoundException("Esta música não tem mais o arquivo de som."),
    };
}
