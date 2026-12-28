using Crawler.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace Crawler.Tests;

/// <summary>Starts a real PostgreSQL in Docker, shared by the tests in a class.</summary>
public class DatabaseFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => _container.GetConnectionString();

    public CrawlerDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<CrawlerDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new CrawlerDbContext(options);
    }

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
