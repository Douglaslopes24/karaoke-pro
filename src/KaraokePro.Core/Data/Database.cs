using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Core.Data;

/// <summary>O banco estava estragado e foi trocado ao abrir.</summary>
/// <param name="CopiedAt">De quando é a cópia que entrou no lugar. Nulo: não havia nenhuma boa, e ele recomeçou vazio.</param>
/// <param name="DamagedFile">Onde ficou guardado o arquivo estragado.</param>
public sealed record Restoration(DateTimeOffset? CopiedAt, string DamagedFile);

/// <summary>
/// Banco SQLite do servidor. Abre conexões do pool, aplica as migrações embutidas e guarda
/// uma cópia do arquivo antes de alterar a estrutura de um banco que já tem dados. Se o arquivo
/// estragar, volta sozinho à última cópia boa: a festa de hoje vale mais que o placar de ontem.
/// </summary>
public sealed class Database : IDisposable
{
    public const string AutomaticCopy = "automatica";
    public const string ManualCopy = "manual";

    private const string MigrationPrefix = "Migrations/";
    private const string UpdateCopy = "antes-da-versao-";
    private const string DamagedCopy = "danificado";

    /// <summary>Quantas guardar de cada tipo. Um não toma o lugar do outro: quem copia à mão cinco vezes não perde as automáticas.</summary>
    private static readonly (string Label, int Keep)[] Copies = [(AutomaticCopy, 4), (ManualCopy, 4), (UpdateCopy, 2), (DamagedCopy, 1)];

    private readonly string _connectionString;
    private readonly ILogger _log;
    private volatile bool _isDamaged;

    public Database(string path, ILogger<Database>? log = null)
    {
        FilePath = Path.GetFullPath(path);
        _log = log ?? NullLogger<Database>.Instance;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = true,
            // Esperar mais do que isto por outro programa deixaria o palco parado.
            DefaultTimeout = 5,
        }.ToString();
    }

    public string FilePath { get; }

    /// <summary>Preenchido se, nesta abertura, uma cópia entrou no lugar do banco.</summary>
    public Restoration? Restoration { get; private set; }

    /// <summary>O arquivo estragou com o programa aberto. A troca pela cópia acontece na próxima abertura.</summary>
    public bool IsDamaged => _isDamaged;

    private string CopiesFolder => Path.Combine(Path.GetDirectoryName(FilePath)!, "copias");

    // Existe enquanto o programa está aberto. Se já estava lá, da última vez ele não foi fechado direito.
    private string OpenMark => FilePath + ".aberto";

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        connection.Execute("PRAGMA busy_timeout = 1000; PRAGMA synchronous = NORMAL; PRAGMA temp_store = MEMORY;");
        return connection;
    }

    /// <summary>Executa um conjunto de alterações numa única transação: ou grava tudo, ou nada.</summary>
    public T Write<T>(Func<SqliteConnection, T> work) => Read(connection =>
    {
        // IMMEDIATE reserva a escrita logo no início e evita erro de "banco ocupado" no meio.
        connection.Execute("BEGIN IMMEDIATE;");
        try
        {
            var result = work(connection);
            connection.Execute("COMMIT;");
            return result;
        }
        catch
        {
            Undo(connection);
            throw;
        }
    });

    public void Write(Action<SqliteConnection> work) => Write(connection =>
    {
        work(connection);
        return 0;
    });

    public T Read<T>(Func<SqliteConnection, T> work)
    {
        try
        {
            using var connection = Open();
            return work(connection);
        }
        catch (SqliteException error) when (DatabaseTrouble.IsDamage(error))
        {
            _isDamaged = true;
            throw;
        }
    }

    /// <summary>Deixa o banco pronto para uso: confere, troca pela última cópia se estiver estragado e traz para a versão atual.</summary>
    public int Migrate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        try
        {
            RequireHealth();
            return Update();
        }
        catch (SqliteException error) when (DatabaseTrouble.IsDamage(error))
        {
            _log.LogError(error, "O banco de dados está danificado");
            Restoration = Restore();
            _isDamaged = false;
            return Update();
        }
        finally
        {
            Mark();
        }
    }

    private int Update()
    {
        var isNew = !File.Exists(FilePath);

        using (var connection = Open())
        {
            connection.Execute("PRAGMA journal_mode = WAL;");
            connection.Execute("""
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version    INTEGER PRIMARY KEY,
                    name       TEXT NOT NULL,
                    applied_at INTEGER NOT NULL
                );
                """);
        }

        var current = Read(c => c.Scalar<int?>("SELECT MAX(version) FROM schema_migrations")) ?? 0;
        var migrations = LoadMigrations();
        if (current > migrations.Max(m => m.Version))
        {
            // Quem voltou a uma versão antiga do programa: gravar numa estrutura desconhecida estragaria os dados.
            throw new InvalidOperationException("Os dados do karaokê são de uma versão mais nova do programa. Instale a versão mais nova e eles voltam como estavam: nada foi apagado.");
        }

        var pending = migrations.Where(m => m.Version > current).OrderBy(m => m.Version).ToList();
        if (pending.Count == 0)
        {
            return current;
        }

        if (!isNew && current > 0)
        {
            var backup = Backup($"{UpdateCopy}{pending[^1].Version}");
            _log.LogInformation("Cópia de segurança do banco criada em {Path}", backup);
        }

        foreach (var migration in pending)
        {
            Write(connection =>
            {
                connection.Execute(migration.Sql);
                connection.Execute(
                    "INSERT INTO schema_migrations (version, name, applied_at) VALUES ($v, $n, $t)",
                    ("$v", migration.Version), ("$n", migration.Name), ("$t", DateTimeOffset.UtcNow));
            });
            _log.LogInformation("Banco atualizado para a versão {Version} ({Name})", migration.Version, migration.Name);
        }

        return pending[^1].Version;
    }

    /// <summary>Cópia consistente do banco, mesmo com o servidor em uso.</summary>
    public string Backup(string label)
    {
        Directory.CreateDirectory(CopiesFolder);
        var target = CopyPath(label);
        // Só ganha o nome de cópia depois de completa e no disco: faltando luz no meio, não sobra uma pela metade.
        var partial = target + ".parcial";
        try
        {
            Read(c => c.Execute("VACUUM INTO $path", ("$path", partial)));
            using (var written = new FileStream(partial, FileMode.Open, FileAccess.ReadWrite))
            {
                written.Flush(flushToDisk: true);
            }

            File.Move(partial, target);
        }
        catch
        {
            TryDelete(new FileInfo(partial));
            throw;
        }

        ForgetOldCopies();
        return target;
    }

    /// <summary>Quando foi feita a última cópia: a de um tipo, ou qualquer uma que sirva.</summary>
    public DateTimeOffset? LastCopyAt(string? label = null)
        => (label is null ? GoodCopies() : CopiesOf(label)).FirstOrDefault() is { } last ? last.LastWriteTimeUtc : null;

    /// <summary>Fecha as conexões guardadas. O SQLite junta o diário ao arquivo principal e solta os dois.</summary>
    public void Dispose()
    {
        ClosePool();
        if (!_isDamaged)
        {
            TryDelete(new FileInfo(OpenMark));
        }
    }

    /// <summary>
    /// Conferir tudo leva tempo num banco grande, e quase nunca é preciso: só depois de uma queda de
    /// energia, de um programa morto à força ou de um erro na leitura.
    /// </summary>
    private void RequireHealth()
    {
        var file = new FileInfo(FilePath);
        if (!file.Exists || !File.Exists(OpenMark))
        {
            return;
        }

        if (file.Length == 0 && CopiesOf(AutomaticCopy).Any())
        {
            throw DatabaseTrouble.Damage("o arquivo ficou vazio.");
        }

        if (Read(c => c.Scalar<string>("PRAGMA quick_check(1)")) is var verdict && verdict != "ok")
        {
            throw DatabaseTrouble.Damage(verdict ?? "não pôde ser conferido.");
        }
    }

    /// <summary>Guarda o arquivo estragado de lado e põe no lugar a cópia mais nova que estiver inteira.</summary>
    private Restoration Restore()
    {
        ClosePool();
        Directory.CreateDirectory(CopiesFolder);
        var damaged = CopyPath(DamagedCopy);
        foreach (var part in new[] { "", "-wal", "-shm" })
        {
            if (File.Exists(FilePath + part))
            {
                File.Move(FilePath + part, damaged + part);
            }
        }

        ForgetOldCopies();
        foreach (var copy in GoodCopies())
        {
            if (IsHealthy(copy.FullName))
            {
                File.Copy(copy.FullName, FilePath);
                _log.LogWarning("O banco danificado foi guardado em {Damaged}, e a cópia {Copy} entrou no lugar", damaged, copy.FullName);
                return new Restoration(copy.LastWriteTimeUtc, damaged);
            }
        }

        _log.LogWarning("O banco danificado foi guardado em {Damaged}. Não havia cópia boa: o karaokê recomeça sem histórico", damaged);
        return new Restoration(null, damaged);
    }

    private static bool IsHealthy(string path)
    {
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            connection.Open();
            return connection.Scalar<string>("PRAGMA quick_check(1)") == "ok" && connection.Scalar<int>("SELECT COUNT(*) FROM schema_migrations") > 0;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    private string CopyPath(string label) => Path.Combine(CopiesFolder, $"{Path.GetFileNameWithoutExtension(FilePath)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{label}.db");

    private IEnumerable<FileInfo> CopiesOf(string label) => Directory.Exists(CopiesFolder)
        ? new DirectoryInfo(CopiesFolder).GetFiles($"*-{label}*.db").OrderByDescending(f => f.LastWriteTimeUtc)
        : [];

    private IEnumerable<FileInfo> GoodCopies()
        => Copies.Where(c => c.Label != DamagedCopy).SelectMany(c => CopiesOf(c.Label)).OrderByDescending(f => f.LastWriteTimeUtc);

    private void ForgetOldCopies()
    {
        foreach (var old in Copies.SelectMany(c => CopiesOf(c.Label).Skip(c.Keep)))
        {
            TryDelete(old);
            TryDelete(new FileInfo(old.FullName + "-wal"));
            TryDelete(new FileInfo(old.FullName + "-shm"));
        }
    }

    private void TryDelete(FileInfo file)
    {
        try
        {
            file.Delete();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(error, "Não foi possível apagar {Path}", file.FullName);
        }
    }

    private void ClosePool()
    {
        using var connection = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(connection);
    }

    private void Mark()
    {
        try
        {
            File.WriteAllText(OpenMark, "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(error, "Não foi possível marcar o banco como aberto");
        }
    }

    /// <summary>Alguns erros, como o de disco cheio, já desfazem a transação sozinhos.</summary>
    private static void Undo(SqliteConnection connection)
    {
        try
        {
            connection.Execute("ROLLBACK;");
        }
        catch (SqliteException)
        {
            // Quem chamou precisa saber do primeiro erro, e não deste.
        }
    }

    internal static IReadOnlyList<Migration> LoadMigrations()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(MigrationPrefix, StringComparison.Ordinal))
            .Select(name =>
            {
                var file = Path.GetFileNameWithoutExtension(name[MigrationPrefix.Length..]);
                var separator = file.IndexOf('_', StringComparison.Ordinal);
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                return new Migration(int.Parse(file[..separator], System.Globalization.CultureInfo.InvariantCulture), file[(separator + 1)..], reader.ReadToEnd());
            })
            .OrderBy(m => m.Version)
            .ToList();
    }

    internal sealed record Migration(int Version, string Name, string Sql);
}
