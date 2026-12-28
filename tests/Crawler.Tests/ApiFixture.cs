using Crawler.Infrastructure.Database;
using Crawler.Worker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace Crawler.Tests;

/// <summary>Runs the real API against a real PostgreSQL and RabbitMQ in Docker.</summary>
public class ApiFixture : IAsyncLifetime
{
    private readonly DatabaseFixture _database = new();
    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4-management").Build();
    private WebApplicationFactory<Program>? _api;

    public HttpClient Client { get; private set; } = null!;

    public CrawlerDbContext CreateContext() => _database.CreateContext();

    public WebApplicationFactory<Program> StartApi(string rabbitMqAddress)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Database", _database.ConnectionString);
            builder.UseSetting("ConnectionStrings:RabbitMq", rabbitMqAddress);
        });
    }

    /// <summary>Starts the real worker. Any type from its project tells the factory which program to run.</summary>
    public WebApplicationFactory<CrawlSettings> StartWorker(Action<IServiceCollection>? replaceServices = null)
    {
        var worker = new WebApplicationFactory<CrawlSettings>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Database", _database.ConnectionString);
            builder.UseSetting("ConnectionStrings:RabbitMq", _rabbitMq.GetConnectionString());
            builder.UseSetting("Crawl:AllowPrivateAddresses", "true"); // The test site runs on this computer.
            builder.ConfigureTestServices(services => replaceServices?.Invoke(services));
        });
        _ = worker.Services; // Reading this starts the program.
        return worker;
    }

    public Task<IConnection> ConnectToRabbitMqAsync()
    {
        return new ConnectionFactory { Uri = new Uri(_rabbitMq.GetConnectionString()) }.CreateConnectionAsync();
    }

    public Task CloseAllRabbitMqConnectionsAsync()
    {
        return _rabbitMq.ExecAsync(["rabbitmqctl", "close_all_connections", "test"]);
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_database.InitializeAsync(), _rabbitMq.StartAsync());
        _api = StartApi(_rabbitMq.GetConnectionString());
        Client = _api.CreateClient();
    }

    public async Task DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        await _rabbitMq.DisposeAsync();
        await _database.DisposeAsync();
    }
}
