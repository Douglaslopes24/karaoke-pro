using System.Threading.Channels;
using KaraokePro.Core.Data;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace KaraokePro.Core.Library.Import;

public sealed record LibraryFolder(string Path, NameOrder Order = NameOrder.Auto);

public sealed record ScanProgress(int Total, int Done, int Added, int Updated, int Failed);

/// <param name="Songs">Músicas disponíveis agora.</param>
/// <param name="Missing">Músicas que saíram da lista porque os arquivos sumiram.</param>
/// <param name="Failed">Arquivos que não viraram música.</param>
/// <param name="AbsentFolders">Pastas que não estavam acessíveis: um pen drive retirado, por exemplo.</param>
public sealed record ScanResult(int Songs, int Added, int Updated, int Restored, int Missing, int Failed, IReadOnlyList<string> AbsentFolders);

public sealed record ImportProblem(string Path, string Reason, DateTimeOffset FoundAt);

/// <summary>
/// Mantém o catálogo igual às pastas. Só abre os arquivos novos ou alterados; uma música que some
/// fica guardada com favoritas e histórico, e volta quando o arquivo reaparece, mesmo em outra pasta.
/// </summary>
public sealed class LibraryScanner(Database database, SongRepository songs, SongReader reader, CoverStore covers, ILogger<LibraryScanner> log)
{
    private const int BatchSize = 40;
    private static readonly TimeSpan BatchTime = TimeSpan.FromSeconds(1.5);

    /// <summary>Quem está escolhendo uma música relê a lista a cada aviso: numa leitura longa, eles vêm espaçados.</summary>
    private static readonly TimeSpan AnnounceTime = TimeSpan.FromSeconds(10);

    private static readonly EnumerationOptions Everything = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        MaxRecursionDepth = 24,
        AttributesToSkip = FileAttributes.System | FileAttributes.Hidden,
    };

    private readonly SongGrouper _grouper = new();

    public IReadOnlyList<ImportProblem> Problems() => database.Read(c => c.Query(
        "SELECT path, reason, found_at FROM import_problems ORDER BY path",
        r => new ImportProblem(r.GetString(0), r.GetString(1), r.Instant(2))));

    /// <param name="rereadAll">Lê tudo de novo, mesmo o que não mudou.</param>
    public async Task<ScanResult> ScanAsync(IReadOnlyList<LibraryFolder> folders, bool rereadAll = false, Action<ScanProgress>? progress = null, CancellationToken cancellation = default)
    {
        var problems = new List<(SourceFile File, string Reason)>();
        var absent = new List<string>();
        var sources = new Dictionary<string, SongSource>();
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder.Path))
            {
                absent.Add(folder.Path);
                continue;
            }

            foreach (var source in Collect(folder, problems, cancellation))
            {
                // Pastas uma dentro da outra encontram a mesma música duas vezes.
                sources.TryAdd(source.Key, source);
            }
        }

        var known = Known();
        var knownProblems = database.Read(c => c.Query("SELECT path, signature FROM import_problems", r => (Path: r.GetString(0), Signature: r.GetString(1)))).ToDictionary(p => p.Path, p => p.Signature);
        var missing = known.Values.Where(k => !sources.ContainsKey(k.Key)).ToList();
        var pending = new List<SongSource>();
        var back = new List<long>();
        foreach (var source in sources.Values)
        {
            var song = known.GetValueOrDefault(source.Key);
            if (!rereadAll && song?.Signature == source.Signature)
            {
                if (!song.IsAvailable)
                {
                    back.Add(song.Id);
                }
            }
            else if (rereadAll || knownProblems.GetValueOrDefault(source.Main.Path) != source.Signature)
            {
                // Um arquivo que falhou só é tentado de novo quando muda.
                pending.Add(source);
            }
        }

        Relocate(pending, known, missing);
        var gone = missing.Where(m => m.IsAvailable).Select(m => m.Id).ToList();
        if (back.Count > 0 || gone.Count > 0)
        {
            database.Write(c =>
            {
                SetAvailable(c, back, true);
                SetAvailable(c, gone, false);
            });
            songs.NotifyChanged();
        }

        var (added, updated) = await ReadAllAsync(pending, known, progress, cancellation);
        ForgetProblems(sources.Values.Select(s => s.Main.Path).ToHashSet(), problems);
        RemoveUnusedCovers();
        songs.NotifyChanged();
        var failed = database.Read(c => c.Scalar<int>("SELECT COUNT(*) FROM import_problems"));
        var result = new ScanResult(songs.Count(), added, updated, back.Count, gone.Count, failed, absent);
        log.LogInformation("Biblioteca conferida: {Songs} músicas, {Added} novas, {Updated} atualizadas, {Back} de volta, {Gone} ausentes, {Failed} com problema", result.Songs, added, updated, back.Count, gone.Count, failed);
        return result;
    }

    private IEnumerable<SongSource> Collect(LibraryFolder folder, List<(SourceFile, string)> problems, CancellationToken cancellation)
    {
        var root = new DirectoryInfo(folder.Path);
        var files = root.EnumerateFiles("*", Everything).Where(f => SongGrouper.IsInteresting(f.Name));
        foreach (var group in files.GroupBy(f => f.DirectoryName!))
        {
            cancellation.ThrowIfCancellationRequested();
            var entries = group.Select(f => new SourceFile(f.FullName, f.Length, DateTimeOffset.FromUnixTimeMilliseconds(new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds())))
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var source in _grouper.Group(group.Key, entries, FolderNames(root, group.Key), folder.Order, problems))
            {
                yield return source;
            }
        }
    }

    /// <summary>"Sertanejo/Chitãozinho" dentro da biblioteca vira ["Chitãozinho", "Sertanejo"].</summary>
    private static List<string> FolderNames(DirectoryInfo root, string directory)
    {
        var relative = Path.GetRelativePath(root.FullName, directory);
        var names = relative == "." ? [] : relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Reverse().ToList();
        names.Add(root.Name);
        return names;
    }

    private Dictionary<string, KnownSong> Known() => database.Read(c => c.Query(
        """
        SELECT s.id, s.source_key, s.signature, s.available, f.path, f.size
        FROM songs s LEFT JOIN song_files f ON f.song_id = s.id
            AND f.role = (SELECT role FROM song_files WHERE song_id = s.id ORDER BY CASE role WHEN 'audio' THEN 0 WHEN 'video' THEN 1 WHEN 'midi' THEN 2 ELSE 3 END LIMIT 1)
        """,
        r => new KnownSong(r.GetInt64(0), r.GetString(1), r.GetString(2), r.Flag(3), r.Text(4), r.Long(5) ?? 0))).ToDictionary(s => s.Key);

    /// <summary>Um arquivo novo com o mesmo nome e tamanho de um que sumiu é o mesmo, mudado de pasta.</summary>
    private void Relocate(List<SongSource> pending, Dictionary<string, KnownSong> known, List<KnownSong> missing)
    {
        var lost = missing.Where(m => m.MainPath is not null).GroupBy(m => (Path.GetFileName(m.MainPath!), m.MainSize)).ToDictionary(g => g.Key, g => new Queue<KnownSong>(g));
        foreach (var source in pending.Where(s => !known.ContainsKey(s.Key)))
        {
            if (!lost.TryGetValue((source.Main.Name, source.Main.Size), out var candidates) || !candidates.TryDequeue(out var song))
            {
                continue;
            }

            database.Write(c => c.Execute("UPDATE songs SET source_key = $k, updated_at = $t WHERE id = $id", ("$k", source.Key), ("$t", DateTimeOffset.UtcNow), ("$id", song.Id)));
            missing.Remove(song);
            known.Remove(song.Key);
            known[source.Key] = song with { Key = source.Key };
        }
    }

    private async Task<(int Added, int Updated)> ReadAllAsync(List<SongSource> pending, Dictionary<string, KnownSong> known, Action<ScanProgress>? progress, CancellationToken cancellation)
    {
        int added = 0, updated = 0, failed = 0, done = 0;
        var batch = new List<(SongSource Source, SongDraft? Draft, string? Problem)>();
        var lastSave = Environment.TickCount64;
        var lastAnnounce = long.MinValue / 2;
        progress?.Invoke(new ScanProgress(pending.Count, 0, 0, 0, 0));

        var results = Channel.CreateBounded<(SongSource Source, SongDraft? Draft, string? Problem)>(BatchSize);
        // Metade dos núcleos: quem está cantando enquanto a biblioteca carrega não pode perceber.
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = cancellation };
        var reading = Task.Run(async () =>
        {
            try
            {
                await Parallel.ForEachAsync(pending, options, async (source, token) => await results.Writer.WriteAsync(await ReadOneAsync(source, token), token));
                results.Writer.Complete();
            }
            catch (Exception error)
            {
                // Quem consome recebe o erro no lugar do próximo item.
                results.Writer.Complete(error);
            }
        }, CancellationToken.None);

        try
        {
            await foreach (var item in results.Reader.ReadAllAsync(cancellation))
            {
                batch.Add(item);
                done++;
                if (item.Draft is null)
                {
                    failed++;
                }
                else if (known.ContainsKey(item.Source.Key))
                {
                    updated++;
                }
                else
                {
                    added++;
                }

                if (batch.Count >= BatchSize || Environment.TickCount64 - lastSave > BatchTime.TotalMilliseconds || done == pending.Count)
                {
                    Save(batch);
                    batch.Clear();
                    lastSave = Environment.TickCount64;
                    if (lastSave - lastAnnounce > AnnounceTime.TotalMilliseconds)
                    {
                        songs.NotifyChanged();
                        lastAnnounce = lastSave;
                    }

                    progress?.Invoke(new ScanProgress(pending.Count, done, added, updated, failed));
                }
            }
        }
        finally
        {
            await reading;
        }

        return (added, updated);
    }

    private async Task<(SongSource Source, SongDraft? Draft, string? Problem)> ReadOneAsync(SongSource source, CancellationToken cancellation)
    {
        try
        {
            return (source, await reader.ReadAsync(source, cancellation), null);
        }
        catch (ImportException error)
        {
            log.LogWarning("{File} não entrou na biblioteca: {Reason}", source.Main.Path, error.Message);
            return (source, null, error.Message);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Um arquivo inesperado não pode parar a importação dos outros.
            log.LogError(error, "Falha ao ler {File}", source.Main.Path);
            return (source, null, "O arquivo não pôde ser lido.");
        }
    }

    private void Save(List<(SongSource Source, SongDraft? Draft, string? Problem)> batch) => database.Write(c =>
    {
        foreach (var (source, draft, problem) in batch)
        {
            if (draft is not null)
            {
                SongRepository.Save(c, draft);
                c.Execute("DELETE FROM import_problems WHERE path = $p", ("$p", source.Main.Path));
                continue;
            }

            SaveProblem(c, source.Main.Path, source.Signature, problem!);
            // Uma versão antiga da música que agora não abre deixa de ser oferecida.
            c.Execute("UPDATE songs SET available = 0, signature = '' WHERE source_key = $k", ("$k", source.Key));
        }
    });

    private void ForgetProblems(HashSet<string> present, List<(SourceFile File, string Reason)> loose) => database.Write(c =>
    {
        var current = loose.Select(l => l.File.Path).ToHashSet();
        foreach (var path in c.Query("SELECT path FROM import_problems", r => r.GetString(0)).Where(p => !present.Contains(p) && !current.Contains(p)))
        {
            c.Execute("DELETE FROM import_problems WHERE path = $p", ("$p", path));
        }

        foreach (var (file, reason) in loose)
        {
            SaveProblem(c, file.Path, $"{file.Size}:{file.ModifiedAt.ToUnixTimeMilliseconds()}", reason);
        }
    });

    private static void SaveProblem(SqliteConnection c, string path, string signature, string reason) => c.Execute(
        """
        INSERT INTO import_problems (path, signature, reason, found_at) VALUES ($p, $s, $r, $t)
        ON CONFLICT (path) DO UPDATE SET signature = excluded.signature, reason = excluded.reason
        """,
        ("$p", path), ("$s", signature), ("$r", reason), ("$t", DateTimeOffset.UtcNow));

    private static void SetAvailable(SqliteConnection c, List<long> ids, bool available)
    {
        foreach (var id in ids)
        {
            c.Execute("UPDATE songs SET available = $a, updated_at = $t WHERE id = $id", ("$a", available), ("$t", DateTimeOffset.UtcNow), ("$id", id));
        }
    }

    private void RemoveUnusedCovers()
        => covers.RemoveUnused(database.Read(c => c.Query("SELECT DISTINCT cover FROM songs WHERE cover IS NOT NULL", r => r.GetString(0))).ToHashSet());

    private sealed record KnownSong(long Id, string Key, string Signature, bool IsAvailable, string? MainPath, long MainSize);
}
