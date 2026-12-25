using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KaraokePro.Core.Data;
using KaraokePro.Core.Library;
using KaraokePro.Core.Media;
using KaraokePro.Server.Stage;

namespace KaraokePro.Server.Library;

public enum VideoStatus
{
    /// <summary>A música não tem vídeo.</summary>
    None,

    /// <summary>Ainda não foi visto o que ele precisa.</summary>
    Waiting,
    Working,
    Ready,
    Failed,
}

/// <param name="Path">O arquivo que a televisão deve receber.</param>
/// <param name="Version">Muda quando o arquivo muda; vai no endereço para o navegador não usar um antigo.</param>
/// <param name="StartMs">Tempo escrito no começo do arquivo. O som é contado do zero; o navegador, daqui.</param>
/// <param name="Percent">Andamento enquanto é preparado.</param>
public sealed record VideoState(VideoStatus Status, string Path = "", string ContentType = "", string Version = "", double StartMs = 0, int Percent = 0, string? Problem = null);

/// <summary>
/// Os vídeos na forma em que a televisão consegue mostrar. O que ela já entende sai do arquivo
/// original; o resto é convertido uma vez e guardado, com limite de espaço.
/// </summary>
public sealed class VideoStore
{
    private const long MaxBytes = 12L * 1024 * 1024 * 1024;
    private const long KeepFreeBytes = 3L * 1024 * 1024 * 1024;
    private const string Partial = ".parcial";

    private readonly DataFolder _data;
    private readonly MediaTools _tools;
    private readonly Screens _screens;
    private readonly ILogger<VideoStore> _log;
    private readonly VideoConverter _converter;
    private readonly ConcurrentDictionary<string, MediaInfo?> _probed = new();
    private readonly ConcurrentDictionary<string, Resort> _resort = new();
    private readonly ConcurrentDictionary<string, string> _failed = new();
    private volatile Work? _work;

    /// <summary>Um vídeo ficou pronto, ou não vai ficar.</summary>
    public event Action? Finished;

    public VideoStore(DataFolder data, MediaTools tools, Screens screens, ILogger<VideoStore> log)
    {
        _data = data;
        _tools = tools;
        _screens = screens;
        _log = log;
        _converter = new VideoConverter(tools);
        foreach (var leftover in Directory.EnumerateFiles(data.Cache, "*" + Partial))
        {
            TryDelete(leftover);
        }
    }

    public VideoState State(SongMedia media)
    {
        if (media.Find(SongFileRole.Video) is not { } file)
        {
            return new VideoState(VideoStatus.None);
        }

        var key = KeyOf(file);
        if (_failed.TryGetValue(key, out var problem))
        {
            return new VideoState(VideoStatus.Failed, Problem: problem);
        }

        if (_work is { } work && work.Key == key)
        {
            return new VideoState(VideoStatus.Working, Percent: work.Percent);
        }

        if (!_probed.TryGetValue(key, out var info) || info is null)
        {
            return new VideoState(VideoStatus.Waiting);
        }

        var plan = PlanFor(key, info);
        if (plan.Step == VideoStep.Direct)
        {
            return new VideoState(VideoStatus.Ready, file.Path, plan.ContentType, key, info.StartMs);
        }

        return FindPrepared(key, plan) is { } ready
            ? new VideoState(VideoStatus.Ready, ready.Path, ready.IsWebM ? "video/webm" : "video/mp4", Path.GetFileNameWithoutExtension(ready.Path))
            : new VideoState(VideoStatus.Waiting);
    }

    /// <summary>Deixa o vídeo pronto. Se não der, o motivo fica em <see cref="State"/>.</summary>
    /// <param name="protectedSongs">Músicas da fila: os vídeos delas não são apagados para abrir espaço.</param>
    public async Task PrepareAsync(SongMedia media, IReadOnlyCollection<SongMedia> protectedSongs, CancellationToken cancellation)
    {
        if (media.Find(SongFileRole.Video) is not { } file)
        {
            return;
        }

        var key = KeyOf(file);
        var work = new Work(key);
        _work = work;
        try
        {
            var info = _probed.GetValueOrDefault(key) ?? await _tools.ProbeAsync(file.Path, cancellation);
            if (info?.VideoCodec is null)
            {
                throw new VideoException("O arquivo não tem uma imagem que possa ser mostrada.");
            }

            _probed[key] = info;
            var plan = PlanFor(key, info);
            if (plan.Step == VideoStep.Repack && FindPrepared(key, plan) is null)
            {
                try
                {
                    await ProduceAsync(file, info, plan, work, protectedSongs, cancellation);
                }
                catch (VideoException error)
                {
                    _log.LogInformation(error, "O vídeo da música {Id} não pôde ser só copiado; convertendo", media.Id);
                    _resort[key] = Resort.Convert;
                    plan = PlanFor(key, info);
                }
            }

            if (plan.Step == VideoStep.Convert && FindPrepared(key, plan) is null)
            {
                await ProduceAsync(file, info, plan, work, protectedSongs, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            _failed[key] = error is VideoException ? error.Message : "O vídeo não pôde ser preparado.";
            _log.LogWarning(error, "O vídeo da música {Id} não pôde ser preparado", media.Id);
        }
        finally
        {
            _work = null;
        }

        Finished?.Invoke();
    }

    /// <summary>A televisão recebeu o vídeo e não conseguiu tocar, embora dissesse conhecer o formato.</summary>
    /// <returns>Falso quando não há mais o que tentar.</returns>
    public bool Reject(SongMedia media)
    {
        if (media.Find(SongFileRole.Video) is not { } file || KeyOf(file) is var key && _probed.GetValueOrDefault(key) is not { } info)
        {
            return false;
        }

        var refused = PlanFor(key, info);
        foreach (var resort in Enum.GetValues<Resort>().Where(r => r > _resort.GetValueOrDefault(key)))
        {
            _resort[key] = resort;
            if (PlanFor(key, info) != refused)
            {
                return true;
            }
        }

        _failed[key] = "A televisão não conseguiu mostrar este vídeo.";
        return false;
    }

    /// <summary>Permite tentar de novo o que falhou: o arquivo pode ter terminado de copiar.</summary>
    public void ForgetFailures() => _failed.Clear();

    public (int Files, long Bytes) Usage()
    {
        var files = Prepared();
        return (files.Count, files.Sum(f => f.Length));
    }

    /// <summary>Apaga o que não está sendo usado agora.</summary>
    public void Clear(IReadOnlyCollection<SongMedia> protectedSongs) => Trim(0, protectedSongs);

    private async Task ProduceAsync(SongFile file, MediaInfo info, VideoPlan plan, Work work, IReadOnlyCollection<SongMedia> protectedSongs, CancellationToken cancellation)
    {
        // O convertido raramente passa disto; o copiado tem o tamanho do original.
        Trim(MaxBytes - (plan.Step == VideoStep.Repack ? file.Size : 300_000_000), protectedSongs);
        var watch = Stopwatch.StartNew();
        var temporary = Path.Combine(_data.Cache, work.Key + Partial);
        try
        {
            var made = await _converter.RunAsync(file.Path, info, plan, temporary, new Progress(work), cancellation);
            File.Move(temporary, PathFor(work.Key, made), overwrite: true);
            _log.LogInformation("Vídeo {File} pronto em {Time:0.0} s ({Step}, {Codec})", Path.GetFileName(file.Path), watch.Elapsed.TotalSeconds, made.Step, made.Codec);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private VideoPlan PlanFor(string key, MediaInfo info) => _resort.GetValueOrDefault(key) switch
    {
        Resort.Simplest => VideoPlan.Simplest,
        var resort => VideoPlan.For(info, _screens.Plays, mustConvert: resort == Resort.Convert),
    };

    /// <summary>O arquivo já preparado para este plano, ou a versão que serve a qualquer tela.</summary>
    private (string Path, bool IsWebM)? FindPrepared(string key, VideoPlan plan)
    {
        foreach (var candidate in new[] { plan, VideoPlan.Simplest })
        {
            var path = PathFor(key, candidate);
            if (File.Exists(path))
            {
                return (path, candidate.IsWebM);
            }
        }

        return null;
    }

    private string PathFor(string key, VideoPlan plan) => Path.Combine(_data.Cache, $"{key}-{(plan.Step == VideoStep.Repack ? "copia" : plan.Codec.ToString().ToLowerInvariant())}{plan.Extension}");

    private List<FileInfo> Prepared() => [.. new DirectoryInfo(_data.Cache).EnumerateFiles().Where(f => f.Extension is ".mp4" or ".webm")];

    /// <summary>Apaga os usados há mais tempo até caber no limite, sem encher o disco.</summary>
    private void Trim(long limit, IReadOnlyCollection<SongMedia> protectedSongs)
    {
        var keep = protectedSongs.Select(m => m.Find(SongFileRole.Video)).OfType<SongFile>().Select(KeyOf).ToHashSet();
        var files = Prepared();
        var total = files.Sum(f => f.Length);
        var allowed = Math.Max(0, Math.Min(limit, total + FreeSpace() - KeepFreeBytes));
        foreach (var file in files.OrderBy(f => f.LastWriteTimeUtc))
        {
            if (total <= allowed)
            {
                break;
            }

            if (!keep.Contains(file.Name.Split('-')[0]) && TryDelete(file.FullName))
            {
                total -= file.Length;
            }
        }
    }

    /// <summary>Marca o uso, para os vídeos mais cantados ficarem.</summary>
    public void Touch(VideoState state)
    {
        if (state.Status == VideoStatus.Ready && Path.GetDirectoryName(state.Path) == _data.Cache)
        {
            try
            {
                File.SetLastWriteTimeUtc(state.Path, DateTime.UtcNow);
            }
            catch (IOException)
            {
                // Em uso pela televisão: a data fica para a próxima.
            }
        }
    }

    private long FreeSpace()
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(_data.Cache)).AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Pasta de dados na rede: o Windows não informa o espaço; vale só o limite do karaokê.
            return MaxBytes + KeepFreeBytes;
        }
    }

    private static string KeyOf(SongFile file)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{file.Path}|{file.Size}|{file.ModifiedAt.ToUnixTimeMilliseconds()}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..20];
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Até onde já foi preciso ir para a televisão aceitar o vídeo.</summary>
    private enum Resort
    {
        Planned,
        Convert,
        Simplest,
    }

    private sealed class Work(string key)
    {
        public string Key { get; } = key;

        public volatile int Percent;
    }

    private sealed class Progress(Work work) : IProgress<double>
    {
        public void Report(double value) => work.Percent = (int)(value * 100);
    }
}
