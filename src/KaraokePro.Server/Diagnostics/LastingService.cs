namespace KaraokePro.Server.Diagnostics;

/// <summary>
/// Um serviço que recomeça sozinho. Um erro que ninguém previu (banco preso, disco cheio, driver em crise)
/// o interrompe por uns segundos, e não até alguém fechar e abrir o programa no meio da festa.
/// </summary>
public abstract class LastingService(ILogger log) : BackgroundService
{
    /// <summary>Quanto espera antes de recomeçar.</summary>
    internal TimeSpan Rest { get; init; } = TimeSpan.FromSeconds(5);

    protected ILogger Log { get; } = log;

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(stoppingToken);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                Log.LogError(error, "{Service} falhou e recomeça em {Seconds} segundos", GetType().Name, Rest.TotalSeconds);
            }

            await Task.Delay(Rest, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>O trabalho, do começo. Pode ser chamado de novo depois de uma falha.</summary>
    protected abstract Task RunAsync(CancellationToken stopping);
}
