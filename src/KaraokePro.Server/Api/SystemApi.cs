using System.Diagnostics;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Diagnostics;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

public sealed record ServerSettingsBody(string Name, int HttpPort, int HttpsPort, bool HttpsEnabled, DeviceRole DefaultRole, bool PinEnabled, bool ShowPairingOnTv);

internal static class SystemApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/healthz", () => Results.Text("ok")).AllowUnpaired();

        app.MapGet("/api/settings/server", (SettingsStore settings) => ToBody(settings.Get<ServerSettings>())).RequireRole(DeviceRole.Admin);

        app.MapPut("/api/settings/server", (ServerSettingsBody body, SettingsStore settings) => ToBody(settings.Update<ServerSettings>(s => s with
        {
            Name = body.Name,
            HttpPort = body.HttpPort,
            HttpsPort = body.HttpsPort,
            HttpsEnabled = body.HttpsEnabled,
            DefaultRole = body.DefaultRole,
            PinEnabled = body.PinEnabled,
            ShowPairingOnTv = body.ShowPairingOnTv,
        }))).RequireRole(DeviceRole.Admin);

        app.MapGet("/api/system", (ServerIdentity identity, Database database) =>
        {
            using var process = Process.GetCurrentProcess();
            return new
            {
                version = identity.Version,
                startedAt = process.StartTime.ToUniversalTime(),
                memoryMb = Math.Round(process.WorkingSet64 / 1048576.0),
                cpuSeconds = Math.Round(process.TotalProcessorTime.TotalSeconds, 1),
                dataDirectory = Path.GetDirectoryName(database.FilePath),
                databaseMb = Math.Round(new FileInfo(database.FilePath).Length / 1048576.0, 2),
                system = Environment.OSVersion.VersionString,
                processors = Environment.ProcessorCount,
            };
        }).RequireRole(DeviceRole.Admin);

        app.MapGet("/api/system/log", (FileLoggerProvider logger) => logger.Recent()).RequireRole(DeviceRole.Admin);

        app.MapPost("/api/system/backup", (Database database) => new { path = database.Backup("manual") }).RequireRole(DeviceRole.Admin);

        // Certificado da raiz local, para instalar o app no Android.
        app.MapGet("/api/certificate", (LocalCertificates certificates) =>
            Results.File(certificates.RootCertificateDer(), "application/x-x509-ca-cert", "karaoke-pro.crt")).AllowUnpaired();
    }

    private static ServerSettingsBody ToBody(ServerSettings s) => new(s.Name, s.HttpPort, s.HttpsPort, s.HttpsEnabled, s.DefaultRole, s.PinEnabled, s.ShowPairingOnTv);
}
