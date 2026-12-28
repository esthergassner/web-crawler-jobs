using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Crawler.Infrastructure.Database;

public static class DatabaseSetup
{
    public static IServiceCollection AddCrawlerDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("The setting ConnectionStrings:Database is missing.");

        return services.AddDbContext<CrawlerDbContext>(options => options.UseNpgsql(connectionString));
    }
}
