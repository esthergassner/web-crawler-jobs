using System.Text.Json.Serialization;
using Crawler.Api.Jobs;
using Crawler.Infrastructure.Database;
using Crawler.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCrawlerDatabase(builder.Configuration);
builder.Services.AddCrawlerMessaging(builder.Configuration);
builder.Services.AddScoped<JobService>();
builder.Services.AddScoped<JobEventStream>();
builder.Services.AddHostedService<OutboxSender>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", timeout: TimeSpan.FromSeconds(5))
    .AddCheck<RabbitMqHealthCheck>("rabbitmq", timeout: TimeSpan.FromSeconds(5));
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());

    // The default message for invalid JSON includes our internal class names.
    options.AllowInputFormatterExceptionMessages = false;
});

var app = builder.Build();

// Turns unexpected errors into a plain JSON error without internal details.
app.UseExceptionHandler();
app.MapControllers();
app.MapHealthChecks("/health");

await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<CrawlerDbContext>().Database.MigrateAsync();
}

app.Run();

// Lets the tests start this application.
public partial class Program;
