using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace KaraokePro.Server.Diagnostics;

public sealed record LogEntry(DateTimeOffset At, string Level, string Source, string Message);

/// <summary>
/// Registro em arquivo, um por dia, mantendo os últimos 14. A escrita acontece numa thread
/// própria: quem registra um erro no meio da música não espera pelo disco.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private const int FilesToKeep = 14;
    private const int RecentEntries = 300;
    private const long MaxFileBytes = 20 * 1024 * 1024;

    private readonly string _folder;
    private readonly LogLevel _minimum;
    private readonly BlockingCollection<LogEntry> _queue = new(4096);
    private readonly Thread _writer;
    private readonly Queue<LogEntry> _recent = new();
    private readonly Lock _recentLock = new();

    public FileLoggerProvider(string folder, LogLevel minimum = LogLevel.Information)
    {
        _folder = folder;
        _minimum = minimum;
        Directory.CreateDirectory(folder);
        // Sem prioridade baixa: num PC ocupado, as últimas linhas nunca chegariam ao disco ao encerrar.
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "registro" };
        _writer.Start();
    }

    /// <summary>Avisos e erros recentes, para o painel mostrar sem abrir arquivo.</summary>
    public IReadOnlyList<LogEntry> Recent()
    {
        lock (_recentLock)
        {
            return [.. _recent.Reverse()];
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName[(categoryName.LastIndexOf('.') + 1)..], IsFramework(categoryName));

    public void Dispose()
    {
        if (!_queue.IsAddingCompleted)
        {
            _queue.CompleteAdding();
            _writer.Join(TimeSpan.FromSeconds(8));
        }
    }

    private static bool IsFramework(string category) => category.StartsWith("Microsoft.", StringComparison.Ordinal) || category.StartsWith("System.", StringComparison.Ordinal);

    private void Add(LogLevel level, string source, string message)
    {
        var entry = new LogEntry(DateTimeOffset.Now, Label(level), source, message);
        if (level >= LogLevel.Warning)
        {
            lock (_recentLock)
            {
                _recent.Enqueue(entry);
                while (_recent.Count > RecentEntries)
                {
                    _recent.Dequeue();
                }
            }
        }

        try
        {
            // Fila cheia significa disco parado. Perder uma linha é melhor do que travar.
            _queue.TryAdd(entry);
        }
        catch (InvalidOperationException)
        {
            // O registro já foi encerrado.
        }
    }

    private void WriteLoop()
    {
        StreamWriter? writer = null;
        var currentDay = "";
        try
        {
            foreach (var entry in _queue.GetConsumingEnumerable())
            {
                try
                {
                    var day = entry.At.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                    if (writer is null || day != currentDay)
                    {
                        Close(ref writer);
                        currentDay = day;
                        writer = new StreamWriter(Path.Combine(_folder, $"karaokepro-{day}.log"), append: true, Encoding.UTF8);
                        RemoveOld();
                    }

                    if (writer.BaseStream.Length < MaxFileBytes)
                    {
                        writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{entry.At:HH:mm:ss.fff} {entry.Level,-5} {entry.Source}: {entry.Message}"));
                    }

                    if (_queue.Count == 0)
                    {
                        writer.Flush();
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Close(ref writer);
                }
            }
        }
        finally
        {
            Close(ref writer);
        }
    }

    /// <summary>Solta o arquivo mesmo que o disco cheio não aceite o que faltava gravar.</summary>
    private static void Close(ref StreamWriter? writer)
    {
        try
        {
            writer?.Dispose();
        }
        catch (IOException)
        {
        }

        writer = null;
    }

    private void RemoveOld()
    {
        foreach (var old in new DirectoryInfo(_folder).GetFiles("karaokepro-*.log").OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(FilesToKeep))
        {
            old.Delete();
        }
    }

    private static string Label(LogLevel level) => level switch
    {
        LogLevel.Critical => "GRAVE",
        LogLevel.Error => "ERRO",
        LogLevel.Warning => "AVISO",
        _ => "INFO",
    };

    private sealed class Logger(FileLoggerProvider provider, string source, bool isFramework) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= (isFramework ? LogLevel.Warning : provider._minimum);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            provider.Add(logLevel, source, exception is null ? message : $"{message} | {Describe(exception)}");
        }

        /// <summary>O erro e o que o causou: o motivo de verdade costuma ser o de dentro.</summary>
        private static string Describe(Exception error)
        {
            var text = $"{error.GetType().Name}: {error.Message}{Environment.NewLine}{error.StackTrace}";
            return error.InnerException is { } cause ? $"{text}{Environment.NewLine}Causa: {Describe(cause)}" : text;
        }
    }
}
