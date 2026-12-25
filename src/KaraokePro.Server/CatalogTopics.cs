using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Queue;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;

namespace KaraokePro.Server;

/// <summary>Publica fila, participantes, listas e as mudanças do catálogo.</summary>
public sealed class CatalogTopics
{
    private readonly QueueRepository _queue;

    public CatalogTopics(RealtimeHub hub, QueueRepository queue, ParticipantRepository people, PlaylistRepository playlists, SongRepository songs)
    {
        _queue = queue;
        var anyone = new AccessRule(DeviceRole.Guest, AllowDisplay: true);
        hub.DefineTopic(Topics.Queue, anyone, Queue);
        hub.DefineTopic(Topics.Participants, anyone, people.List);
        hub.DefineTopic(Topics.Playlists, new AccessRule(DeviceRole.Guest, AllowDisplay: false), playlists.List);
        hub.DefineTopic(Topics.Library, anyone, () => new { songs = songs.Count(), version = songs.Version() });

        queue.Changed += () => hub.Publish(Topics.Queue);
        playlists.Changed += () => hub.Publish(Topics.Playlists);
        songs.Changed += () =>
        {
            hub.Publish(Topics.Library);
            hub.Publish(Topics.Queue);
            hub.Publish(Topics.Playlists);
        };
        people.Changed += () =>
        {
            hub.Publish(Topics.Participants);
            hub.Publish(Topics.Queue);
        };
    }

    public object Queue()
    {
        var waiting = _queue.Waiting();
        return new { onStage = _queue.OnStage(), items = waiting, durationMs = waiting.Sum(i => (long)i.Song.DurationMs) };
    }
}
