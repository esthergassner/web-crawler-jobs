using Crawler.Domain;
using Crawler.Infrastructure.Database;
using Crawler.Infrastructure.Fetching;
using Crawler.Infrastructure.Messaging;
using Crawler.Worker;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCrawlerDatabase(builder.Configuration);
builder.Services.AddCrawlerMessaging(builder.Configuration);
builder.Services.AddSingleton(builder.Configuration.GetSection("Crawl").Get<CrawlSettings>() ?? new CrawlSettings());
builder.Services.AddSingleton<IPageFetcher>(_ => new PageFetcher(new FetchLimits()));
builder.Services.AddScoped<CrawlStore>();
builder.Services.AddScoped<ICrawlStore>(services => services.GetRequiredService<CrawlStore>());
builder.Services.AddScoped<SiteCrawler>();
builder.Services.AddScoped<CrawlJobRunner>();
builder.Services.AddHostedService<CrawlQueueListener>();

var app = builder.Build();

app.Run();
