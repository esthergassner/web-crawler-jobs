using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Crawler.Infrastructure.Messaging;

public class RabbitMqHealthCheck(RabbitMqConnection rabbitMq) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        // Throws if there is no connection and a new one can't be made, which is reported as unhealthy.
        await rabbitMq.GetAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
