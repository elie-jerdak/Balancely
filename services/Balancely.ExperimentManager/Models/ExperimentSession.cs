
namespace Balancely.ExperimentManager.Models;

public sealed class ExperimentSession
{
    private readonly object _lock = new();

    public Guid Id { get; } = Guid.NewGuid();

    public string Status { get; private set; } = "Idle";

    public DateTimeOffset LastActivityUtc { get; private set; }
        = DateTimeOffset.UtcNow;

    public void Touch()
    {
        lock (_lock)
        {
            LastActivityUtc = DateTimeOffset.UtcNow;
        }
    }

    public bool TryStart()
    {
        lock (_lock)
        {
            if (Status == "Running")
                return false;

            Status = "Running";
            LastActivityUtc = DateTimeOffset.UtcNow;

            return true;
        }
    }

    public bool TryStop()
    {
        lock (_lock)
        {
            if (Status == "Idle")
                return false;

            Status = "Idle";
            LastActivityUtc = DateTimeOffset.UtcNow;

            return true;
        }
    }

    public bool IsExpired(
        DateTimeOffset now,
        TimeSpan idleTimeout)
    {
        lock (_lock)
        {
            return Status == "Idle" &&
                   now - LastActivityUtc >= idleTimeout;
        }
    }
}
