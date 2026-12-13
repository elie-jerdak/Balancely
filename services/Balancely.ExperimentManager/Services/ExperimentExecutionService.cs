
using System.Collections.Concurrent;
using Balancely.ExperimentManager.Models;
using Microsoft.Extensions.Hosting;

namespace Balancely.ExperimentManager.Services;

public enum ExperimentStartResult
{
    Started,
    AlreadyRunning,
    CapacityReached
}

public sealed class ExperimentExecutionService : IDisposable, IHostedService
{
    private const int MaxConcurrentExperiments = 3;

    private const string K6Image = "balancely-k6-runner:1.0";
    private const string DockerNetwork = "balancely_balancely-network";
    private const string TargetUrl = "http://nginx";
    private int _disposed;
    private readonly DockerEngineClient _dockerClient;
    private readonly ILogger<ExperimentExecutionService> _logger;

    private readonly SemaphoreSlim _slots = new(
        MaxConcurrentExperiments,
        MaxConcurrentExperiments);

    // Coordinates experiment startup with application shutdown.
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private readonly ConcurrentDictionary<string, ContainerRun> _runs =
        new(StringComparer.Ordinal);

    private readonly CancellationTokenSource _monitorCancellation = new();

    private bool _isShuttingDown;

    public ExperimentExecutionService(
        DockerEngineClient dockerClient,
        ILogger<ExperimentExecutionService> logger)
    {
        _dockerClient = dockerClient;
        _logger = logger;
    }

    // IHostedService startup hook.

    async Task IHostedService.StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Experiment execution service is starting. Checking for orphaned containers.");

        var orphanedContainers =
            await _dockerClient.ListBalancelyLoadTestContainersAsync(
                cancellationToken);

        foreach (var container in orphanedContainers)
        {
            _logger.LogWarning(
                "Found orphaned load-test container {ContainerId}. State: {State}. Names: {Names}",
                container.Id,
                container.State,
                string.Join(", ", container.Names));

            // StopContainerAsync safely handles containers that are already stopped.
            await _dockerClient.StopContainerAsync(
                container.Id,
                cancellationToken);

            await _dockerClient.RemoveContainerAsync(
                container.Id,
                cancellationToken);

            _logger.LogInformation(
                "Removed orphaned load-test container {ContainerId}.",
                container.Id);
        }

        _logger.LogInformation(
            "Experiment execution service started. Recovered {ContainerCount} orphaned containers.",
            orphanedContainers.Count);
    }


    public async Task<ExperimentStartResult> StartAsync(
        ExperimentSession session,
        CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken);

        try
        {
            if (_isShuttingDown)
            {
                throw new InvalidOperationException(
                    "The experiment service is shutting down.");
            }

            if (!session.TryBeginStart())
            {
                return ExperimentStartResult.AlreadyRunning;
            }

            // Reserve a global slot without waiting.
            if (!_slots.Wait(0))
            {
                session.FailStart();
                return ExperimentStartResult.CapacityReached;
            }

            string? containerId = null;
            var slotTransferredToRun = false;

            try
            {
                var containerName =
                    $"balancely-k6-{session.Id:N}-{Guid.NewGuid():N}";

                containerId = await _dockerClient.CreateContainerAsync(
                    name: containerName,
                    image: K6Image,
                    command: new[]
                    {
                        "run",
                        "/scripts/load-test.js"
                    },
                    environment: new[]
                    {
                        $"BASE_URL={TargetUrl}"
                    },
                    networkName: DockerNetwork,
                    labels: new Dictionary<string, string>
                    {
                        ["app"] = "balancely",
                        ["purpose"] = "load-test",
                        ["session-id"] = session.Id.ToString()
                    },
                    cancellationToken: cancellationToken);

                await _dockerClient.StartContainerAsync(
                    containerId,
                    cancellationToken);

                var run = new ContainerRun(session, containerId);

                session.CompleteStart(containerId);

                if (!_runs.TryAdd(containerId, run))
                {
                    session.FailStart();

                    throw new InvalidOperationException(
                        "Could not register the experiment container.");
                }

                slotTransferredToRun = true;

                _logger.LogInformation(
                    "Started experiment for session {SessionId}. Container: {ContainerId}",
                    session.Id,
                    containerId);

                run.MonitorTask = MonitorContainerAsync(run);

                return ExperimentStartResult.Started;
            }
            catch
            {
                if (containerId is not null)
                {
                    await TryCleanupContainerAsync(containerId);
                }

                session.FailStart();

                throw;
            }
            finally
            {
                if (!slotTransferredToRun)
                {
                    _slots.Release();
                }
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<bool> StopAsync(
        ExperimentSession session,
        CancellationToken cancellationToken = default)
    {
        if (!session.TryBeginStop(out var containerId) ||
            containerId is null)
        {
            return false;
        }

        try
        {
            await _dockerClient.StopContainerAsync(
                containerId,
                cancellationToken);

            await _dockerClient.RemoveContainerAsync(
                containerId,
                cancellationToken);

            session.CompleteStop(containerId);

            ReleaseRun(containerId);

            _logger.LogInformation(
                "Stopped experiment for session {SessionId}. Container: {ContainerId}",
                session.Id,
                containerId);

            return true;
        }
        catch
        {
            session.CancelStop(containerId);
            throw;
        }
    }

    private async Task MonitorContainerAsync(ContainerRun run)
    {
        var cancellationToken = _monitorCancellation.Token;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(2),
                    cancellationToken);

                var isRunning = await _dockerClient.IsContainerRunningAsync(
                    run.ContainerId,
                    cancellationToken);

                if (isRunning)
                {
                    continue;
                }

                await _dockerClient.RemoveContainerAsync(
                    run.ContainerId,
                    cancellationToken);

                run.Session.MarkContainerExited(run.ContainerId);

                ReleaseRun(run.ContainerId);

                _logger.LogInformation(
                    "Experiment completed for session {SessionId}. Container: {ContainerId}",
                    run.Session.Id,
                    run.ContainerId);

                return;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation(
                    "Monitoring cancelled for container {ContainerId}.",
                    run.ContainerId);

                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Monitoring or cleanup failed for container {ContainerId}. Retrying.",
                    run.ContainerId);

                try
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(5),
                        cancellationToken);
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private async Task TryCleanupContainerAsync(string containerId)
    {
        try
        {
            await _dockerClient.StopContainerAsync(
                containerId,
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Could not stop container {ContainerId} during cleanup.",
                containerId);
        }

        try
        {
            await _dockerClient.RemoveContainerAsync(
                containerId,
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not remove container {ContainerId} during cleanup.",
                containerId);
        }
    }

    private void ReleaseRun(string containerId)
    {
        if (!_runs.TryRemove(containerId, out var run))
        {
            return;
        }

        // Only the operation that removes the run releases its slot.
        run.ReleaseSlot(_slots);
    }

    // IHostedService shutdown hook.
    async Task IHostedService.StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Experiment execution service is shutting down.");

        await _lifecycleGate.WaitAsync(cancellationToken);

        ContainerRun[] activeRuns;

        try
        {
            _isShuttingDown = true;

            // Stop background monitoring before cleaning up containers.
            _monitorCancellation.Cancel();

            activeRuns = _runs.Values.ToArray();
        }
        finally
        {
            _lifecycleGate.Release();
        }

        foreach (var run in activeRuns)
        {
            try
            {
                await _dockerClient.StopContainerAsync(
                    run.ContainerId,
                    cancellationToken);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Could not stop container {ContainerId} during application shutdown.",
                    run.ContainerId);
            }

            var removed = false;

            try
            {
                await _dockerClient.RemoveContainerAsync(
                    run.ContainerId,
                    cancellationToken);

                removed = true;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Could not remove container {ContainerId} during application shutdown.",
                    run.ContainerId);
            }

            if (removed)
            {
                run.Session.MarkContainerExited(run.ContainerId);

                ReleaseRun(run.ContainerId);
            }
        }

        var monitorTasks = activeRuns
            .Select(run => run.MonitorTask)
            .Where(task => task is not null)
            .Cast<Task>()
            .ToArray();

        try
        {
            await Task.WhenAll(monitorTasks);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "One or more experiment monitoring tasks did not finish cleanly.");
        }

        _logger.LogInformation(
            "Experiment execution service shutdown cleanup finished.");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _monitorCancellation.Dispose();
    }

    private sealed class ContainerRun(
        ExperimentSession session,
        string containerId)
    {
        private int _slotReleased;

        public ExperimentSession Session { get; } = session;

        public string ContainerId { get; } = containerId;

        public Task? MonitorTask { get; set; }

        public void ReleaseSlot(SemaphoreSlim slots)
        {
            if (Interlocked.Exchange(ref _slotReleased, 1) == 0)
            {
                slots.Release();
            }
        }
    }
}
