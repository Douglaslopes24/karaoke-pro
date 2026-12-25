using KaraokePro.Core.Competitions;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.People;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;

namespace KaraokePro.Server;

/// <summary>Publica fila, participantes, listas, competições e as mudanças do catálogo.</summary>
public sealed class CatalogTopics
{
    private readonly RealtimeHub _hub;
    private readonly QueueRepository _queue;

    // Parte da hora de abertura: depois de reiniciar, nenhuma tela confunde a versão nova com uma antiga.
    private long _scores = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public CatalogTopics(
        RealtimeHub hub,
        QueueRepository queue,
        ParticipantRepository people,
        PlaylistRepository playlists,
        SongRepository songs,
        PerformanceRepository performances,
        CompetitionRepository competitions)
    {
        _hub = hub;
        _queue = queue;
        var anyone = new AccessRule(DeviceRole.Guest, AllowDisplay: true);
        hub.DefineTopic(Topics.Queue, anyone, Queue);
        hub.DefineTopic(Topics.Participants, anyone, people.List);
        hub.DefineTopic(Topics.Playlists, new AccessRule(DeviceRole.Guest, AllowDisplay: false), playlists.List);
        hub.DefineTopic(Topics.Library, anyone, () => new { songs = songs.Count(), version = songs.Version() });
        hub.DefineTopic(Topics.Scoreboard, anyone, () => new { version = Interlocked.Read(ref _scores), competitions = competitions.Current() });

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
            PublishScores();
        };
        performances.Changed += PublishScores;
        competitions.Changed += () =>
        {
            // Encerrada, ela some do que ainda está na fila.
            hub.Publish(Topics.Queue);
            PublishScores();
        };
    }

    public object Queue()
    {
        var waiting = _queue.Waiting();
        return new { onStage = _queue.OnStage(), items = waiting, durationMs = waiting.Sum(i => (long)i.Song.DurationMs) };
    }

    private void PublishScores()
    {
        Interlocked.Increment(ref _scores);
        _hub.Publish(Topics.Scoreboard);
    }
}
