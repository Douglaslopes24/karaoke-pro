using System.Diagnostics;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Library;
using KaraokePro.Core.Queue;

namespace KaraokePro.Server.Library;

/// <summary>
/// Adianta o que dá para adiantar das músicas que estão na fila: mede o volume e a duração exata.
/// Uma por vez e com prioridade baixa, para não disputar com a que está tocando.
/// </summary>
public sealed class SongPreparer(QueueRepository queue, SongRepository songs, SongSounds sounds, ILogger<SongPreparer> log) : BackgroundService
{
    private readonly SemaphoreSlim _wake = new(1);
    private readonly HashSet<long> _failed = [];
    private volatile bool _retryFailed;

    /// <summary>A duração e o volume desta música acabaram de ser gravados.</summary>
    public event Action<long>? Measured;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        queue.Changed += Wake;
        songs.Changed += OnLibraryChanged;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await _wake.WaitAsync(stoppingToken);
                if (_retryFailed)
                {
                    _retryFailed = false;
                    _failed.Clear();
                }

                while (Next() is { } media)
                {
                    await PrepareAsync(media, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento normal; o que faltou é medido na próxima vez.
        }
        finally
        {
            queue.Changed -= Wake;
            songs.Changed -= OnLibraryChanged;
        }
    }

    private SongMedia? Next() => new[] { queue.OnStage() }.Concat(queue.Waiting())
        .Where(i => i is not null && i.Song.Available && !_failed.Contains(i.Song.Id))
        .Select(i => songs.Media(i!.Song.Id))
        .FirstOrDefault(m => m is { Measured: false });

    private async Task PrepareAsync(SongMedia media, CancellationToken cancellation)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var measure = await LowPriority(() => SongAnalyzer.Measure(sounds.Create(media, isBackground: true), cancellation));
            if (measure.DurationMs < 1000)
            {
                throw new SongSoundException("O áudio está vazio.");
            }

            songs.SetMeasured(media.Id, (int)Math.Round(measure.DurationMs), measure.GainDb);
            log.LogInformation("Música {Id} medida em {Time:0} ms: {Duration:0.0} s, {Gain:+0.0;-0.0;0.0} dB", media.Id, watch.Elapsed.TotalMilliseconds, measure.DurationMs / 1000, measure.GainDb ?? 0);
            Measured?.Invoke(media.Id);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Na vez dela o palco tenta abrir e, se não der, explica o motivo a quem está usando.
            _failed.Add(media.Id);
            log.LogWarning(error, "A música {Id} não pôde ser medida", media.Id);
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

    private void OnLibraryChanged()
    {
        // O arquivo pode ter sido trocado ou terminado de copiar.
        _retryFailed = true;
        Wake();
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }
}
