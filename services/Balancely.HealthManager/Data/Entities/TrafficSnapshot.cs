
namespace Balancely.HealthManager.Data.Entities;

public sealed class TrafficSnapshot
{
    public long Id { get; set; }

    // Null is allowed for legacy aggregate snapshots.
    // New snapshots will always have a BackendId.
    public string? BackendId { get; set; }

    public DateTimeOffset CapturedAtUtc { get; set; }

    public long Requests { get; set; }

    public double RequestsPerSecond { get; set; }
}
