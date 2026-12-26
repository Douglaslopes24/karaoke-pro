using System.Diagnostics;
using KaraokePro.Core.Data;
using KaraokePro.Core.Devices;
using KaraokePro.Core.Settings;
using KaraokePro.Server.Diagnostics;
using KaraokePro.Server.Security;

namespace KaraokePro.Server.Api;

internal static class SystemApi
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/healthz", () => Results.Text("ok")).AllowUnpaired();

        app.MapGet("/api/system", (ServerIdentity identity, Database database) =>
        {
            using var process = Process.GetCurrentProcess();
            var memory = GC.GetGCMemoryInfo();
            return new
            {
                version = identity.Version,
                startedAt = process.StartTime.ToUniversalTime(),
                memoryMb = Math.Round(process.WorkingSet64 / 1048576.0),
                // O que restava em uso na última limpeza da memória: se cresce a noite toda, algo não está sendo solto.
                heapMb = Math.Round((memory.HeapSizeBytes - memory.FragmentedBytes) / 1048576.0, 1),
                threads = process.Threads.Count,
                handles = process.HandleCount,
                cpuSeconds = Math.Round(process.TotalProcessorTime.TotalSeconds, 1),
                dataDirectory = Path.GetDirectoryName(database.FilePath),
                databaseMb = Math.Round(new FileInfo(database.FilePath).Length / 1048576.0, 2),
                copiedAt = database.LastCopyAt(),
                isDamaged = database.IsDamaged,
                restoration = database.Restoration,
                system = Environment.OSVersion.VersionString,
                processors = Environment.ProcessorCount,
            };
        }).RequireRole(DeviceRole.Admin);

        app.MapGet("/api/system/log", (FileLoggerProvider logger) => logger.Recent()).RequireRole(DeviceRole.Admin);

        app.MapPost("/api/system/backup", (Database database) => new { path = database.Backup(Database.ManualCopy) }).RequireRole(DeviceRole.Admin);

        // Certificado da raiz local, para instalar o app no Android.
        app.MapGet("/api/certificate", (LocalCertificates certificates) =>
            Results.File(certificates.RootCertificateDer(), "application/x-x509-ca-cert", "karaoke-pro.crt")).AllowUnpaired();
    }
}
