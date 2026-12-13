
namespace Balancely.ExperimentManager.Models;

public sealed class ExperimentSession
{
    private readonly object _lock = new();

    private bool _isStarting;
    private bool _isStopping;

    public Guid Id { get; } = Guid.NewGuid();

    public string Status { get; private set; } = "Idle";

    public string? ContainerId { get; private set; }

    public DateTimeOffset LastActivityUtc { get; private set; }
        = DateTimeOffset.UtcNow;

    public void Touch()
    {
        lock (_lock)
        {
            LastActivityUtc = DateTimeOffset.UtcNow;
        }
    }

    public bool TryBeginStart()
    {
        lock (_lock)
        {
            if (Status == "Running" || _isStarting || _isStopping)
                return false;

            _isStarting = true;
            LastActivityUtc = DateTimeOffset.UtcNow;

            return true;
        }
    }

    public void CompleteStart(string containerId)
    {
        lock (_lock)
        {
            if (!_isStarting)
                throw new InvalidOperationException(
                    "The session has no pending start operation.");

            ContainerId = containerId;
            Status = "Running";
            _isStarting = false;
            LastActivityUtc = DateTimeOffset.UtcNow;
        }
    }

    public void FailStart()
    {
        lock (_lock)
        {
            _isStarting = false;
            ContainerId = null;
            Status = "Idle";
            LastActivityUtc = DateTimeOffset.UtcNow;
        }
    }

    public bool TryBeginStop(out string? containerId)
    {
        lock (_lock)
        {
            containerId = null;

            if (Status != "Running" || _isStopping)
                return false;

            _isStopping = true;
            containerId = ContainerId;
            LastActivityUtc = DateTimeOffset.UtcNow;

            return true;
        }
    }

    public void CompleteStop(string containerId)
    {
        lock (_lock)
        {
            if (ContainerId != containerId)
                return;

            ContainerId = null;
            Status = "Idle";
            _isStopping = false;
            LastActivityUtc = DateTimeOffset.UtcNow;
        }
    }

    public void CancelStop(string containerId)
    {
        lock (_lock)
        {
            if (ContainerId != containerId)
                return;

            _isStopping = false;
            LastActivityUtc = DateTimeOffset.UtcNow;
        }
    }
    public void MarkContainerExited(string containerId)
    {
        CompleteStop(containerId);
    }

    public bool IsExpired(
        DateTimeOffset now,
        TimeSpan idleTimeout)
    {
        lock (_lock)
        {
            return Status == "Idle" &&
                   !_isStarting &&
                   !_isStopping &&
                   now - LastActivityUtc >= idleTimeout;
        }
    }
}
