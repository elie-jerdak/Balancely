
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.RegularExpressions;
using Balancely.HealthManager.Data;
using Balancely.HealthManager.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Balancely.HealthManager;

public sealed class Worker : BackgroundService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly HealthMonitoringOptions _options;
    private readonly ILogger<Worker> _logger;

    private readonly Dictionary<string, BackendState> _states = new();
    private readonly object _stateLock = new();
    private readonly Queue<BackendActivityEvent> _events = new();
    private readonly IDbContextFactory<AnalyticsDbContext> _dbContextFactory;

    private const int MaximumActivityEvents = 100;

    private int _isRunning;
    private int _initialSynchronizationCompleted;
    private long _lastCompletedCycleUtcTicks;

    public bool IsRunning =>
        Volatile.Read(ref _isRunning) == 1;

    public bool InitialSynchronizationCompleted =>
        Volatile.Read(ref _initialSynchronizationCompleted) == 1;

    public DateTimeOffset? LastCompletedCycleUtc
    {
        get
        {
            var ticks = Interlocked.Read(
                ref _lastCompletedCycleUtcTicks);

            return ticks == 0
                ? null
                : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    public bool IsHealthy
    {
        get
        {
            if (!IsRunning || !InitialSynchronizationCompleted)
                return false;

            var lastCycle = LastCompletedCycleUtc;

            if (lastCycle is null)
                return false;

            var allowedDelaySeconds =
                _options.IntervalSeconds
                + (_options.ProbeTimeoutSeconds * _options.Backends.Count)
                + 10;

            return DateTimeOffset.UtcNow - lastCycle.Value
                <= TimeSpan.FromSeconds(
                    Math.Max(30, allowedDelaySeconds));
        }
    }

    public Worker(IDbContextFactory<AnalyticsDbContext> dbContextFactory,
    IHttpClientFactory httpClientFactory,
        IOptions<HealthMonitoringOptions> options,
        ILogger<Worker> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
        _dbContextFactory = dbContextFactory;
        
        ValidateOptions();

        foreach (var backend in _options.Backends)
        {
            _states.Add(backend.Name, new BackendState());
        }
    }

    public IReadOnlyList<BackendHealthSnapshot> GetBackendSnapshots()
    {
        lock (_stateLock)
        {
            return _options.Backends
                .Select(backend =>
                {
                    var state = _states[backend.Name];

                    return new BackendHealthSnapshot(
                        backend.Name,
                        state.IsHealthy,
                        state.ConsecutiveFailures,
                        state.ConsecutiveSuccesses);
                })
                .ToList();
        }
    }

    public IReadOnlyList<BackendActivityEvent> GetRecentEvents(
        int limit = 20)
    {
        lock (_stateLock)
        {
            return _events
                .Reverse()
                .Take(Math.Clamp(limit, 1, MaximumActivityEvents))
                .ToList();
        }
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        Interlocked.Exchange(ref _isRunning, 1);

        try
        {
            _logger.LogInformation(
                "Balancely Health Manager starting. Monitoring {Count} backends.",
                _options.Backends.Count);

            await SynchronizeInitialUpstreamConfigurationAsync(
                stoppingToken);

            Interlocked.Exchange(
                ref _initialSynchronizationCompleted,
                1);

            MarkMonitoringCycleCompleted();

            while (!stoppingToken.IsCancellationRequested)
            {
                foreach (var backend in _options.Backends)
                {
                    if (stoppingToken.IsCancellationRequested)
                        break;

                    await CheckBackendAsync(
                        backend,
                        stoppingToken);
                }

                TryUpdateUpstreamConfiguration();

                MarkMonitoringCycleCompleted();

                try
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(
                            _options.IntervalSeconds),
                        stoppingToken);
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }

            _logger.LogInformation(
                "Balancely Health Manager stopped.");
        }
        finally
        {
            Interlocked.Exchange(ref _isRunning, 0);
        }
    }

    private async Task SynchronizeInitialUpstreamConfigurationAsync(
        CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Starting initial backend health synchronization.");

        foreach (var backend in _options.Backends)
        {
            stoppingToken.ThrowIfCancellationRequested();

            await CheckBackendAsync(
                backend,
                stoppingToken,
                isInitialProbe: true);
        }

        TryUpdateUpstreamConfiguration();

        _logger.LogInformation(
            "Initial backend health synchronization completed.");
    }

    private async Task CheckBackendAsync(BackendEndpoint backend, CancellationToken stoppingToken,
        bool isInitialProbe = false)
    {
        var state = _states[backend.Name];

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

            timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.ProbeTimeoutSeconds));

            var client = _httpClientFactory.CreateClient("backend-health");

            using var response = await client.GetAsync(backend.HealthUrl,
             HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);

            if (response.IsSuccessStatusCode)
            {
                var healthEvent = HandleSuccess(
                    backend.Name,
                    state,
                    isInitialProbe);

                await PersistHealthEventAsync(
                    healthEvent,
                    stoppingToken);
            }
            else
            {
                var healthEvent = HandleFailure(
                    backend.Name,
                    state,
                    $"HTTP {(int)response.StatusCode}",
                    isInitialProbe);

                await PersistHealthEventAsync(
                    healthEvent,
                    stoppingToken);
            }
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            var healthEvent = HandleFailure(
                backend.Name,
                state,
                "Health check timed out",
                isInitialProbe);

            await PersistHealthEventAsync(
                healthEvent,
                stoppingToken);
        }
        catch (HttpRequestException ex)
        {
            var healthEvent = HandleFailure(
                backend.Name,
                state,
                ex.Message,
                isInitialProbe);

            await PersistHealthEventAsync(
                healthEvent,
                stoppingToken);
        }
    }

    private BackendHealthEvent? HandleSuccess(
    string backendName,
    BackendState state,
    bool isInitialProbe = false)
    {
        lock (_stateLock)
        {
            state.ConsecutiveFailures = 0;

            if (isInitialProbe && state.IsHealthy is null)
            {
                state.IsHealthy = true;
                state.ConsecutiveSuccesses = 0;

                var healthEvent = AddActivityEvent(
                    backendName,
                    "Healthy",
                    "Backend is healthy after initial synchronization.");

                _logger.LogInformation(
                    "Backend {BackendName} is HEALTHY after initial synchronization.",
                    backendName);

                return healthEvent;
            }

            state.ConsecutiveSuccesses++;

            if (state.IsHealthy == true)
                return null;

            if (state.ConsecutiveSuccesses >= _options.RecoveryThreshold)
            {
                state.IsHealthy = true;

                var healthEvent = AddActivityEvent(
                    backendName,
                    "Recovered",
                    "Backend recovered and was restored to the upstream pool.");

                _logger.LogInformation(
                    "Backend {BackendName} has RECOVERED.",
                    backendName);

                return healthEvent;
            }

            return null;
        }
    }

    private BackendHealthEvent? HandleFailure(
    string backendName,
    BackendState state,
    string reason,
    bool isInitialProbe = false)
    {
        lock (_stateLock)
        {
            state.ConsecutiveSuccesses = 0;

            if (isInitialProbe && state.IsHealthy is null)
            {
                state.IsHealthy = false;
                state.ConsecutiveFailures = 0;

                var healthEvent = AddActivityEvent(
                    backendName,
                    "Unhealthy",
                    $"Backend failed its initial health check: {reason}");

                _logger.LogWarning(
                    "Backend {BackendName} is UNHEALTHY during initial synchronization. Reason: {Reason}",
                    backendName,
                    reason);

                return healthEvent;
            }

            state.ConsecutiveFailures++;

            if (state.IsHealthy == false)
                return null;

            if (state.ConsecutiveFailures >= _options.FailureThreshold)
            {
                state.IsHealthy = false;

                var healthEvent = AddActivityEvent(
                    backendName,
                    "Unhealthy",
                    $"Backend was removed from the upstream pool: {reason}");

                _logger.LogWarning(
                    "Backend {BackendName} is UNHEALTHY. Reason: {Reason}",
                    backendName,
                    reason);

                return healthEvent;
            }

            return null;
        }
    }

    private BackendHealthEvent AddActivityEvent(
        string backendName,
        string status,
        string message)
    {
        // Must be called while holding _stateLock.
        var timestamp = DateTimeOffset.UtcNow;

        _events.Enqueue(new BackendActivityEvent(
            backendName,
            status,
            message,
            timestamp));

        while (_events.Count > MaximumActivityEvents)
        {
            _events.Dequeue();
        }

        return new BackendHealthEvent
        {
            BackendId = backendName,
            Status = status,
            Message = message,
            OccurredAtUtc = timestamp
        };
    }

    private async Task PersistHealthEventAsync(
    BackendHealthEvent? healthEvent,
    CancellationToken cancellationToken)
    {
        if (healthEvent is null)
            return;

        try
        {
            await using var dbContext =
                await _dbContextFactory.CreateDbContextAsync(
                    cancellationToken);

            dbContext.BackendHealthEvents.Add(healthEvent);

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to persist health event for backend {BackendId}. " +
                "Status: {Status}. Health monitoring will continue.",
                healthEvent.BackendId,
                healthEvent.Status);
        }
    }

    private void ValidateOptions()
    {
        if (_options.IntervalSeconds <= 0)
            throw new InvalidOperationException(
                "HealthMonitoring:IntervalSeconds must be positive.");

        if (_options.ProbeTimeoutSeconds <= 0)
            throw new InvalidOperationException(
                "HealthMonitoring:ProbeTimeoutSeconds must be positive.");

        if (string.IsNullOrWhiteSpace(_options.UpstreamConfigPath) ||
            !Path.IsPathFullyQualified(_options.UpstreamConfigPath))
        {
            throw new InvalidOperationException(
                "HealthMonitoring:UpstreamConfigPath must be an absolute path.");
        }

        if (_options.FailureThreshold <= 0 ||
            _options.RecoveryThreshold <= 0)
        {
            throw new InvalidOperationException(
                "Health monitoring thresholds must be positive.");
        }

        if (_options.Backends.Count == 0)
            throw new InvalidOperationException(
                "At least one backend must be configured.");

        var names = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var backend in _options.Backends)
        {
            if (string.IsNullOrWhiteSpace(backend.Name))
                throw new InvalidOperationException(
                    "Every backend must have a name.");

            if (!Regex.IsMatch(
                backend.Name,
                @"^[A-Za-z0-9][A-Za-z0-9_.-]*$"))
            {
                throw new InvalidOperationException(
                    $"Invalid backend name: {backend.Name}");
            }

            if (!names.Add(backend.Name))
                throw new InvalidOperationException(
                    $"Duplicate backend name: {backend.Name}");

            if (!Uri.TryCreate(
                    backend.HealthUrl,
                    UriKind.Absolute,
                    out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp &&
                 uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException(
                    $"Invalid health URL for {backend.Name}.");
            }
        }
    }

    private sealed class BackendState
    {
        public bool? IsHealthy { get; set; }

        public int ConsecutiveFailures { get; set; }

        public int ConsecutiveSuccesses { get; set; }
    }

    private void TryUpdateUpstreamConfiguration()
    {
        List<BackendEndpoint> healthyBackends;

        lock (_stateLock)
        {
            if (_states.Values.Any(state => state.IsHealthy is null))
                return;

            healthyBackends = _options.Backends
                .Where(backend =>
                    _states[backend.Name].IsHealthy == true)
                .ToList();
        }

        var lines = new List<string>();

        if (healthyBackends.Count == 0)
        {
            lines.Add("server 127.0.0.1:65535 down;");
        }
        else
        {
            foreach (var backend in healthyBackends)
            {
                lines.Add(
                    $"server {backend.Name}:8080 max_fails=1 fail_timeout=5s;");
            }
        }

        var content = string.Join(Environment.NewLine, lines)
            + Environment.NewLine;

        var configPath = _options.UpstreamConfigPath;
        var directory = Path.GetDirectoryName(configPath);

        if (string.IsNullOrWhiteSpace(directory))
        {
            _logger.LogError(
                "Invalid upstream configuration path: {Path}",
                configPath);

            return;
        }

        var temporaryPath =
            $"{configPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            Directory.CreateDirectory(directory);

            if (File.Exists(configPath) &&
                File.ReadAllText(configPath) == content)
            {
                return;
            }

            File.WriteAllText(
                temporaryPath,
                content,
                new UTF8Encoding(false));

            File.Move(
                temporaryPath,
                configPath,
                overwrite: true);

            _logger.LogInformation(
                "Nginx upstream configuration updated. Active backends: {Backends}",
                healthyBackends.Count == 0
                    ? "none"
                    : string.Join(", ", healthyBackends.Select(b => b.Name)));
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to update Nginx upstream configuration at {ConfigPath}. " +
                "The previous configuration will be retained where possible, " +
                "and another attempt will be made during the next monitoring cycle.",
                configPath);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Could not clean up temporary upstream configuration file: {TemporaryPath}",
                    temporaryPath);
            }
        }
    }

    private void MarkMonitoringCycleCompleted()
    {
        Interlocked.Exchange(
            ref _lastCompletedCycleUtcTicks,
            DateTime.UtcNow.Ticks);
    }
}

public sealed class HealthMonitoringOptions
{
    public int IntervalSeconds { get; set; } = 5;

    public int ProbeTimeoutSeconds { get; set; } = 2;

    public int FailureThreshold { get; set; } = 3;

    public int RecoveryThreshold { get; set; } = 2;

    public List<BackendEndpoint> Backends { get; set; } = [];

    public string UpstreamConfigPath { get; set; } = "/shared/upstreams.conf";
}

public sealed class BackendEndpoint
{
    public string Name { get; set; } = string.Empty;

    public string HealthUrl { get; set; } = string.Empty;
}

public sealed record BackendHealthSnapshot(
    string BackendId,
    bool? IsHealthy,
    int ConsecutiveFailures,
    int ConsecutiveSuccesses);

public sealed record BackendActivityEvent(
    string BackendId,
    string Status,
    string Message,
    DateTimeOffset TimestampUtc);
