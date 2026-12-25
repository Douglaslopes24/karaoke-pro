using System.Collections.Concurrent;
using KaraokePro.Core.Media;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Realtime;

namespace KaraokePro.Server.Stage;

/// <summary>As televisões conectadas e os vídeos que elas conseguem mostrar.</summary>
public sealed class Screens(RealtimeHub hub, SettingsStore settings)
{
    private readonly ConcurrentDictionary<string, VideoCodecs> _plays = new();

    /// <summary>Uma televisão nova se apresentou.</summary>
    public event Action? Changed;

    public bool IsAnyOnline => hub.OnlineDeviceIds().Any(_plays.ContainsKey);

    /// <summary>O que todas as televisões ligadas mostram; sem nenhuma, o que a última mostrava.</summary>
    public VideoCodecs Plays
    {
        get
        {
            var online = hub.OnlineDeviceIds();
            var known = _plays.Where(s => online.Contains(s.Key)).Select(s => s.Value).ToList();
            return known.Count == 0 ? settings.Get<KnownScreen>().Plays : known.Aggregate((a, b) => a & b);
        }
    }

    public void Introduce(string deviceId, VideoCodecs plays)
    {
        if (plays == VideoCodecs.None)
        {
            // Navegador que não soube responder: o VP8 abre em todos.
            plays = VideoCodecs.Vp8;
        }

        _plays[deviceId] = plays;
        settings.Update<KnownScreen>(k => k with { Plays = plays });
        Changed?.Invoke();
    }
}
