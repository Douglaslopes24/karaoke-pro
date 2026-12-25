using System.Collections.Concurrent;
using KaraokePro.Audio.Playback;
using KaraokePro.Core.Library.Import;
using KaraokePro.Core.Media;
using KaraokePro.Core.Settings;

namespace KaraokePro.Server.Library;

/// <param name="Running">Uma varredura está em andamento.</param>
public sealed record ScanState(bool Running, ScanProgress? Progress, ScanResult? Last, DateTimeOffset? FinishedAt, string? Error);

/// <summary>Mantém a biblioteca em dia: varre ao abrir, quando uma pasta muda e quando alguém pede.</summary>
public sealed class LibraryService(LibraryScanner scanner, SettingsStore settings, KaraokeServerOptions options, MediaTools tools, SoundFontStore fonts, ILogger<LibraryService> log) : BackgroundService
{
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan LookForAbsent = TimeSpan.FromSeconds(20);

    private readonly SemaphoreSlim _wake = new(0);
    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<string, FileSystemWatcher> _watchers = new();
    private volatile ScanState _state = new(false, null, null, null, null);
    private bool _requested = true;
    private bool _rereadAll;
    private long _lastFileEvent = long.MinValue / 2;

    /// <summary>Mudou o andamento, o resultado ou as pastas.</summary>
    public event Action? StateChanged;

    public ScanState State => _state;

    public bool HasMediaTools => tools.IsAvailable;

    public bool HasSoundFont => fonts.IsAvailable;

    private bool IsRequested
    {
        get
        {
            lock (_lock)
            {
                return _requested;
            }
        }
    }

    public IReadOnlyList<ImportProblem> Problems() => scanner.Problems();

    public IReadOnlyList<LibraryFolder> Folders() => settings.Get<LibrarySettings>().Folders ?? [];

    public void RequestScan(bool rereadAll = false)
    {
        lock (_lock)
        {
            _requested = true;
            _rereadAll |= rereadAll;
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        settings.Changed += OnSettingsChanged;
        try
        {
            CreateFirstFolder();
            while (!stoppingToken.IsCancellationRequested)
            {
                Watch();
                if (await TakeRequestAsync(stoppingToken) is { } rereadAll)
                {
                    await ScanAsync(rereadAll, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento normal: o que já foi lido está gravado.
        }
        finally
        {
            settings.Changed -= OnSettingsChanged;
            foreach (var path in _watchers.Keys)
            {
                StopWatching(path);
            }
        }
    }

    /// <returns>Se é para reler tudo; nulo quando acordou sem nada a fazer.</returns>
    private async Task<bool?> TakeRequestAsync(CancellationToken cancellation)
    {
        if (!IsRequested)
        {
            // Uma pasta que não estava lá (pen drive, rede) pode voltar sem aviso nenhum.
            var absent = _state.Last?.AbsentFolders ?? [];
            await _wake.WaitAsync(absent.Count > 0 ? LookForAbsent : Timeout.InfiniteTimeSpan, cancellation);
            if (absent.Any(Directory.Exists))
            {
                RequestScan();
            }

            return null;
        }

        // Copiando arquivos: espera a pasta sossegar para não ler nada pela metade.
        while (Environment.TickCount64 - Interlocked.Read(ref _lastFileEvent) < Quiet.TotalMilliseconds)
        {
            await Task.Delay(250, cancellation);
        }

        lock (_lock)
        {
            (_requested, var rereadAll, _rereadAll) = (false, _rereadAll, false);
            return rereadAll;
        }
    }

    private async Task ScanAsync(bool rereadAll, CancellationToken cancellation)
    {
        var folders = Folders().ToList();
        if (settings.Get<LibrarySettings>().DemoSongs && options.DemoFolder is { } demo && Directory.Exists(demo))
        {
            folders.Add(new LibraryFolder(demo, NameOrder.ArtistFirst));
        }

        Set(_state with { Running = true, Progress = null, Error = null });
        try
        {
            var result = await Task.Run(() => scanner.ScanAsync(folders, rereadAll, p => Set(_state with { Progress = p }), cancellation), cancellation);
            Set(new ScanState(false, null, result, DateTimeOffset.UtcNow, null));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogError(error, "A varredura da biblioteca falhou");
            Set(_state with { Running = false, Progress = null, FinishedAt = DateTimeOffset.UtcNow, Error = "A leitura das pastas falhou. O detalhe está no registro." });
        }
    }

    private void CreateFirstFolder()
    {
        if (settings.Get<LibrarySettings>().Folders is not null)
        {
            return;
        }

        // Contas sem perfil (serviço, contêiner) não têm uma pasta Músicas.
        var folder = Path.IsPathFullyQualified(options.MusicFolder) ? options.MusicFolder : Path.Combine(options.DataDirectory, "musicas");
        try
        {
            Directory.CreateDirectory(folder);
            settings.Update<LibrarySettings>(s => s with { Folders = [new LibraryFolder(folder)] });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(error, "A pasta de músicas {Folder} não pôde ser criada", folder);
            settings.Update<LibrarySettings>(s => s with { Folders = [] });
        }
    }

    private void Watch()
    {
        var wanted = settings.Get<LibrarySettings>().Watch ? Folders().Select(f => f.Path).Where(Directory.Exists).ToHashSet() : [];
        foreach (var gone in _watchers.Keys.Where(k => !wanted.Contains(k)))
        {
            StopWatching(gone);
        }

        foreach (var path in wanted.Where(p => !_watchers.ContainsKey(p)))
        {
            try
            {
                var watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                watcher.Created += OnFileEvent;
                watcher.Changed += OnFileEvent;
                watcher.Deleted += OnFileEvent;
                watcher.Renamed += OnFileEvent;
                // A pasta sumiu, ou foram arquivos demais de uma vez: recomeça do zero com uma varredura.
                watcher.Error += (_, _) =>
                {
                    StopWatching(path);
                    RequestScan();
                };
                _watchers[path] = watcher;
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
            {
                StopWatching(path);
                log.LogInformation("As mudanças em {Folder} não podem ser acompanhadas ({Error}); use o botão de atualizar", path, error.Message);
            }
        }
    }

    private void StopWatching(string path)
    {
        if (_watchers.TryRemove(path, out var watcher))
        {
            watcher.Dispose();
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        // Pastas mudam de data a cada arquivo; só arquivos de música e as próprias pastas renomeadas importam.
        if (e.ChangeType == WatcherChangeTypes.Changed && !SongGrouper.IsInteresting(e.FullPath))
        {
            return;
        }

        Interlocked.Exchange(ref _lastFileEvent, Environment.TickCount64);
        RequestScan();
    }

    private void OnSettingsChanged(string section)
    {
        if (section == LibrarySettings.SectionName)
        {
            RequestScan();
            StateChanged?.Invoke();
        }
    }

    private void Set(ScanState state)
    {
        _state = state;
        StateChanged?.Invoke();
    }
}
