using KaraokePro.Core.Data;
using KaraokePro.Core.Performances;
using KaraokePro.Server.Security;
using KaraokePro.Server.Stage;
using Microsoft.Data.Sqlite;

namespace KaraokePro.Server.Diagnostics;

/// <summary>
/// A arrumação da casa: guarda quando cada aparelho apareceu e, com o palco vazio, faz a cópia diária dos dados
/// e descarta o que quase não se consulta mais.
/// </summary>
public sealed class Housekeeping(Database database, DeviceDirectory devices, PerformanceRepository performances, StageService stage, ILogger<Housekeeping> log) : LastingService(log)
{
    /// <summary>
    /// O detalhe de uma apresentação, com tudo o que o microfone mediu, ocupa cem vezes mais que a nota. Estas
    /// são dezenas de festas; das mais antigas fica a nota.
    /// </summary>
    internal const int DetailsToKeep = 2000;

    private static readonly TimeSpan AfterOpening = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Daily = TimeSpan.FromHours(20);

    /// <summary>Onde o palco nunca esvazia, depois disto a cópia é feita com a música tocando.</summary>
    private static readonly TimeSpan TooLong = TimeSpan.FromDays(3);

    protected override async Task RunAsync(CancellationToken stopping)
    {
        await Task.Delay(AfterOpening, stopping);
        while (true)
        {
            try
            {
                devices.SaveVisits();
                Tidy();
            }
            catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
            {
                Log.LogError(error, "A arrumação dos dados não pôde ser feita. {Reason}", DatabaseTrouble.Explain(error));
            }

            await Task.Delay(Every, stopping);
        }
    }

    /// <returns>Se era hora.</returns>
    internal bool Tidy()
    {
        var age = (DateTimeOffset.UtcNow - (database.LastCopyAt(Database.AutomaticCopy) ?? DateTimeOffset.MinValue)).Duration();
        if (age < Daily || (stage.State.Phase != StagePhase.Idle && age < TooLong))
        {
            return false;
        }

        performances.ForgetDetails(DetailsToKeep);
        Log.LogInformation("Cópia diária dos dados em {Path}", database.Backup(Database.AutomaticCopy));
        return true;
    }
}
