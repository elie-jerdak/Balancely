
using Balancely.ExperimentManager.Services;

var builder = WebApplication.CreateBuilder(args);

// Session management.
builder.Services.AddSingleton<ExperimentSessionStore>();
builder.Services.AddHostedService<ExperimentSessionCleanupService>();

// Experiment execution.
builder.Services.AddSingleton<ExperimentExecutionService>();

builder.Services.AddHostedService(
    serviceProvider =>
        serviceProvider.GetRequiredService<ExperimentExecutionService>());
builder.Services.AddSingleton<DockerEngineClient>();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.MapHealthChecks("/health");

app.MapGet("/", () => Results.Ok(new
{
    service = "Balancely Experiment Manager",
    version = "1.0.0",
    status = "Running"
}));

// Retrieve or initialize the visitor's session.
app.MapGet(
    "/api/experiments/session",
    (HttpContext context, ExperimentSessionStore sessionStore) =>
    {
        var session = GetSession(context, sessionStore);

        return Results.Ok(new
        {
            sessionId = session.Id,
            status = session.Status,
            lastActivityUtc = session.LastActivityUtc
        });
    });

// Retrieve the visitor's current experiment status.
app.MapGet(
    "/api/experiments/status",
    (HttpContext context, ExperimentSessionStore sessionStore) =>
    {
        var session = GetSession(context, sessionStore);

        return Results.Ok(new
        {
            sessionId = session.Id,
            status = session.Status,
            isRunning = session.Status == "Running",
            lastActivityUtc = session.LastActivityUtc
        });
    });

// Start an experiment for this visitor.
app.MapPost(
    "/api/experiments/start",
    async (
        HttpContext context,
        ExperimentSessionStore sessionStore,
        ExperimentExecutionService executionService,
        CancellationToken cancellationToken) =>
    {
        var session = GetSession(context, sessionStore);

        try
        {
            var result = await executionService.StartAsync(
                session,
                cancellationToken);

            return result switch
            {
                ExperimentStartResult.Started => Results.Ok(new
                {
                    message = "Experiment started.",
                    sessionId = session.Id,
                    status = session.Status
                }),

                ExperimentStartResult.AlreadyRunning => Results.Conflict(new
                {
                    message = "An experiment is already running for this session.",
                    status = session.Status
                }),

                ExperimentStartResult.CapacityReached => Results.Json(
                    new
                    {
                        message = "All experiment slots are currently occupied.",
                        status = session.Status
                    },
                    statusCode: StatusCodes.Status429TooManyRequests),

                _ => Results.Problem(
                    title: "Unexpected experiment start result.")
            };
        }
        catch (Exception exception)
        {
            app.Logger.LogError(
                exception,
                "Failed to start experiment for session {SessionId}.",
                session.Id);

            return Results.Problem(
                title: "Could not start experiment.",
                detail: exception.Message,
                statusCode: StatusCodes.Status500InternalServerError);
        }
    });

// Stop this visitor's experiment.
app.MapPost(
    "/api/experiments/stop",
    async (
        HttpContext context,
        ExperimentSessionStore sessionStore,
        ExperimentExecutionService executionService,
        CancellationToken cancellationToken) =>
    {
        var session = GetSession(context, sessionStore);

        try
        {
            var stopped = await executionService.StopAsync(
                session,
                cancellationToken);

            if (!stopped)
            {
                return Results.Conflict(new
                {
                    message = "There is no running experiment for this session.",
                    status = session.Status
                });
            }

            return Results.Ok(new
            {
                message = "Experiment stopped.",
                sessionId = session.Id,
                status = session.Status
            });
        }
        catch (Exception exception)
        {
            app.Logger.LogError(
                exception,
                "Failed to stop experiment for session {SessionId}.",
                session.Id);

            return Results.Problem(
                title: "Could not stop experiment.",
                detail: exception.Message,
                statusCode: StatusCodes.Status500InternalServerError);
        }
    });

// Verify Docker Engine connectivity.
var dockerClient = app.Services.GetRequiredService<DockerEngineClient>();

try
{
    var dockerInfo = await dockerClient.GetInfoAsync();

    app.Logger.LogInformation(
        "Connected to Docker Engine. Version: {Version}, API: {ApiVersion}, OS: {OS}, Architecture: {Architecture}",
        dockerInfo.Version,
        dockerInfo.ApiVersion,
        dockerInfo.OperatingSystem,
        dockerInfo.Architecture);
}
catch (Exception exception)
{
    app.Logger.LogError(
        exception,
        "Could not connect to Docker Engine.");
}


app.MapPost("/api/docker/test-k6", async (
    DockerEngineClient dockerClient,
    CancellationToken cancellationToken) =>
{
    var containerName = $"balancely-k6-test-{Guid.NewGuid():N}";

    try
    {
        var containerId = await dockerClient.CreateContainerAsync(
            name: containerName,
            image: "balancely-k6-runner:1.0",
            command: new[] { "run", "/scripts/load-test.js" },
            environment: new[] { "BASE_URL=http://nginx" },
            networkName: "balancely_balancely-network",
            labels: new Dictionary<string, string>
            {
                ["app"] = "balancely",
                ["purpose"] = "docker-integration-test"
            },
            cancellationToken: cancellationToken);

        await dockerClient.StartContainerAsync(
            containerId,
            cancellationToken);

        return Results.Ok(new
        {
            message = "k6 container created and started.",
            containerId,
            containerName
        });
    }
    catch (Exception exception)
    {
        app.Logger.LogError(
            exception,
            "Failed to start the k6 test container.");

        return Results.Problem(
            title: "Could not start k6 container.",
            detail: exception.Message,
            statusCode: 500);
    }
});


app.Run();

static Balancely.ExperimentManager.Models.ExperimentSession GetSession(
    HttpContext context,
    ExperimentSessionStore sessionStore)
{
    var token = context.Request.Cookies["balancely_session"];

    var access = sessionStore.GetOrCreate(token);

    if (access.Created)
    {
        context.Response.Cookies.Append(
            "balancely_session",
            access.Token,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = "/",
                IsEssential = true
            });
    }

    return access.Session;
}