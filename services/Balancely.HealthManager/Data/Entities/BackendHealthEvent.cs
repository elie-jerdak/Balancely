namespace Balancely.HealthManager.Data.Entities;

public sealed class BackendHealthEvent
{
    public long Id { get; set; }

    public string BackendId { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public DateTimeOffset OccurredAtUtc { get; set; }
}
