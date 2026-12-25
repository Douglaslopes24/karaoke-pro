using System.Diagnostics;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Library;
using KaraokePro.Core.Queue;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Library;

/// <summary>
/// Adianta o que dá para adiantar das músicas que estão na fila: mede o volume, a afinação e a duração exata e
/// deixa o vídeo num formato que a televisão mostra. Uma tarefa por vez e com prioridade baixa,
/// para não disputar com a que está tocando.
/// </summary>
public sealed class SongPreparer(QueueRepository queue, SongRepository songs, SongSounds sounds, VideoStore videos, Screens screens, ILogger<SongPreparer> log) : BackgroundService
{
    /// <summary>Converter esquenta o computador: só as próximas da fila, e não a noite inteira.</summary>
    private const int VideosAhead = 5;

    private readonly SemaphoreSlim _wake = new(1);
    private readonly HashSet<long> _failed = [];
    private readonly Lock _lock = new();
    private (long SongId, CancellationTokenSource Stop)? _video;
    private volatile bool _retryFailed;

    /// <summary>A duração e o volume desta música acabaram de ser gravados.</summary>
    public event Action<long>? Measured;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        queue.Changed += OnQueueChanged;
        songs.Changed += OnLibraryChanged;
        screens.Changed += Wake;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await _wake.WaitAsync(stoppingToken);
                if (_retryFailed)
                {
                    _retryFailed = false;
                    _failed.Clear();
                    videos.ForgetFailures();
                }

                while (Next() is var (media, needsMeasure))
                {
                    await (needsMeasure ? MeasureAsync(media, stoppingToken) : PrepareVideoAsync(media, stoppingToken));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento normal; o que faltou é feito na próxima vez.
        }
        finally
        {
            queue.Changed -= OnQueueChanged;
            songs.Changed -= OnLibraryChanged;
            screens.Changed -= Wake;
        }
    }

    /// <summary>Volta a olhar a fila: um vídeo que parecia pronto precisa ser refeito.</summary>
    public void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }

    private (SongMedia Media, bool NeedsMeasure)? Next()
    {
        var ahead = 0;
        foreach (var media in Upcoming())
        {
            if (!media.Measured && !_failed.Contains(media.Id))
            {
                return (media, true);
            }

            if (ahead++ < VideosAhead && videos.State(media).Status == VideoStatus.Waiting)
            {
                return (media, false);
            }
        }

        return null;
    }

    private IEnumerable<SongMedia> Upcoming() => new[] { queue.OnStage() }.Concat(queue.Waiting())
        .Where(i => i is { Song.Available: true })
        .Select(i => songs.Media(i!.Song.Id))
        .OfType<SongMedia>();

    private async Task MeasureAsync(SongMedia media, CancellationToken cancellation)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var measure = await LowPriority(() => SongAnalyzer.Measure(sounds.Create(media, isBackground: true), cancellation));
            if (measure.DurationMs < 1000)
            {
                throw new SongSoundException("O áudio está vazio.");
            }

            // O sintetizador toca sempre no diapasão; o coro de alguns instrumentos é que confundiria a medida.
            var tuning = media.Media == MediaKind.Midi ? 0 : measure.TuningCents;
            songs.SetMeasured(media.Id, (int)Math.Round(measure.DurationMs), measure.GainDb, tuning);
            log.LogInformation(
                "Música {Id} medida em {Time:0} ms: {Duration:0.0} s, {Gain:+0.0;-0.0;0.0} dB, afinação {Tuning:+0;-0;0}",
                media.Id, watch.Elapsed.TotalMilliseconds, measure.DurationMs / 1000, measure.GainDb ?? 0, tuning);
            Measured?.Invoke(media.Id);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Na vez dela o palco tenta abrir e, se não der, explica o motivo a quem está usando.
            _failed.Add(media.Id);
            log.LogWarning(error, "A música {Id} não pôde ser medida", media.Id);
        }
    }

    private async Task PrepareVideoAsync(SongMedia media, CancellationToken stopping)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        lock (_lock)
        {
            _video = (media.Id, stop);
        }

        try
        {
            await videos.PrepareAsync(media, [.. Upcoming()], stop.Token);
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            // Deu lugar à música que foi chamada ao palco; este vídeo recomeça depois.
        }
        finally
        {
            lock (_lock)
            {
                _video = null;
            }
        }
    }

    private static Task<T> LowPriority<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception error)
            {
                done.SetException(error);
            }
        })
        { Name = "Medição de música", IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        return done.Task;
    }

    private void OnQueueChanged()
    {
        if (queue.OnStage()?.Song is { } song)
        {
            lock (_lock)
            {
                if (_video is var (busyWith, stop) && busyWith != song.Id && songs.Media(song.Id) is { } media && videos.State(media).Status == VideoStatus.Waiting)
                {
                    stop.Cancel();
                }
            }
        }

        Wake();
    }

    private void OnLibraryChanged()
    {
        // O arquivo pode ter sido trocado ou terminado de copiar.
        _retryFailed = true;
        Wake();
    }
}
