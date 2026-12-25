using KaraokePro.Core.Data;

namespace KaraokePro.Core.Tests;

/// <summary>Pasta temporária apagada ao fim do teste.</summary>
public sealed class TempFolder : IDisposable
{
    private readonly List<Database> _databases = [];

    public string Path { get; } = Directory.CreateTempSubdirectory("karaokepro-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public Database CreateDatabase()
    {
        var database = new Database(File("karaokepro.db"));
        _databases.Add(database);
        database.Migrate();
        return database;
    }

    public void Dispose()
    {
        _databases.ForEach(d => d.Dispose());
        Directory.Delete(Path, recursive: true);
    }
}
