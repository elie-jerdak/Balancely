namespace Balancely.ExperimentManager.Services;

public sealed class ExperimentSessionCleanupService(
    ExperimentSessionStore sessionStore,
    IConfiguration configuration,
    ILogger<ExperimentSessionCleanupService> logger)
    : BackgroundService
{
    private readonly TimeSpan _idleTimeout = TimeSpan.FromMinutes(
        configuration.GetValue<int>(
            "ExperimentSessions:IdleTimeoutMinutes",
            30));

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Experiment session cleanup service started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(
                    TimeSpan.FromMinutes(1),
                    stoppingToken);

                sessionStore.RemoveExpired(_idleTimeout);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Error cleaning up expired experiment sessions.");
            }
        }
    }
}