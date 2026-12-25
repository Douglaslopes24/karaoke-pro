using System.Security.Cryptography;
using System.Text;

namespace KaraokePro.Desktop;

/// <summary>
/// Garante um servidor por pasta de dados e leva recados entre execuções: "mostre o painel" e
/// "encerre".
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private readonly EventWaitHandle _quit;
    private readonly List<RegisteredWaitHandle> _waits = [];

    public SingleInstance(string dataDirectory)
    {
        var folder = Path.GetFullPath(dataDirectory).ToUpperInvariant();
        var key = @"Local\KaraokePro-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..16];
        _mutex = new Mutex(initiallyOwned: true, key, out var created);
        IsFirst = created;
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, key + "-mostrar");
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, key + "-encerrar");
    }

    public bool IsFirst { get; }

    public void AskToShow() => _show.Set();

    public bool AskToQuit(TimeSpan timeout)
    {
        _quit.Set();
        try
        {
            if (!_mutex.WaitOne(timeout))
            {
                return false;
            }
        }
        catch (AbandonedMutexException)
        {
            // A outra execução terminou sem liberar: dá no mesmo.
        }

        _mutex.ReleaseMutex();
        return true;
    }

    /// <summary>Os recados chegam em threads do sistema; quem ouve leva para a thread das janelas.</summary>
    public void Listen(Action show, Action quit)
    {
        _waits.Add(ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false));
        _waits.Add(ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => quit(), null, Timeout.Infinite, executeOnlyOnce: false));
    }

    public void Dispose()
    {
        foreach (var wait in _waits)
        {
            wait.Unregister(null);
        }

        if (IsFirst)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
        _show.Dispose();
        _quit.Dispose();
    }
}
