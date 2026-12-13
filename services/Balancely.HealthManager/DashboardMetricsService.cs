using Balancely.HealthManager.Data;
using Balancely.HealthManager.Data.Entities;
using Microsoft.EntityFrameworkCore;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace Balancely.HealthManager;

public sealed class DashboardMetricsService : BackgroundService
{
    private const int MaximumTrafficSamples = 120;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly HealthMonitoringOptions _options;
    private readonly ILogger<DashboardMetricsService> _logger;
    private readonly IDbContextFactory<AnalyticsDbContext> _dbContextFactory;
    private readonly object _lock = new();

    private readonly Dictionary<string, BackendMetricsState> _backends = new();

    private readonly Queue<TrafficSample> _trafficSamples = new();

    private DateTimeOffset? _lastSampleUtc;

    public DashboardMetricsService(IDbContextFactory<AnalyticsDbContext> dbContextFactory,
    IHttpClientFactory httpClientFactory, IOptions<HealthMonitoringOptions> options,
        ILogger<DashboardMetricsService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
        _dbContextFactory = dbContextFactory;

        foreach (var backend in _options.Backends)
        {
            _backends.Add(
                backend.Name,
                new BackendMetricsState(backend.Name));
        }
    }

    public DashboardMetricsSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            var backendSnapshots = _backends.Values
                .Select(backend => new BackendMetricsSnapshot(
                    backend.BackendId,
                    backend.IsAvailable,
                    backend.TotalRequests,
                    backend.SuccessfulRequests,
                    backend.FailedRequests,
                    backend.AverageResponseTimeMs,
                    backend.LastUpdatedUtc))
                .ToList();

            var totalRequests = backendSnapshots.Sum(
                backend => backend.TotalRequests);

            var successfulRequests = backendSnapshots.Sum(
                backend => backend.SuccessfulRequests);

            var failedRequests = backendSnapshots.Sum(
                backend => backend.FailedRequests);

            var weightedLatency = backendSnapshots
                .Sum(backend =>
                    backend.AverageResponseTimeMs
                    * backend.TotalRequests);

            var averageResponseTimeMs = totalRequests == 0
                ? 0
                : weightedLatency / totalRequests;

            return new DashboardMetricsSnapshot(
                backendSnapshots,
                totalRequests,
                successfulRequests,
                failedRequests,
                Math.Round(averageResponseTimeMs, 2),
                backendSnapshots.All(backend => backend.IsAvailable),
                _trafficSamples.ToList(),
                _lastSampleUtc);
        }
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Dashboard metrics collector started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CollectMetricsAsync(stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Unexpected error while collecting dashboard metrics.");
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(_options.IntervalSeconds),
                    stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation(
            "Dashboard metrics collector stopped.");
    }

    private async Task CollectMetricsAsync(
        CancellationToken stoppingToken)
    {
        var client = _httpClientFactory.CreateClient("backend-health");

        foreach (var backend in _options.Backends)
        {
            stoppingToken.ThrowIfCancellationRequested();

            try
            {
                using var timeoutCts =
                    CancellationTokenSource.CreateLinkedTokenSource(
                        stoppingToken);

                timeoutCts.CancelAfter(
                    TimeSpan.FromSeconds(_options.ProbeTimeoutSeconds));

                var metricsUrl = GetMetricsUrl(backend.HealthUrl);

                var response = await client.GetFromJsonAsync<BackendMetricsResponse>(
                    metricsUrl,
                    timeoutCts.Token);

                if (response is null)
                {
                    MarkUnavailable(backend.Name);
                    continue;
                }

                UpdateBackendMetrics(backend.Name, response);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (
                ex is HttpRequestException
                or OperationCanceledException
                or System.Text.Json.JsonException)
            {
                MarkUnavailable(backend.Name);

                _logger.LogDebug(
                    ex,
                    "Could not collect metrics from {BackendName}.",
                    backend.Name);
            }
        }

        RecordTrafficSample();

        await PersistAnalyticsSnapshotAsync(stoppingToken);
    }

    private async Task PersistAnalyticsSnapshotAsync(
        CancellationToken cancellationToken)
    {
        List<BackendMetricSnapshot> backendSnapshots;
        List<TrafficSnapshot> trafficSnapshots;

        lock (_lock)
        {
            var trafficSample = _trafficSamples.LastOrDefault();

            if (trafficSample is null)
                return;

            var capturedAtUtc = trafficSample.TimestampUtc;

            backendSnapshots = _backends.Values
                .Select(backend => new BackendMetricSnapshot
                {
                    BackendId = backend.BackendId,
                    CapturedAtUtc = capturedAtUtc,
                    TotalRequests = backend.TotalRequests,
                    SuccessfulRequests = backend.SuccessfulRequests,
                    FailedRequests = backend.FailedRequests,
                    AverageResponseTimeMs = backend.AverageResponseTimeMs,
                    MetricsAvailable = backend.IsAvailable
                })
                .ToList();

            trafficSnapshots = _backends.Values
                .Select(backend => new TrafficSnapshot
                {
                    BackendId = backend.BackendId,
                    CapturedAtUtc = capturedAtUtc,
                    Requests = backend.RequestsSinceLastSample,
                    RequestsPerSecond = backend.RequestsPerSecond
                })
                .ToList();
        }

        try
        {
            await using var dbContext =
                await _dbContextFactory.CreateDbContextAsync(
                    cancellationToken);

            dbContext.BackendMetricSnapshots.AddRange(
                backendSnapshots);

            dbContext.TrafficSnapshots.AddRange(
                trafficSnapshots);

            await dbContext.SaveChangesAsync(cancellationToken);

            _logger.LogDebug(
                "Persisted analytics snapshots for {BackendCount} backends.",
                backendSnapshots.Count);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to persist dashboard analytics snapshot.");
        }
    }
    private static string GetMetricsUrl(string healthUrl)
    {
        var uri = new Uri(healthUrl);

        var builder = new UriBuilder(uri)
        {
            Path = "/metrics",
            Query = string.Empty,
            Fragment = string.Empty
        };

        return builder.Uri.ToString();
    }

    private void UpdateBackendMetrics(
        string backendName,
        BackendMetricsResponse response)
    {
        lock (_lock)
        {
            if (!_backends.TryGetValue(
                    backendName,
                    out var state))
            {
                return;
            }

            state.IsAvailable = true;
            state.TotalRequests = Math.Max(0, response.TotalRequests);
            state.SuccessfulRequests = Math.Max(
                0,
                response.SuccessfulRequests);

            state.FailedRequests = Math.Max(
                0,
                response.FailedRequests);

            state.AverageResponseTimeMs = Math.Max(
                0,
                response.AverageResponseTimeMs);

            state.LastUpdatedUtc = response.Timestamp;
        }
    }

    private void MarkUnavailable(string backendName)
    {
        lock (_lock)
        {
            if (_backends.TryGetValue(
                    backendName,
                    out var state))
            {
                state.IsAvailable = false;
            }
        }
    }

    private void RecordTrafficSample()
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow;

            var currentTotal = _backends.Values
                .Where(backend => backend.IsAvailable)
                .Sum(backend => backend.TotalRequests);

            var elapsedSeconds = _lastSampleUtc is null
                ? _options.IntervalSeconds
                : Math.Max(
                    0.001,
                    (now - _lastSampleUtc.Value).TotalSeconds);

            long requestsSinceLastSample = 0;

            foreach (var backend in _backends.Values)
            {
                backend.RequestsSinceLastSample = 0;
                backend.RequestsPerSecond = 0;

                if (!backend.IsAvailable)
                    continue;

                if (backend.PreviousRequestCount is null)
                {
                    backend.PreviousRequestCount =
                        backend.TotalRequests;

                    continue;
                }

                var currentCount = backend.TotalRequests;
                var previousCount = backend.PreviousRequestCount.Value;

                // A lower counter indicates that the backend restarted.
                var delta = currentCount >= previousCount
                    ? currentCount - previousCount
                    : currentCount;

                backend.RequestsSinceLastSample = delta;

                backend.RequestsPerSecond =
                    Math.Round(delta / elapsedSeconds, 2);

                requestsSinceLastSample += delta;

                backend.PreviousRequestCount = currentCount;
            }

            var requestsPerSecond =
                requestsSinceLastSample / elapsedSeconds;

            _trafficSamples.Enqueue(new TrafficSample(
                now,
                requestsSinceLastSample,
                Math.Round(requestsPerSecond, 2),
                currentTotal));

            while (_trafficSamples.Count > MaximumTrafficSamples)
            {
                _trafficSamples.Dequeue();
            }

            _lastSampleUtc = now;
        }
    }
    private sealed class BackendMetricsState
    {
        public string BackendId { get; }

        public bool IsAvailable { get; set; }

        public long TotalRequests { get; set; }

        public long SuccessfulRequests { get; set; }

        public long FailedRequests { get; set; }

        public double AverageResponseTimeMs { get; set; }

        public DateTimeOffset? LastUpdatedUtc { get; set; }

        public long? PreviousRequestCount { get; set; }

        public long RequestsSinceLastSample { get; set; }

        public double RequestsPerSecond { get; set; }

        public BackendMetricsState(string backendId)
        {
            BackendId = backendId;
        }
    }
}

public sealed class BackendMetricsResponse
{
    public string BackendId { get; set; } = string.Empty;

    public long TotalRequests { get; set; }

    public long SuccessfulRequests { get; set; }

    public long FailedRequests { get; set; }

    public double AverageResponseTimeMs { get; set; }

    public DateTimeOffset Timestamp { get; set; }
}

public sealed record BackendMetricsSnapshot(
    string BackendId,
    bool IsAvailable,
    long TotalRequests,
    long SuccessfulRequests,
    long FailedRequests,
    double AverageResponseTimeMs,
    DateTimeOffset? LastUpdatedUtc);

public sealed record TrafficSample(
    DateTimeOffset TimestampUtc,
    long Requests,
    double RequestsPerSecond,
    long CumulativeRequests);

public sealed record DashboardMetricsSnapshot(
    IReadOnlyList<BackendMetricsSnapshot> Backends,
    long TotalRequests,
    long SuccessfulRequests,
    long FailedRequests,
    double AverageResponseTimeMs,
    bool AllMetricsAvailable,
    IReadOnlyList<TrafficSample> TrafficHistory,
    DateTimeOffset? LastSampleUtc);
