using KaraokePro.Core.Data;
using KaraokePro.Core.Settings;
using KaraokePro.Server;
using KaraokePro.Server.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace KaraokePro.Desktop;

/// <summary>
/// Hospeda o servidor no mesmo processo e cuida do que é do Windows: ícone na bandeja, janela do
/// painel, televisão no segundo monitor, energia e início automático. Tudo aqui roda na thread
/// das janelas; o servidor tem as threads dele.
/// </summary>
internal sealed class DesktopApp : ApplicationContext, IDesktopShell
{
    private const string BrowserArguments =
        "--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling " +
        "--disable-renderer-backgrounding --disable-backgrounding-occluded-windows";

    private readonly KaraokeServerOptions _options;
    private readonly bool _openPanel;
    private readonly bool _openTv;
    private readonly WindowsFormsSynchronizationContext _ui = new();
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _tvItem;
    private readonly System.Windows.Forms.Timer _screensChanged = new() { Interval = 900 };
    private KaraokeServer? _server;
    private SettingsStore? _settings;
    private ILogger _log = NullLogger.Instance;
    private Lazy<Task<CoreWebView2Environment>> _browser;
    private PanelWindow? _panel;
    private TvWindow? _tv;
    private bool _tvClosedByUser;
    private bool _explainedTray;
    private bool _quitting;
    private string? _problem;
    private volatile ShellState _state = new(true, false, null, [], false, null);

    public DesktopApp(KaraokeServerOptions options, SingleInstance instance, bool openPanel, bool openTv)
    {
        SynchronizationContext.SetSynchronizationContext(_ui);
        _openPanel = openPanel;
        _openTv = openTv;
        _options = options with { ConfigureServices = services => services.AddSingleton<IDesktopShell>(this) };
        _browser = NewBrowser();

        Application.ThreadException += (_, e) => _log.LogError(e.Exception, "Falha numa janela");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => _log.LogCritical(e.ExceptionObject as Exception, "Falha grave");
        TaskScheduler.UnobservedTaskException += (_, e) => _log.LogError(e.Exception, "Falha em segundo plano");

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Abrir o painel", null, (_, _) => ShowPanel()) { Font = new Font(menu.Font, FontStyle.Bold) });
        _tvItem = new ToolStripMenuItem("Tela da televisão", null, (_, _) => SetTvOpen(_tv is null));
        menu.Items.Add(_tvItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Encerrar o karaokê", null, (_, _) => Quit()));
        _tray = new NotifyIcon { Icon = AppIcon, Text = "Karaokê Pro: iniciando", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => ShowPanel();

        // O Windows avisa várias vezes seguidas quando um cabo HDMI entra ou sai.
        _screensChanged.Tick += (_, _) =>
        {
            _screensChanged.Stop();
            PlaceTv();
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        instance.Listen(show: () => Post(ShowPanel), quit: () => Post(Quit));
        _ = StartServerAsync();
    }

    public event Action? StateChanged;

    public static Icon AppIcon { get; } = new(typeof(DesktopApp).Assembly.GetManifestResourceStream("karaokepro.ico")!);

    public int ExitCode { get; private set; }

    public ShellState State => _state;

    /// <summary>Chamado pelo painel (threads do servidor) e pelo menu da bandeja.</summary>
    public void SetTvOpen(bool open) => Post(() =>
    {
        _tvClosedByUser = !open;
        if (open)
        {
            PlaceTv(force: true);
        }
        else
        {
            _tv?.Close();
        }
    });

    public void SetStartWithWindows(bool enabled)
    {
        WindowsIntegration.StartsWithWindows = enabled;
        Post(PublishState);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _screensChanged.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _tv?.Dispose();
            _panel?.Dispose();
            _ui.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task StartServerAsync()
    {
        try
        {
            _server = await Task.Run(() => KaraokeServer.StartAsync(_options));
        }
        catch (Exception error)
        {
            MessageBox.Show(
                $"O servidor de karaokê não conseguiu abrir.\n\n{DatabaseTrouble.Explain(error) ?? error.Message}\n\nO registro completo está em:\n{Path.Combine(_options.DataDirectory, "registros")}",
                "Karaokê Pro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitCode = 1;
            ExitThread();
            return;
        }

        _log = _server.Services.GetRequiredService<ILoggerFactory>().CreateLogger<DesktopApp>();
        _settings = _server.Services.GetRequiredService<SettingsStore>();
        _settings.Changed += section =>
        {
            if (section == DesktopSettings.SectionName)
            {
                Post(() => PlaceTv());
            }
        };

        _tray.Text = $"Karaokê Pro em {_server.Addresses.PrimaryUrl.Replace("http://", "", StringComparison.Ordinal)}";
        if (_openPanel)
        {
            ShowPanel();
        }

        PlaceTv(force: _openTv);
    }

    private void ShowPanel()
    {
        if (_server is null || _quitting)
        {
            return;
        }

        if (_panel is null)
        {
            // Se a televisão ficou no monitor principal e há outro, o painel não vai para baixo dela.
            var free = _tv is { ForcedOnPrimary: true } ? Screen.AllScreens.FirstOrDefault(s => !s.Primary) : null;
            _panel = new PanelWindow(_browser.Value, _server.CreatePanelUrl, free ?? Screen.PrimaryScreen!, _log);
            _panel.Unavailable += error => OnBrowserUnavailable(error, _panel, _server.CreatePanelUrl());
            _panel.FormClosed += (_, _) =>
            {
                _panel = null;
                ExplainTray();
            };
        }

        _panel.BringForward();
    }

    /// <summary>Abre, move ou fecha a televisão conforme os monitores ligados agora.</summary>
    private void PlaceTv(bool force = false)
    {
        if (_server is null || _settings is null || _quitting)
        {
            return;
        }

        var settings = _settings.Get<DesktopSettings>();
        var target = ChooseScreen(settings, force || _tv is not null && _tv.ForcedOnPrimary);
        var wanted = force || _tv is not null || (settings.OpenTvAutomatically && !_tvClosedByUser);
        if (target is null || !wanted)
        {
            // O monitor da televisão foi desligado: fecha e volta sozinha quando ele voltar.
            _tv?.Close();
        }
        else
        {
            if (_tv is null)
            {
                _tv = new TvWindow(_browser.Value, _server.CreateTvUrl, _log);
                _tv.Unavailable += error => OnBrowserUnavailable(error, _tv, null);
                _tv.FormClosed += (_, e) =>
                {
                    _tvClosedByUser |= e.CloseReason == CloseReason.UserClosing && Screen.AllScreens.Length > 1;
                    _tv = null;
                    PublishState();
                };
            }

            _tv.ForcedOnPrimary = target.Primary;
            _tv.PlaceOn(target);
            _tv.Show();
            if (target.Primary)
            {
                _tv.Activate();
            }
        }

        PublishState();
    }

    private static Screen? ChooseScreen(DesktopSettings settings, bool acceptPrimary)
    {
        var screens = Screen.AllScreens;
        return screens.FirstOrDefault(s => s.DeviceName == settings.TvScreen && (acceptPrimary || !s.Primary || screens.Length == 1 && acceptPrimary))
            ?? screens.FirstOrDefault(s => !s.Primary)
            ?? (acceptPrimary ? Screen.PrimaryScreen : null);
    }

    private void PublishState()
    {
        var screens = Screen.AllScreens
            .Select((s, i) => new ShellScreen(s.DeviceName, $"Monitor {i + 1}", s.Bounds.Width, s.Bounds.Height, s.Primary))
            .ToArray();
        var tvScreen = _tv is null ? null : Screen.FromControl(_tv).DeviceName;
        _state = new ShellState(true, _tv is not null, tvScreen, screens, WindowsIntegration.StartsWithWindows, _problem);
        _tvItem.Checked = _tv is not null;
        WindowsIntegration.KeepAwake(_tv is not null && _settings?.Get<DesktopSettings>().KeepAwake == true);
        StateChanged?.Invoke();
    }

    private void OnBrowserUnavailable(Exception error, Form window, string? fallbackUrl)
    {
        _problem = error is WebView2RuntimeNotFoundException
            ? "O componente Microsoft Edge WebView2 não está instalado. Rode o instalador do Karaokê Pro de novo para incluí-lo."
            : $"O navegador interno não abriu: {error.Message}";
        // Tenta do zero na próxima vez que uma janela for aberta.
        _browser = NewBrowser();
        window.Close();
        if (fallbackUrl is not null)
        {
            WindowsIntegration.OpenInBrowser(fallbackUrl);
        }

        PublishState();
    }

    private Lazy<Task<CoreWebView2Environment>> NewBrowser() => new(() => CoreWebView2Environment.CreateAsync(
        null, Path.Combine(_options.DataDirectory, "navegador"), new CoreWebView2EnvironmentOptions(BrowserArguments, "pt-BR")));

    private void ExplainTray()
    {
        if (!_explainedTray && !_quitting)
        {
            _explainedTray = true;
            _tray.ShowBalloonTip(5000, "O karaokê continua rodando", "O ícone ao lado do relógio abre o painel ou encerra.", ToolTipIcon.Info);
        }
    }

    private async void Quit()
    {
        if (_quitting)
        {
            return;
        }

        _quitting = true;
        _tray.Visible = false;
        _tv?.Close();
        _panel?.Close();
        if (_server is not null)
        {
            var server = _server;
            await Task.Run(async () => await server.DisposeAsync());
        }

        ExitThread();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Post(() =>
    {
        _screensChanged.Stop();
        _screensChanged.Start();
    });

    private void Post(Action action) => _ui.Post(static state => ((Action)state!)(), action);
}
