using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using KaraokePro.Core.Data;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace KaraokePro.Core.Settings;

/// <summary>Uma seção de configuração: um registro com valores padrão e o nome com que é gravado.</summary>
public interface ISettingsSection<TSelf>
    where TSelf : ISettingsSection<TSelf>, new()
{
    static abstract string SectionName { get; }

    /// <summary>
    /// A mudança vale na hora e vai para o disco em seguida. É para o que se regula de ouvido: com o disco cheio,
    /// ou preso por outro programa, ainda dá para baixar o volume. Nas outras, só vale o que foi gravado.
    /// </summary>
    static virtual bool AppliesAtOnce => false;

    /// <summary>Devolve uma cópia com os valores trazidos para dentro dos limites aceitos.</summary>
    TSelf Normalize();
}

/// <summary>Configurações do servidor, gravadas em JSON no banco, uma linha por seção.</summary>
public sealed class SettingsStore(Database database, ILogger? log = null) : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Quem arrasta um volume manda uma dúzia de valores por segundo, e o disco só precisa do último.</summary>
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan SaveAgain = TimeSpan.FromSeconds(10);

    private readonly ILogger _log = log ?? NullLogger.Instance;
    private readonly ConcurrentDictionary<string, object> _cache = new();
    private readonly Lock _diskLock = new();
    private bool _isLate;

    // Quem está com esta trava nunca espera o disco. Ela guarda os dois campos abaixo.
    private readonly Lock _memoryLock = new();
    private readonly HashSet<string> _unsaved = [];
    private bool _isSaveDue;

    /// <summary>Avisa que uma seção mudou, com o nome dela.</summary>
    public event Action<string>? Changed;

    public T Get<T>()
        where T : class, ISettingsSection<T>, new()
        => (T)_cache.GetOrAdd(T.SectionName, static (section, db) => Load<T>(db, section), database);

    public T Update<T>(Func<T, T> change)
        where T : class, ISettingsSection<T>, new()
    {
        T updated;
        lock (T.AppliesAtOnce ? _memoryLock : _diskLock)
        {
            var current = Get<T>();
            updated = change(current).Normalize();
            if (updated.Equals(current))
            {
                return current;
            }

            if (T.AppliesAtOnce)
            {
                _unsaved.Add(T.SectionName);
                SaveIn(SaveDelay);
            }
            else
            {
                database.Write(c => Save(c, T.SectionName, updated));
            }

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

    /// <summary>Grava o que já vale e ainda não está no disco.</summary>
    public void SaveRest()
    {
        lock (_diskLock)
        {
            (string Section, object Value)[] rest;
            lock (_memoryLock)
            {
                _isSaveDue = false;
                rest = [.. _unsaved.Select(section => (section, _cache[section]))];
            }

            if (rest.Length == 0)
            {
                return;
            }

            try
            {
                database.Write(c =>
                {
                    foreach (var (section, value) in rest)
                    {
                        Save(c, section, value);
                    }
                });
                _isLate = false;
            }
            catch (SqliteException error)
            {
                if (!_isLate)
                {
                    _isLate = true;
                    _log.LogWarning(error, "Os ajustes do som valem, mas ainda não foram gravados. {Reason}", DatabaseTrouble.Explain(error));
                }

                lock (_memoryLock)
                {
                    SaveIn(SaveAgain);
                }

                return;
            }

            lock (_memoryLock)
            {
                // O que mudou durante a gravação tem outra a caminho.
                _unsaved.ExceptWith(rest.Where(r => ReferenceEquals(r.Value, _cache[r.Section])).Select(r => r.Section));
            }
        }
    }

    public void Dispose()
    {
        SaveRest();
        lock (_memoryLock)
        {
            // Depois daqui o banco fecha: uma gravação ainda marcada não pode abri-lo de novo.
            _unsaved.Clear();
        }
    }

    private void SaveIn(TimeSpan delay)
    {
        if (!_isSaveDue)
        {
            _isSaveDue = true;
            _ = Task.Delay(delay).ContinueWith(_ => SaveRest(), TaskScheduler.Default);
        }
    }

    private static void Save(SqliteConnection connection, string section, object value) => connection.Execute(
        """
        INSERT INTO settings (section, value, updated_at) VALUES ($s, $v, $t)
        ON CONFLICT (section) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at
        """,
        ("$s", section), ("$v", JsonSerializer.Serialize(value, Json)), ("$t", DateTimeOffset.UtcNow));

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
