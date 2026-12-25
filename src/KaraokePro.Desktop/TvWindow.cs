using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace KaraokePro.Desktop;

/// <summary>Televisão: ocupa o monitor inteiro, sem bordas nem barra de tarefas, e não rouba o foco.</summary>
internal sealed class TvWindow : BrowserWindow
{
    private Rectangle _area;

    /// <summary>Aberta de propósito no monitor principal: continua valendo quando os monitores mudam.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ForcedOnPrimary { get; set; }

    public TvWindow(Task<CoreWebView2Environment> environment, Func<string> createUrl, ILogger log)
        : base(environment, createUrl, log)
    {
        Text = "Karaokê Pro: televisão";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.Black;
        ShowInTaskbar = false;
        TopMost = true;
    }

    protected override bool ShowWithoutActivation => true;

    public void PlaceOn(Screen screen)
    {
        if (_area != screen.Bounds || Bounds != screen.Bounds)
        {
            _area = screen.Bounds;
            Bounds = screen.Bounds;
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        // Ao passar para um monitor com outra escala, o Windows redimensiona a janela sozinho.
        BeginInvoke(() => Bounds = _area);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = _area;
    }

    protected override void Configure(CoreWebView2Settings settings)
    {
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
    }

    protected override void OnBrowserKey(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            Close();
        }
    }
}
