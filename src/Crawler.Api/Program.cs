using Crawler.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCrawlerDatabase(builder.Configuration);

var app = builder.Build();

app.Run();
