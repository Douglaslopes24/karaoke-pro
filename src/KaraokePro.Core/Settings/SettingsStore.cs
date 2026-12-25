using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using KaraokePro.Core.Data;

namespace KaraokePro.Core.Settings;

/// <summary>Uma seção de configuração: um registro com valores padrão e o nome com que é gravado.</summary>
public interface ISettingsSection<TSelf>
    where TSelf : ISettingsSection<TSelf>, new()
{
    static abstract string SectionName { get; }

    /// <summary>Devolve uma cópia com os valores trazidos para dentro dos limites aceitos.</summary>
    TSelf Normalize();
}

/// <summary>Configurações do servidor, gravadas em JSON no banco, uma linha por seção.</summary>
public sealed class SettingsStore(Database database)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly ConcurrentDictionary<string, object> _cache = new();
    private readonly Lock _writeLock = new();

    /// <summary>Avisa que uma seção mudou, com o nome dela.</summary>
    public event Action<string>? Changed;

    public T Get<T>()
        where T : class, ISettingsSection<T>, new()
        => (T)_cache.GetOrAdd(T.SectionName, static (section, db) => Load<T>(db, section), database);

    public T Update<T>(Func<T, T> change)
        where T : class, ISettingsSection<T>, new()
    {
        T updated;
        lock (_writeLock)
        {
            var current = Get<T>();
            updated = change(current).Normalize();
            if (updated.Equals(current))
            {
                return current;
            }

            var json = JsonSerializer.Serialize(updated, Json);
            database.Write(c => c.Execute(
                """
                INSERT INTO settings (section, value, updated_at) VALUES ($s, $v, $t)
                ON CONFLICT (section) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at
                """,
                ("$s", T.SectionName), ("$v", json), ("$t", DateTimeOffset.UtcNow)));
            _cache[T.SectionName] = updated;
        }

        Changed?.Invoke(T.SectionName);
        return updated;
    }

    /// <summary>Muda só os campos presentes em <paramref name="change"/>; os desconhecidos são ignorados.</summary>
    /// <param name="complete">Preenche o que depende dos campos novos.</param>
    /// <exception cref="JsonException">Um campo veio com o tipo errado.</exception>
    public T Merge<T>(JsonObject change, Func<T, T>? complete = null)
        where T : class, ISettingsSection<T>, new()
        => Update<T>(current =>
        {
            var merged = JsonSerializer.SerializeToNode(current, Json)!.AsObject();
            foreach (var (name, value) in change.Where(field => merged.ContainsKey(field.Key)))
            {
                merged[name] = value?.DeepClone();
            }

            var updated = merged.Deserialize<T>(Json)!;
            return complete is null ? updated : complete(updated);
        });

    private static T Load<T>(Database database, string section)
        where T : class, ISettingsSection<T>, new()
    {
        var json = database.Read(c => c.Scalar<string>("SELECT value FROM settings WHERE section = $s", ("$s", section)));
        if (json is null)
        {
            return new T().Normalize();
        }

        try
        {
            return (JsonSerializer.Deserialize<T>(json, Json) ?? new T()).Normalize();
        }
        catch (JsonException)
        {
            // Um valor corrompido não pode impedir o servidor de abrir: volta ao padrão.
            return new T().Normalize();
        }
    }
}
