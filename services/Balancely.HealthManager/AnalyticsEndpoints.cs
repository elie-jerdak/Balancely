
using Balancely.HealthManager.Data;
using Balancely.HealthManager.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Balancely.HealthManager;

public static class AnalyticsEndpoints
{
    public static IEndpointRouteBuilder MapAnalyticsEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/analytics");

        group.MapGet("/traffic", GetTrafficAsync);
        group.MapGet("/backends", GetBackendsAsync);
        group.MapGet("/health-events", GetHealthEventsAsync);
        group.MapGet("/overview", GetOverviewAsync);

        return endpoints;
    }

    private static async Task<IResult> GetTrafficAsync(
        string? range,
        IDbContextFactory<AnalyticsDbContext> dbContextFactory,
        CancellationToken cancellationToken)
    {
        if (!TryGetRange(range, out var period, out var bucketSize))
            return InvalidRange();

        var toUtc = DateTimeOffset.UtcNow;
        var fromUtc = toUtc - period;

        await using var db = await dbContextFactory
            .CreateDbContextAsync(cancellationToken);

        var snapshots = await db.TrafficSnapshots
            .AsNoTracking()
            .Where(x =>
                x.CapturedAtUtc >= fromUtc &&
                x.CapturedAtUtc <= toUtc)
            .OrderBy(x => x.CapturedAtUtc)
            .ToListAsync(cancellationToken);

        var points = snapshots
            .GroupBy(x => GetBucket(x.CapturedAtUtc, bucketSize))
            .OrderBy(group => group.Key)
            .Select(group => new
            {
                timestampUtc = group.Key,
                requests = group.Sum(x => x.Requests),
                requestsPerSecond = Math.Round(
                    group.Average(x => x.RequestsPerSecond), 2)
            })
            .ToList();

        return Results.Ok(new
        {
            range = NormalizeRange(range),
            fromUtc,
            toUtc,
            bucketSizeMinutes = bucketSize.TotalMinutes,
            totalRequests = points.Sum(x => x.requests),
            dataPoints = points
        });
    }

    private static async Task<IResult> GetBackendsAsync(
        string? range,
        IDbContextFactory<AnalyticsDbContext> dbContextFactory,
        CancellationToken cancellationToken)
    {
        if (!TryGetRange(range, out var period, out var bucketSize))
            return InvalidRange();

        var toUtc = DateTimeOffset.UtcNow;
        var fromUtc = toUtc - period;

        await using var db = await dbContextFactory
            .CreateDbContextAsync(cancellationToken);

        var points = await LoadBackendPointsAsync(
            db,
            fromUtc,
            toUtc,
            bucketSize,
            cancellationToken);

        var summaries = points
            .GroupBy(x => x.BackendId)
            .Select(group => new
            {
                backendId = group.Key,
                totalRequests = group.Sum(x => x.TotalRequests),
                successfulRequests = group.Sum(x => x.SuccessfulRequests),
                failedRequests = group.Sum(x => x.FailedRequests),
                averageResponseTimeMs = Math.Round(
                    group.Average(x => x.AverageResponseTimeMs), 2)
            })
            .OrderBy(x => x.backendId)
            .ToList();

        return Results.Ok(new
        {
            range = NormalizeRange(range),
            fromUtc,
            toUtc,
            bucketSizeMinutes = bucketSize.TotalMinutes,
            backends = summaries,
            dataPoints = points
        });
    }

    private static async Task<IResult> GetHealthEventsAsync(
        string? range,
        IDbContextFactory<AnalyticsDbContext> dbContextFactory,
        CancellationToken cancellationToken)
    {
        if (!TryGetRange(range, out var period, out _))
            return InvalidRange();

        var toUtc = DateTimeOffset.UtcNow;
        var fromUtc = toUtc - period;

        await using var db = await dbContextFactory
            .CreateDbContextAsync(cancellationToken);

        var events = await db.BackendHealthEvents
            .AsNoTracking()
            .Where(x =>
                x.OccurredAtUtc >= fromUtc &&
                x.OccurredAtUtc <= toUtc)
            .OrderByDescending(x => x.OccurredAtUtc)
            .ToListAsync(cancellationToken);

        var summaries = events
            .GroupBy(x => new { x.BackendId, x.Status })
            .Select(group => new
            {
                backendId = group.Key.BackendId,
                status = group.Key.Status,
                count = group.Count()
            })
            .OrderBy(x => x.backendId)
            .ThenBy(x => x.status)
            .ToList();

        return Results.Ok(new
        {
            range = NormalizeRange(range),
            fromUtc,
            toUtc,
            totalEvents = events.Count,
            summaries,
            events
        });
    }

    private static async Task<IResult> GetOverviewAsync(
        string? range,
        string? health,
        IDbContextFactory<AnalyticsDbContext> dbContextFactory,
        CancellationToken cancellationToken)
    {
        if (!TryGetRange(range, out var period, out var bucketSize))
            return InvalidRange();

        var normalizedHealth = NormalizeHealth(health);
        if (normalizedHealth is null)
            return Results.BadRequest(new { error = "Invalid health filter." });

        var toUtc = DateTimeOffset.UtcNow;
        var fromUtc = toUtc - period;

        await using var db = await dbContextFactory
            .CreateDbContextAsync(cancellationToken);

        // Load all health events up to `toUtc` so we know each backend's state entering `fromUtc`
        var allEvents = await db.BackendHealthEvents
            .AsNoTracking()
            .Where(x => x.OccurredAtUtc <= toUtc)
            .OrderBy(x => x.OccurredAtUtc)
            .ToListAsync(cancellationToken);

        var healthEvents = allEvents
            .Where(x => x.OccurredAtUtc >= fromUtc)
            .ToList();

        if (normalizedHealth != "all")
        {
            healthEvents = healthEvents
                .Where(x => string.Equals(
                    x.Status,
                    normalizedHealth,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var traffic = await LoadTrafficPointsAsync(
            db,
            fromUtc,
            toUtc,
            bucketSize,
            normalizedHealth,
            allEvents,
            cancellationToken);

        var backends = await LoadBackendPointsAsync(
            db,
            fromUtc,
            toUtc,
            bucketSize,
            cancellationToken,
            normalizedHealth,
            allEvents);

        return Results.Ok(new
        {
            range = NormalizeRange(range),
            fromUtc,
            toUtc,

            traffic = new
            {
                totalRequests = traffic.Sum(x => x.Requests),
                averageRequestsPerSecond = traffic.Count == 0
                    ? 0
                    : Math.Round(
                        traffic.Average(x => x.RequestsPerSecond), 2),
                dataPoints = traffic
            },

            backends = backends
                .GroupBy(x => x.BackendId)
                .Select(group => new
                {
                    backendId = group.Key,
                    totalRequests = group.Sum(x => x.TotalRequests),
                    successfulRequests =
                        group.Sum(x => x.SuccessfulRequests),
                    failedRequests = group.Sum(x => x.FailedRequests),
                    averageResponseTimeMs = Math.Round(
                        group.Average(x => x.AverageResponseTimeMs), 2),
                    dataPoints = group.ToList()
                })
                .OrderBy(x => x.backendId)
                .ToList(),

            healthEvents = new
            {
                totalEvents = healthEvents.Count,
                unhealthyEvents = healthEvents.Count(
                    x => x.Status == "Unhealthy"),
                recoveryEvents = healthEvents.Count(
                    x => x.Status == "Recovered"),
                data = healthEvents
                    .OrderByDescending(x => x.OccurredAtUtc)
                    .ToList()
            }
        });
    }

    private static async Task<List<TrafficPoint>> LoadTrafficPointsAsync(
        AnalyticsDbContext db,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        TimeSpan bucketSize,
        string normalizedHealth,
        List<BackendHealthEvent> allEvents,
        CancellationToken cancellationToken)
    {
        var snapshots = await db.TrafficSnapshots
            .AsNoTracking()
            .Where(x =>
                x.CapturedAtUtc >= fromUtc &&
                x.CapturedAtUtc <= toUtc)
            .OrderBy(x => x.CapturedAtUtc)
            .ToListAsync(cancellationToken);

        var backendEvents = allEvents
            .GroupBy(e => e.BackendId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(e => e.OccurredAtUtc).ToList());

        // Per-backend snapshots identify the point at which the new
        // collection format began within this requested time range.
        var firstBackendSnapshotAt = snapshots
            .Where(x => x.BackendId != null)
            .Select(x => (DateTimeOffset?)x.CapturedAtUtc)
            .Min();

        var backendSnapshots = snapshots
            .Where(x => x.BackendId != null)
            .Where(x =>
                normalizedHealth == "all" ||
                IsBackendInStateAt(
                    backendEvents,
                    x.BackendId!,
                    x.CapturedAtUtc,
                    normalizedHealth))
            .ToList();

        // Legacy aggregate snapshots cannot be filtered by backend.
        // For "all", retain only the legacy period before per-backend
        // collection began, avoiding double-counting during the transition.
        var legacySnapshots = normalizedHealth == "all"
            ? snapshots
                .Where(x =>
                    x.BackendId == null &&
                    (firstBackendSnapshotAt == null ||
                     x.CapturedAtUtc < firstBackendSnapshotAt.Value))
                .ToList()
            : new List<TrafficSnapshot>();

        var includedSnapshots = backendSnapshots
            .Concat(legacySnapshots)
            .ToList();

        return includedSnapshots
            .GroupBy(x => GetBucket(x.CapturedAtUtc, bucketSize))
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                // Combine backend values captured at the same timestamp.
                // Then average the combined RPS across timestamps in the bucket.
                var timestampGroups = group
                    .GroupBy(x => x.CapturedAtUtc)
                    .Select(timestampGroup => new
                    {
                        Requests = timestampGroup.Sum(x => x.Requests),
                        RequestsPerSecond = timestampGroup.Sum(
                            x => x.RequestsPerSecond)
                    })
                    .ToList();

                return new TrafficPoint(
                    group.Key,
                    timestampGroups.Sum(x => x.Requests),
                    Math.Round(
                        timestampGroups.Average(x => x.RequestsPerSecond),
                        2));
            })
            .ToList();
    }
    private static bool IsBackendInStateAt(
        Dictionary<string, List<BackendHealthEvent>> eventsByBackend,
        string backendId,
        DateTimeOffset timestampUtc,
        string targetStatus)
    {
        if (!eventsByBackend.TryGetValue(
            backendId,
            out var backendEvents))
        {
            return targetStatus == "healthy";
        }

        var latestEvent = backendEvents
            .LastOrDefault(e => e.OccurredAtUtc <= timestampUtc);

        // Before the first recorded event, assume healthy.
        if (latestEvent is null)
            return targetStatus == "healthy";

        var isUnhealthy = string.Equals(
            latestEvent.Status,
            "Unhealthy",
            StringComparison.OrdinalIgnoreCase);

        var isRecovered = string.Equals(
            latestEvent.Status,
            "Recovered",
            StringComparison.OrdinalIgnoreCase);

        return targetStatus switch
        {
            "healthy" => !isUnhealthy,
            "unhealthy" => isUnhealthy,
            "recovered" => isRecovered,
            _ => false
        };
    }
    private static string? NormalizeHealth(string? health)
    {
        if (string.IsNullOrWhiteSpace(health)) return "all";

        return health.Trim().ToLowerInvariant() switch
        {
            "all" => "all",
            "healthy" => "healthy",
            "unhealthy" => "unhealthy",
            "recovered" => "recovered",
            _ => null
        };
    }
    private static async Task<List<BackendPoint>> LoadBackendPointsAsync(
        AnalyticsDbContext db,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        TimeSpan bucketSize,
        CancellationToken cancellationToken,
        string normalizedHealth = "all",
        List<BackendHealthEvent>? allEvents = null)
    {
        var snapshots = await db.BackendMetricSnapshots
            .AsNoTracking()
            .Where(x =>
                x.CapturedAtUtc >= fromUtc &&
                x.CapturedAtUtc <= toUtc)
            .OrderBy(x => x.BackendId)
            .ThenBy(x => x.CapturedAtUtc)
            .ToListAsync(cancellationToken);

        var backendIds = snapshots
            .Select(x => x.BackendId)
            .Distinct()
            .ToList();

        var eventsByBackend = normalizedHealth != "all" && allEvents is not null
            ? allEvents
                .GroupBy(e => e.BackendId)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderBy(e => e.OccurredAtUtc).ToList())
            : null;

        var points = new List<BackendPoint>();

        foreach (var backendId in backendIds)
        {
            var previous = await db.BackendMetricSnapshots
                .AsNoTracking()
                .Where(x =>
                    x.BackendId == backendId &&
                    x.CapturedAtUtc < fromUtc)
                .OrderByDescending(x => x.CapturedAtUtc)
                .FirstOrDefaultAsync(cancellationToken);

            var backendSnapshots = snapshots
                .Where(x => x.BackendId == backendId)
                .OrderBy(x => x.CapturedAtUtc);

            foreach (var current in backendSnapshots)
            {
                long totalDelta = 0;
                long successfulDelta = 0;
                long failedDelta = 0;

                if (previous is not null &&
                    previous.MetricsAvailable &&
                    current.MetricsAvailable)
                {
                    totalDelta = CalculateCounterDelta(
                        previous.TotalRequests,
                        current.TotalRequests);

                    successfulDelta = CalculateCounterDelta(
                        previous.SuccessfulRequests,
                        current.SuccessfulRequests);

                    failedDelta = CalculateCounterDelta(
                        previous.FailedRequests,
                        current.FailedRequests);
                }

                var includePoint =
                    normalizedHealth == "all" ||
                    (eventsByBackend is not null &&
                     IsBackendInStateAt(
                         eventsByBackend,
                         backendId,
                         current.CapturedAtUtc,
                         normalizedHealth));

                if (includePoint)
                {
                    points.Add(new BackendPoint(
                        backendId,
                        GetBucket(current.CapturedAtUtc, bucketSize),
                        totalDelta,
                        successfulDelta,
                        failedDelta,
                        current.AverageResponseTimeMs,
                        current.MetricsAvailable));
                }

                previous = current;
            }
        }

        return points
            .GroupBy(x => new { x.BackendId, x.TimestampUtc })
            .OrderBy(group => group.Key.BackendId)
            .ThenBy(group => group.Key.TimestampUtc)
            .Select(group => new BackendPoint(
                group.Key.BackendId,
                group.Key.TimestampUtc,
                group.Sum(x => x.TotalRequests),
                group.Sum(x => x.SuccessfulRequests),
                group.Sum(x => x.FailedRequests),
                group.Where(x => x.MetricsAvailable)
                    .Select(x => x.AverageResponseTimeMs)
                    .DefaultIfEmpty(0)
                    .Average(),
                group.Any(x => x.MetricsAvailable)))
            .ToList();
    }

    private static long CalculateCounterDelta(
        long previous,
        long current)
    {
        // If a backend counter resets, use the new counter value.
        return current >= previous
            ? current - previous
            : current;
    }

    private static DateTimeOffset GetBucket(
        DateTimeOffset timestamp,
        TimeSpan bucketSize)
    {
        var ticks = timestamp.UtcDateTime.Ticks;
        var bucketTicks = bucketSize.Ticks;

        return new DateTimeOffset(
            ticks - ticks % bucketTicks,
            TimeSpan.Zero);
    }

    private static bool TryGetRange(
        string? range,
        out TimeSpan period,
        out TimeSpan bucketSize)
    {
        switch ((range ?? "24h").Trim().ToLowerInvariant())
        {
            case "1h":
                period = TimeSpan.FromHours(1);
                bucketSize = TimeSpan.FromMinutes(1);
                return true;

            case "24h":
                period = TimeSpan.FromHours(24);
                bucketSize = TimeSpan.FromMinutes(15);
                return true;

            case "7d":
                period = TimeSpan.FromDays(7);
                bucketSize = TimeSpan.FromHours(1);
                return true;

            case "30d":
                period = TimeSpan.FromDays(30);
                bucketSize = TimeSpan.FromHours(6);
                return true;

            default:
                period = TimeSpan.Zero;
                bucketSize = TimeSpan.Zero;
                return false;
        }
    }

    private static string NormalizeRange(string? range) =>
        string.IsNullOrWhiteSpace(range)
            ? "24h"
            : range.Trim().ToLowerInvariant();

    private static IResult InvalidRange() =>
        Results.BadRequest(new
        {
            error = "Invalid range. Supported values are: 1h, 24h, 7d, 30d."
        });

    private sealed record TrafficPoint(
        DateTimeOffset TimestampUtc,
        long Requests,
        double RequestsPerSecond);

    private sealed record BackendPoint(
        string BackendId,
        DateTimeOffset TimestampUtc,
        long TotalRequests,
        long SuccessfulRequests,
        long FailedRequests,
        double AverageResponseTimeMs,
        bool MetricsAvailable);
}
