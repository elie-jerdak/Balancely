
using Balancely.ExperimentManager.Services;

var builder = WebApplication.CreateBuilder(args);

// Session management.
builder.Services.AddSingleton<ExperimentSessionStore>();
builder.Services.AddHostedService<ExperimentSessionCleanupService>();

// Experiment execution.
builder.Services.AddSingleton<ExperimentExecutionService>();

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
    (
        HttpContext context,
        ExperimentSessionStore sessionStore,
        ExperimentExecutionService executionService) =>
    {
        var session = GetSession(context, sessionStore);

        var started = executionService.TryStart(session);

        if (!started)
        {
            return Results.Conflict(new
            {
                message = "An experiment is already running for this session.",
                status = session.Status
            });
        }

        return Results.Ok(new
        {
            message = "Experiment started.",
            sessionId = session.Id,
            status = session.Status
        });
    });

// Stop this visitor's experiment.
app.MapPost(
    "/api/experiments/stop",
    (
        HttpContext context,
        ExperimentSessionStore sessionStore,
        ExperimentExecutionService executionService) =>
    {
        var session = GetSession(context, sessionStore);

        var stopped = executionService.TryStop(session);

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
