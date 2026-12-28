using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Crawler.Infrastructure.Database;

public class DatabaseHealthCheck(CrawlerDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        return await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Could not connect to the database.");
    }
}
