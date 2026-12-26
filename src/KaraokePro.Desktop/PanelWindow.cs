using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace KaraokePro.Desktop;

/// <summary>Painel de administração. Fechar a janela não encerra o karaokê: ele segue na bandeja.</summary>
internal sealed class PanelWindow : BrowserWindow
{
    /// <summary>Espaço para o painel, medido numa tela sem ampliação.</summary>
    private static readonly Size Comfortable = new(1280, 820);
    private static readonly Size Smallest = new(760, 560);

    public PanelWindow(Task<CoreWebView2Environment> environment, Func<string> createUrl, Screen screen, ILogger log)
        : base(environment, createUrl, log)
    {
        Text = "Karaokê Pro";
        // Nascendo neste monitor, a janela já vem com a escala dele.
        StartPosition = FormStartPosition.Manual;
        Location = screen.WorkingArea.Location;
    }

    public void BringForward()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
        {
            WindowsIntegration.Restore(Handle);
        }

        Activate();
    }

    protected override void OnLoad(EventArgs e)
    {
        Place(Screen.FromControl(this).WorkingArea);
        base.OnLoad(e);
    }

    /// <summary>
    /// No meio do monitor, ou no monitor inteiro quando não cabe: num notebook pequeno, os botões do pé da página
    /// ficariam atrás da barra de tarefas.
    /// </summary>
    private void Place(Rectangle area)
    {
        var smallest = LogicalToDeviceUnits(Smallest);
        MinimumSize = new Size(Math.Min(smallest.Width, area.Width), Math.Min(smallest.Height, area.Height));
        var wanted = SizeFromClientSize(LogicalToDeviceUnits(Comfortable));
        var size = new Size(Math.Min(wanted.Width, area.Width), Math.Min(wanted.Height, area.Height));
        Bounds = new Rectangle(new Point(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2), size);
        if (size != wanted)
        {
            WindowState = FormWindowState.Maximized;
        }
    }
}
