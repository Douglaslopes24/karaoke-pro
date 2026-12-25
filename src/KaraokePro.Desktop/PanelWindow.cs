using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace KaraokePro.Desktop;

/// <summary>Painel de administração. Fechar a janela não encerra o karaokê: ele segue na bandeja.</summary>
internal sealed class PanelWindow : BrowserWindow
{
    public PanelWindow(Task<CoreWebView2Environment> environment, Func<string> createUrl, ILogger log)
        : base(environment, createUrl, log)
    {
        Text = "Karaokê Pro";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1280, 820);
        MinimumSize = new Size(760, 560);
    }

    public void BringForward()
    {
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Show();
        Activate();
    }
}
