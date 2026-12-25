using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Core.Data;

/// <summary>
/// Banco SQLite do servidor. Abre conexões do pool, aplica as migrações embutidas e guarda
/// uma cópia do arquivo antes de alterar a estrutura de um banco que já tem dados.
/// </summary>
public sealed class Database : IDisposable
{
    private const string MigrationPrefix = "Migrations/";
    private const int BackupsToKeep = 5;

    private readonly string _connectionString;
    private readonly ILogger _log;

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
            DefaultTimeout = 10,
        }.ToString();
    }

    public string FilePath { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        connection.Execute("PRAGMA busy_timeout = 8000; PRAGMA synchronous = NORMAL; PRAGMA temp_store = MEMORY;");
        return connection;
    }

    /// <summary>Executa um conjunto de alterações numa única transação: ou grava tudo, ou nada.</summary>
    public T Write<T>(Func<SqliteConnection, T> work)
    {
        using var connection = Open();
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
            connection.Execute("ROLLBACK;");
            throw;
        }
    }

    public void Write(Action<SqliteConnection> work) => Write(connection =>
    {
        work(connection);
        return 0;
    });

    public T Read<T>(Func<SqliteConnection, T> work)
    {
        using var connection = Open();
        return work(connection);
    }

    public int Migrate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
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
        var pending = LoadMigrations().Where(m => m.Version > current).OrderBy(m => m.Version).ToList();
        if (pending.Count == 0)
        {
            return current;
        }

        if (!isNew && current > 0)
        {
            var backup = Backup($"antes-da-versao-{pending[^1].Version}");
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
        var folder = Path.Combine(Path.GetDirectoryName(FilePath)!, "copias");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(FilePath)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{label}.db");

        using (var source = Open())
        {
            source.Execute("VACUUM INTO $path", ("$path", target));
        }

        foreach (var old in new DirectoryInfo(folder).GetFiles("*.db").OrderByDescending(f => f.LastWriteTimeUtc).Skip(BackupsToKeep))
        {
            try
            {
                old.Delete();
            }
            catch (IOException error)
            {
                _log.LogWarning(error, "Não foi possível apagar a cópia antiga {Path}", old.FullName);
            }
        }

        return target;
    }

    /// <summary>Fecha as conexões guardadas. O SQLite junta o diário ao arquivo principal e solta os dois.</summary>
    public void Dispose()
    {
        using var connection = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(connection);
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
