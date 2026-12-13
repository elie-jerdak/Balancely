
using Balancely.HealthManager;
using Balancely.HealthManager.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var analyticsConnectionString =
    builder.Configuration.GetConnectionString("DefaultConnection");

if (string.IsNullOrWhiteSpace(analyticsConnectionString))
{
    throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is not configured.");
}

builder.Services.AddDbContextFactory<AnalyticsDbContext>(
    options => options.UseNpgsql(
        analyticsConnectionString,
        npgsqlOptions => npgsqlOptions.EnableRetryOnFailure()));
builder.Services.Configure<HealthMonitoringOptions>(
    builder.Configuration.GetSection("HealthMonitoring"));

builder.Services
    .AddHttpClient("backend-health")
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromSeconds(30),
        ConnectTimeout = TimeSpan.FromSeconds(2)
    });

builder.Services.AddSingleton<Worker>();

builder.Services.AddHostedService(
    serviceProvider =>
        serviceProvider.GetRequiredService<Worker>());

builder.Services.AddSingleton<DashboardMetricsService>();

builder.Services.AddHostedService(
    serviceProvider =>
        serviceProvider.GetRequiredService<DashboardMetricsService>());

var app = builder.Build();

app.MapGet("/health", (Worker worker) =>
{
    if (!worker.IsHealthy)
    {
        return Results.Json(
            new
            {
                status = "unhealthy",
                workerRunning = worker.IsRunning,
                initialSynchronizationCompleted =
                    worker.InitialSynchronizationCompleted,
                lastCompletedCycleUtc = worker.LastCompletedCycleUtc
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    return Results.Ok(new
    {
        status = "healthy",
        workerRunning = worker.IsRunning,
        initialSynchronizationCompleted =
            worker.InitialSynchronizationCompleted,
        lastCompletedCycleUtc = worker.LastCompletedCycleUtc
    });
});

app.MapGet(
    "/api/dashboard",
    (
        Worker worker,
        DashboardMetricsService metricsService) =>
    {
        var metrics = metricsService.GetSnapshot();
        var backends = worker.GetBackendSnapshots();

        var backendData = backends.Select(backend =>
        {
            var backendMetrics = metrics.Backends.FirstOrDefault(
                item => item.BackendId == backend.BackendId);

            return new
            {
                backend.BackendId,
                status = backend.IsHealthy switch
                {
                    true => "Healthy",
                    false => "Unhealthy",
                    null => "Unknown"
                },
                backend.ConsecutiveFailures,
                backend.ConsecutiveSuccesses,
                metricsAvailable =
                    backendMetrics?.IsAvailable ?? false,
                totalRequests =
                    backendMetrics?.TotalRequests ?? 0,
                successfulRequests =
                    backendMetrics?.SuccessfulRequests ?? 0,
                failedRequests =
                    backendMetrics?.FailedRequests ?? 0,
                averageResponseTimeMs =
                    backendMetrics?.AverageResponseTimeMs ?? 0,
                lastMetricsUpdateUtc =
                    backendMetrics?.LastUpdatedUtc
            };
        }).ToList();

        return Results.Ok(new
        {
            generatedAtUtc = DateTimeOffset.UtcNow,

            healthManager = new
            {
                status = worker.IsHealthy
                    ? "Healthy"
                    : "Unhealthy",
                workerRunning = worker.IsRunning,
                initialSynchronizationCompleted =
                    worker.InitialSynchronizationCompleted,
                lastCompletedCycleUtc =
                    worker.LastCompletedCycleUtc
            },

            summary = new
            {
                totalRequests = metrics.TotalRequests,
                successfulRequests = metrics.SuccessfulRequests,
                failedRequests = metrics.FailedRequests,
                averageResponseTimeMs =
                    metrics.AverageResponseTimeMs,
                activeBackends = backends.Count(
                    backend => backend.IsHealthy == true),
                totalBackends = backends.Count,
                allMetricsAvailable =
                    metrics.AllMetricsAvailable
            },

            backends = backendData,

            trafficHistory = metrics.TrafficHistory,

            recentActivity = worker.GetRecentEvents(20),

            lastMetricsSampleUtc = metrics.LastSampleUtc
        });
    });

app.MapAnalyticsEndpoints();

app.Run();

