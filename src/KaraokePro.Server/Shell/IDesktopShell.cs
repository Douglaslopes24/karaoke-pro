namespace KaraokePro.Server.Shell;

public sealed record ShellScreen(string Id, string Label, int Width, int Height, bool IsPrimary);

/// <param name="Available">Falso quando o servidor roda sem janelas; o painel esconde estes controles.</param>
/// <param name="TvScreen">Monitor em que a televisão está aberta.</param>
/// <param name="Problem">O que impede a janela da televisão de abrir, pronto para mostrar.</param>
public sealed record ShellState(bool Available, bool TvOpen, string? TvScreen, IReadOnlyList<ShellScreen> Screens, bool StartWithWindows, string? Problem);

/// <summary>O que a casca do Windows oferece ao painel: janela da televisão, monitores e início automático.</summary>
public interface IDesktopShell
{
    ShellState State { get; }

    event Action? StateChanged;

    void SetTvOpen(bool open);

    void SetStartWithWindows(bool enabled);
}

/// <summary>Servidor sem janelas (console, testes).</summary>
public sealed class NoDesktopShell : IDesktopShell
{
    public ShellState State { get; } = new(false, false, null, [], false, null);

    public event Action? StateChanged
    {
        add { }
        remove { }
    }

    public void SetTvOpen(bool open)
    {
    }

    public void SetStartWithWindows(bool enabled)
    {
    }
}
