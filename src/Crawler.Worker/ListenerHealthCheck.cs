using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Crawler.Worker;

/// <summary>A worker can be connected to RabbitMQ and still receive nothing, so this checks that it is listening.</summary>
public class ListenerHealthCheck(CrawlQueueListener listener) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(listener.IsListening
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Not listening to the queue."));
    }
}
