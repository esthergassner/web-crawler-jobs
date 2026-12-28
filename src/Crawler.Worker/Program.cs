using Crawler.Domain;
using Crawler.Infrastructure.Database;
using Crawler.Infrastructure.Fetching;
using Crawler.Infrastructure.Messaging;
using Crawler.Worker;

var builder = WebApplication.CreateBuilder(args);

var settings = builder.Configuration.GetSection("Crawl").Get<CrawlSettings>() ?? new CrawlSettings();
var fetchLimits = new FetchLimits { AllowPrivateAddresses = settings.AllowPrivateAddresses };

builder.Services.AddCrawlerDatabase(builder.Configuration);
builder.Services.AddCrawlerMessaging(builder.Configuration);
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton<IPageFetcher>(_ => new PageFetcher(fetchLimits));
builder.Services.AddScoped<CrawlStore>();
builder.Services.AddScoped<ICrawlStore>(services => services.GetRequiredService<CrawlStore>());
builder.Services.AddScoped<SiteCrawler>();
builder.Services.AddScoped<CrawlJobRunner>();

// Registered on its own as well, so that the health check can ask it whether it is listening.
builder.Services.AddSingleton<CrawlQueueListener>();
builder.Services.AddHostedService(services => services.GetRequiredService<CrawlQueueListener>());
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", timeout: TimeSpan.FromSeconds(5))
    .AddCheck<ListenerHealthCheck>("queue listener");

var app = builder.Build();

app.MapHealthChecks("/health");

app.Run();
