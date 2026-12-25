using KaraokePro.Core.Data;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Core.Tests;

/// <summary>Pasta temporária apagada ao fim do teste.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("karaokepro-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public Database CreateDatabase()
    {
        var database = new Database(File("karaokepro.db"));
        database.Migrate();
        return database;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // O Windows às vezes segura o arquivo por mais um instante; o sistema limpa depois.
        }
    }
}
