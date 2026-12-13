namespace Balancely.HealthManager.Data.Entities;

public sealed class BackendMetricSnapshot
{
    public long Id { get; set; }

    public string BackendId { get; set; } = string.Empty;

    public DateTimeOffset CapturedAtUtc { get; set; }

    public long TotalRequests { get; set; }

    public long SuccessfulRequests { get; set; }

    public long FailedRequests { get; set; }

    public double AverageResponseTimeMs { get; set; }

    public bool MetricsAvailable { get; set; }
}
