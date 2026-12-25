using System.Text.Json;
using KaraokePro.Core.Library;
using KaraokePro.Core.Music;
using KaraokePro.Server.Library;

namespace KaraokePro.Server.Stage;

/// <summary>O que a televisão precisa para mostrar a música que está no palco.</summary>
/// <param name="Lyrics">Letra com os tempos já corrigidos e a voz de cada linha.</param>
/// <param name="Split">As duas vozes cantam coisas diferentes ao mesmo tempo: cada uma tem a sua metade da tela.</param>
/// <param name="Video">Nulo se a música não tem vídeo ou se ele ainda não está pronto.</param>
public sealed record SongSheet(long Take, long SongId, JsonElement? Lyrics, bool Split, SheetVideo? Video, string? VideoProblem, string? Cdg);

/// <param name="GapMs">O que somar ao ponto da música para achar o ponto do vídeo.</param>
public sealed record SheetVideo(string Url, int GapMs);

public sealed class SongSheets(SongRepository songs, VideoStore videos, StageService stage)
{
    /// <returns>Nulo quando não há ninguém no palco.</returns>
    public SongSheet? Current()
    {
        var state = stage.State;
        if (state.Item is not { } item || songs.Media(item.Song.Id) is not { } media)
        {
            return null;
        }

        var lyrics = songs.LyricsData(media.Id) is { } data
            ? VoicePlan.Assign(Lyrics.FromJson(data).Shift(media.LyricsOffsetMs), item.Mode, item.Duet)
            : null;
        var video = videos.State(media);
        videos.Touch(video);
        return new SongSheet(
            state.Take,
            media.Id,
            lyrics is null ? null : JsonDocument.Parse(lyrics.ToJson()).RootElement,
            lyrics is not null && VoicePlan.HasSimultaneousVoices(lyrics),
            video.Status == VideoStatus.Ready ? new SheetVideo($"/media/songs/{media.Id}/video?v={video.Version}", media.VideoGapMs + (int)Math.Round(video.StartMs)) : null,
            video.Problem,
            media.Find(SongFileRole.Cdg) is { } cdg ? $"/media/songs/{media.Id}/cdg?v={cdg.ModifiedAt.ToUnixTimeSeconds()}" : null);
    }
}
