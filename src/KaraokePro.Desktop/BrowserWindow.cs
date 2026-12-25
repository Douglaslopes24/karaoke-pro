using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace KaraokePro.Desktop;

/// <summary>
/// Janela que mostra uma tela do servidor pelo WebView2. Se o navegador interno cair, ela se
/// recompõe sozinha com um endereço novo, sem interromper o servidor nem a música.
/// </summary>
internal abstract class BrowserWindow : Form
{
    private readonly Task<CoreWebView2Environment> _environment;
    private readonly Func<string> _createUrl;
    private readonly ILogger _log;
    private WebView2? _view;
    private int _failures;

    protected BrowserWindow(Task<CoreWebView2Environment> environment, Func<string> createUrl, ILogger log)
    {
        _environment = environment;
        _createUrl = createUrl;
        _log = log;
        AutoScaleMode = AutoScaleMode.Dpi;
        Icon = DesktopApp.AppIcon;
        BackColor = Color.FromArgb(12, 15, 17);
        ForeColor = Color.White;
    }

    /// <summary>O WebView2 não está instalado ou não abriu.</summary>
    public event Action<Exception>? Unavailable;

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        await OpenAsync();
    }

    protected virtual void Configure(CoreWebView2Settings settings)
    {
    }

    protected virtual void OnBrowserKey(KeyEventArgs e)
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _view?.Dispose();
            _view = null;
        }

        base.Dispose(disposing);
    }

    private async Task OpenAsync()
    {
        var view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
        _view = view;
        try
        {
            Controls.Add(view);
            view.KeyDown += (_, e) => OnBrowserKey(e);
            await view.EnsureCoreWebView2Async(await _environment);
        }
        catch (Exception error) when (!IsDisposed)
        {
            _log.LogError(error, "O navegador interno (WebView2) não abriu");
            Controls.Remove(view);
            view.Dispose();
            _view = null;
            Unavailable?.Invoke(error);
            return;
        }
        catch (Exception)
        {
            // A janela foi fechada enquanto o navegador abria.
            return;
        }

        var core = view.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        Configure(core.Settings);

        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            WindowsIntegration.OpenInBrowser(e.Uri);
        };
        core.NavigationStarting += (_, e) =>
        {
            // Esta janela só mostra o próprio servidor; o resto vai para o navegador da pessoa.
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var target) && target.Scheme is "http" or "https" && !target.IsLoopback)
            {
                e.Cancel = true;
                WindowsIntegration.OpenInBrowser(e.Uri);
            }
        };
        core.ProcessFailed += (_, e) => BeginInvoke(() => _ = RecoverAsync(view, e.ProcessFailedKind));
        core.Navigate(_createUrl());
    }

    private async Task RecoverAsync(WebView2 view, CoreWebView2ProcessFailedKind kind)
    {
        if (IsDisposed || _view != view || kind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive))
        {
            // Processos auxiliares (vídeo, rede) o próprio WebView2 repõe.
            return;
        }

        _log.LogWarning("O navegador interno de {Window} falhou ({Kind}); abrindo de novo", Text, kind);
        Controls.Remove(view);
        view.Dispose();
        _view = null;
        _failures = Math.Min(_failures + 1, 6);
        await Task.Delay(TimeSpan.FromMilliseconds(400 * _failures));
        if (!IsDisposed)
        {
            await OpenAsync();
        }
    }
}
