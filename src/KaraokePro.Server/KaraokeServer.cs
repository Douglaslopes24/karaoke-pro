using System.Runtime;
using System.Text.Json;
using KaraokePro.Audio.Capture;
using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Core.Competitions;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Library;
using KaraokePro.Core.Library.Import;
using KaraokePro.Core.Media;
using KaraokePro.Core.People;
using KaraokePro.Core.Performances;
using KaraokePro.Core.Queue;
using KaraokePro.Core.Settings;
using KaraokePro.Core.Time;
using KaraokePro.Server.Api;
using KaraokePro.Server.Diagnostics;
using KaraokePro.Server.Discovery;
using KaraokePro.Server.Library;
using KaraokePro.Server.Microphones;
using KaraokePro.Server.Performances;
using KaraokePro.Server.Realtime;
using KaraokePro.Server.Security;
using KaraokePro.Server.Shell;
using KaraokePro.Server.Stage;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace KaraokePro.Server;

/// <summary>
/// O servidor de karaokê, pronto para ser hospedado: pela casca do Windows, pelo executável de
/// console ou pelos testes.
/// </summary>
public sealed class KaraokeServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly FileLoggerProvider _fileLog;

    private KaraokeServer(WebApplication app, FileLoggerProvider fileLog)
    {
        _app = app;
        _fileLog = fileLog;
    }

    public IServiceProvider Services => _app.Services;

    public ServerAddresses Addresses => Services.GetRequiredService<ServerAddresses>();

    /// <summary>Endereço usado pelas janelas deste PC.</summary>
    public string LocalUrl => $"http://127.0.0.1:{Addresses.HttpPort}";

    public static async Task<KaraokeServer> StartAsync(KaraokeServerOptions options, CancellationToken cancellation = default)
    {
        // O som não espera: as limpezas de memória que param tudo ficam para quando não houver outro jeito.
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

        Directory.CreateDirectory(options.DataDirectory);
        var fileLog = new FileLoggerProvider(Path.Combine(options.DataDirectory, "registros"));
        using var startupLogs = LoggerFactory.Create(l => l.Services.AddSingleton<ILoggerProvider>(fileLog));
        var database = new Database(Path.Combine(options.DataDirectory, "karaokepro.db"), startupLogs.CreateLogger<Database>());
        WebApplication? app = null;
        try
        {
            // O banco abre antes de tudo: as portas e os serviços dependem das configurações.
            database.Migrate();
            app = Build(options, database, fileLog);
            var services = app.Services;
            services.GetRequiredService<ServerTopics>();
            services.GetRequiredService<CatalogTopics>();
            services.GetRequiredService<StageTopics>();
            services.GetRequiredService<MicrophoneService>();
            services.GetRequiredService<PerformanceJudge>();
            await app.StartAsync(cancellation);

            var log = services.GetRequiredService<ILogger<KaraokeServer>>();
            var addresses = services.GetRequiredService<ServerAddresses>();
            log.LogInformation("Karaokê Pro {Version} no ar em {Url}", services.GetRequiredService<ServerIdentity>().Version, addresses.PrimaryUrl);
            var wanted = services.GetRequiredService<SettingsStore>().Get<ServerSettings>().HttpPort;
            if (options.HttpPort is null && addresses.HttpPort != wanted)
            {
                log.LogWarning("A porta {Wanted} está ocupada por outro programa; usando a {Port}", wanted, addresses.HttpPort);
            }

            return new KaraokeServer(app, fileLog);
        }
        catch (Exception error)
        {
            // Quem abriu o programa vê só uma frase. A causa inteira fica no registro, e nada fica aberto.
            startupLogs.CreateLogger<KaraokeServer>().LogCritical(error, "O servidor não conseguiu abrir");
            if (app is not null)
            {
                await app.DisposeAsync();
            }

            database.Dispose();
            fileLog.Dispose();
            throw;
        }
    }

    private static WebApplication Build(KaraokeServerOptions options, Database database, FileLoggerProvider fileLog)
    {
        var webRoot = options.WebRoot ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(fileLog);
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        if (options.LogToConsole)
        {
            builder.Logging.AddSimpleConsole(o =>
            {
                o.SingleLine = true;
                o.TimestampFormat = "HH:mm:ss ";
            });
        }

        var settings = new SettingsStore(database, fileLog.CreateLogger(nameof(SettingsStore)));
        var serverSettings = settings.Get<ServerSettings>();

        var addresses = new ServerAddresses(options.HostLabel, fileLog.CreateLogger(nameof(ServerAddresses)))
        {
            HttpPort = PortFinder.Choose(options.HttpPort ?? serverSettings.HttpPort, 8080, 8088, 5080),
        };
        if (options.EnableHttps && serverSettings.HttpsEnabled)
        {
            addresses.HttpsPort = PortFinder.Choose(options.HttpsPort ?? serverSettings.HttpsPort, 8443, 5443);
        }

        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel((context, kestrel) =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = 12 * 1024 * 1024;
            kestrel.ListenAnyIP(addresses.HttpPort, listen => listen.Protocols = HttpProtocols.Http1);
            if (addresses.HttpsPort is { } httpsPort)
            {
                var certificates = kestrel.ApplicationServices.GetRequiredService<LocalCertificates>();
                kestrel.ListenAnyIP(httpsPort, listen => listen.UseHttps(https => https.ServerCertificateSelector = (_, _) => certificates.Current()));
            }
        });

        ConfigureServices(builder.Services, options, database, settings, addresses, fileLog);
        options.ConfigureServices?.Invoke(builder.Services);

        var app = builder.Build();
        ConfigurePipeline(app, webRoot);
        return app;
    }

    /// <summary>Endereço de uma tela já autorizada para este PC. O bilhete vale uma vez, por dois minutos.</summary>
    public string CreateLocalUrl(string path, string deviceId, string name, DeviceKind kind, DeviceRole role)
    {
        var ticket = Services.GetRequiredService<PairingService>().CreateLocalTicket(deviceId, name, kind, role);
        return $"{LocalUrl}{path}?t={ticket}";
    }

    public string CreatePanelUrl() => CreateLocalUrl("/painel", "pc-painel", "Painel do PC", DeviceKind.Computer, DeviceRole.Admin);

    public string CreateTvUrl() => CreateLocalUrl("/tv", "pc-tv", "Televisão do PC", DeviceKind.Tv, DeviceRole.Display);

    /// <summary>Os endereços e o PIN, para quem roda o servidor sem janela.</summary>
    public string DescribeAccess() => $"""
        Controle:  {Addresses.PrimaryUrl}  ou  {Addresses.UrlFor(Addresses.LocalName)}
        PIN:       {Services.GetRequiredService<PairingService>().Pin}
        Painel:    {CreatePanelUrl()}
        Televisão: {CreateTvUrl()}
        Ctrl+C encerra.
        """;

    public Task WaitForShutdownAsync(CancellationToken cancellation = default) => _app.WaitForShutdownAsync(cancellation);

    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            await _app.StopAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Conexões presas não impedem o encerramento.
        }

        var (settings, database) = (Services.GetRequiredService<SettingsStore>(), Services.GetRequiredService<Database>());
        await _app.DisposeAsync();
        settings.Dispose();
        database.Dispose();
        // Por último, para registrar também o encerramento e soltar o arquivo.
        _fileLog.Dispose();
    }

    private static void ConfigureServices(IServiceCollection services, KaraokeServerOptions options, Database database, SettingsStore settings, ServerAddresses addresses, FileLoggerProvider fileLog)
    {
        services.AddSingleton(options);
        services.AddSingleton(database);
        services.AddSingleton(settings);
        services.AddSingleton(addresses);
        services.AddSingleton(fileLog);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IMonotonicClock>(SystemMonotonicClock.Instance);
        services.AddSingleton<ServerIdentity>();
        services.AddSingleton(new DataFolder(options.DataDirectory));
        services.AddSingleton<DeviceRepository>();
        services.AddSingleton<SongRepository>();
        services.AddSingleton<ParticipantRepository>();
        services.AddSingleton<QueueRepository>();
        services.AddSingleton<PlaylistRepository>();
        services.AddSingleton<PerformanceRepository>();
        services.AddSingleton<ScoreboardRepository>();
        services.AddSingleton<CompetitionRepository>();
        services.AddSingleton<CatalogTopics>();
        ConfigureMusic(services, options);
        services.AddSingleton<DeviceDirectory>();
        services.AddSingleton<PairingService>();
        services.AddSingleton<RealtimeHub>();
        services.AddSingleton<MdnsResponder>();
        services.AddSingleton<IDesktopShell, NoDesktopShell>();
        services.AddSingleton<ServerTopics>();
        services.AddHostedService(p => p.GetRequiredService<ServerTopics>());
        if (options.EnableDiscovery)
        {
            services.AddHostedService(p => p.GetRequiredService<MdnsResponder>());
        }

        services.AddSingleton(p => new LocalCertificates(
            Path.Combine(options.DataDirectory, "certificados"),
            addresses,
            p.GetRequiredService<TimeProvider>(),
            p.GetRequiredService<ILogger<LocalCertificates>>()));

        services.AddRouting();
        services.AddResponseCompression();
        services.ConfigureHttpJsonOptions(json =>
        {
            foreach (var converter in SettingsStore.Json.Converters)
            {
                json.SerializerOptions.Converters.Add(converter);
            }

            RequestBodies.Require(json.SerializerOptions);
        });
        // Um aparelho que caiu sem se despedir é percebido em até 25 segundos.
        services.Configure<WebSocketOptions>(sockets =>
        {
            sockets.KeepAliveInterval = TimeSpan.FromSeconds(10);
            sockets.KeepAliveTimeout = TimeSpan.FromSeconds(15);
        });
        services.Configure<HostOptions>(host =>
        {
            host.ShutdownTimeout = TimeSpan.FromSeconds(5);
            host.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
        });
    }

    private static void ConfigureMusic(IServiceCollection services, KaraokeServerOptions options)
    {
        var program = AppContext.BaseDirectory;
        services.AddSingleton(MediaTools.Locate(Path.Combine(program, "ffmpeg")));
        services.AddSingleton(new SoundFontStore(Path.Combine(options.DataDirectory, "instrumentos"), Path.Combine(program, "instrumentos")));
        services.AddSingleton<GuideVolume>();
        services.AddSingleton<CoverStore>();
        services.AddSingleton<SongReader>();
        services.AddSingleton<LibraryScanner>();
        services.AddSingleton<LibraryService>();
        services.AddHostedService(p => p.GetRequiredService<LibraryService>());
        services.AddSingleton<SongSounds>();
        services.AddSingleton<Screens>();
        services.AddSingleton<VideoStore>();
        services.AddSingleton<SongSheets>();
        services.AddSingleton<SongPreparer>();
        services.AddHostedService(p => p.GetRequiredService<SongPreparer>());

        services.AddSingleton<IAudioBackend>(p => OperatingSystem.IsWindows() && !options.SilentSound
            ? new CombinedBackend(
                new WasapiBackend(p.GetRequiredService<IMonotonicClock>(), p.GetRequiredService<ILogger<WasapiBackend>>()),
                new AsioBackend(p.GetRequiredService<IMonotonicClock>(), p.GetRequiredService<ILogger<AsioBackend>>()),
                AsioBackend.Owns)
            : SilentBackend(p.GetRequiredService<IMonotonicClock>()));
        services.AddSingleton<SongPlayer>();
        services.AddSingleton<MusicTone>();
        services.AddSingleton<EchoReference>();
        services.AddSingleton<VoiceBus>();
        services.AddSingleton<MicrophoneBank>();
        services.AddSingleton(p =>
        {
            var output = new AudioOutput(
                p.GetRequiredService<IAudioBackend>(),
                StageTopics.ToChoice(p.GetRequiredService<SettingsStore>().Get<SoundSettings>()),
                p.GetRequiredService<ILogger<AudioOutput>>());
            // A ordem importa: o que se desconta dos microfones é a música como ela soa, antes de as vozes entrarem.
            output.Attach(p.GetRequiredService<SongPlayer>());
            output.Attach(p.GetRequiredService<MusicTone>());
            output.Attach(p.GetRequiredService<EchoReference>());
            output.Attach(p.GetRequiredService<VoiceBus>());
            return output;
        });
        services.AddSingleton<StageService>();
        services.AddHostedService(p => p.GetRequiredService<StageService>());
        services.AddSingleton<SyncTest>();
        services.AddSingleton<OutputMeter>();
        services.AddHostedService(p => p.GetRequiredService<OutputMeter>());
        services.AddSingleton<StageTopics>();
        services.AddSingleton<MicrophoneService>();
        services.AddHostedService(p => p.GetRequiredService<MicrophoneService>());
        services.AddSingleton<PerformanceJudge>();
        services.AddHostedService(p => p.GetRequiredService<PerformanceJudge>());
        services.AddSingleton<Housekeeping>();
        services.AddHostedService(p => p.GetRequiredService<Housekeeping>());
    }

    private static VirtualBackend SilentBackend(IMonotonicClock clock)
    {
        var backend = new VirtualBackend(clock);
        backend.Add("simulada", name: "Saída simulada", isDefault: true);
        return backend;
    }

    private static void ConfigurePipeline(WebApplication app, string webRoot)
    {
        app.Use(HandleErrors);
        app.UseWebSockets();
        app.UseRouting();
        app.UseMiddleware<RequestGuard>();
        app.UseResponseCompression();

        PairingApi.Map(app);
        SystemApi.Map(app);
        ShellApi.Map(app);
        LibraryApi.Map(app);
        PeopleApi.Map(app);
        QueueApi.Map(app);
        StageApi.Map(app);
        MicrophoneApi.Map(app);
        PerformanceApi.Map(app);
        CompetitionApi.Map(app);
        ScreenApi.Map(app);
        SettingsApi.Map(app);
        ImportApi.Map(app);
        app.Map("/ws", async (HttpContext context, RealtimeHub hub, IHostApplicationLifetime lifetime) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                await ApiErrors.Write(context, StatusCodes.Status400BadRequest, "websocket", "Este endereço só aceita WebSocket.");
                return;
            }

            using var ending = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            await hub.HandleAsync(socket, context.RequireDevice(), ending.Token);
        }).RequireRole(DeviceRole.Guest, allowDisplay: true);

        WebFiles.Use(app, webRoot);
    }

    private static async Task HandleErrors(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (Exception error) when (error is Microsoft.AspNetCore.Http.BadHttpRequestException or JsonException)
        {
            if (!context.Response.HasStarted)
            {
                await ApiErrors.Write(context, StatusCodes.Status400BadRequest, "invalido", "Pedido em formato inválido.");
            }
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // O aparelho desistiu do pedido.
        }
        catch (Exception error)
        {
            context.RequestServices.GetRequiredService<ILogger<KaraokeServer>>().LogError(error, "Falha em {Method} {Path}", context.Request.Method, context.Request.Path);
            if (!context.Response.HasStarted)
            {
                await (DatabaseTrouble.Explain(error) is { } trouble
                    ? ApiErrors.Write(context, StatusCodes.Status503ServiceUnavailable, "dados_indisponiveis", trouble)
                    : ApiErrors.Write(context, StatusCodes.Status500InternalServerError, "erro_interno", "O servidor encontrou um erro. O detalhe está no registro do PC."));
            }
        }
    }
}
