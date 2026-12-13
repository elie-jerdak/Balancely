
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

var backendId =
    Environment.GetEnvironmentVariable("BACKEND_ID")
    ?? Environment.MachineName;

long totalRequests = 0;
long totalElapsedTicks = 0;
long successfulRequests = 0;
long failedRequests = 0;

app.Use(async (context, next) =>
{
    var path = context.Request.Path;

    // Monitoring requests must not count as application traffic.
    if (path == "/health" || path == "/metrics")
    {
        await next();
        return;
    }

    var stopwatch = Stopwatch.StartNew();

    try
    {
        await next();
    }
    finally
    {
        stopwatch.Stop();

        Interlocked.Increment(ref totalRequests);

        Interlocked.Add(
            ref totalElapsedTicks,
            stopwatch.Elapsed.Ticks);

        if (context.Response.StatusCode < 500)
        {
            Interlocked.Increment(ref successfulRequests);
        }
        else
        {
            Interlocked.Increment(ref failedRequests);
        }
    }
});

app.MapGet("/", () => Results.Ok(new
{
    service = "Balancely Backend",
    backendId,
    message = "Backend is running."
}));

app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    backendId,
    timestamp = DateTimeOffset.UtcNow
}));

app.MapGet("/metrics", () =>
{
    var requests = Interlocked.Read(ref totalRequests);
    var elapsedTicks = Interlocked.Read(ref totalElapsedTicks);

    var averageResponseTimeMs = requests == 0
        ? 0
        : TimeSpan.FromTicks(elapsedTicks).TotalMilliseconds
            / requests;

    return Results.Ok(new
    {
        backendId,
        totalRequests = requests,
        successfulRequests =
            Interlocked.Read(ref successfulRequests),
        failedRequests =
            Interlocked.Read(ref failedRequests),
        averageResponseTimeMs =
            Math.Round(averageResponseTimeMs, 2),
        timestamp = DateTimeOffset.UtcNow
    });
});

app.MapGet("/api/identity", () => Results.Ok(new
{
    backendId,
    hostname = Environment.MachineName,
    timestamp = DateTimeOffset.UtcNow
}));

app.MapGet("/api/test", () => Results.Ok(new
{
    backendId,
    message = $"Request successfully handled by {backendId}",
    timestamp = DateTimeOffset.UtcNow
}));

app.MapGet("/api/test/medium", async () =>
{
    await Task.Delay(200);

    return Results.Ok(new
    {
        backendId,
        workload = "medium",
        simulatedProcessingTimeMs = 200,
        timestamp = DateTimeOffset.UtcNow
    });
});

app.MapGet("/api/test/heavy", async () =>
{
    await Task.Delay(1000);

    return Results.Ok(new
    {
        backendId,
        workload = "heavy",
        simulatedProcessingTimeMs = 1000,
        timestamp = DateTimeOffset.UtcNow
    });
});

app.Run();
