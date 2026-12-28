using Crawler.Infrastructure.Database;
using Crawler.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Api.Jobs;

/// <summary>
/// Sends saved messages to RabbitMQ in the background. If RabbitMQ is unavailable or the API restarts,
/// they stay in the database and are sent later.
/// </summary>
public class OutboxSender(
    IServiceScopeFactory scopes, CrawlRequestPublisher publisher, ILogger<OutboxSender> logger) : BackgroundService
{
    private const int MaxMessagesAtOnce = 100;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        while (await timer.WaitForNextTickAsync(stopping))
        {
            try
            {
                await SendWaitingMessagesAsync(stopping);
            }
            catch (Exception error) when (!stopping.IsCancellationRequested)
            {
                logger.LogWarning(error, "Could not send the waiting messages. Trying again shortly");
            }
        }
    }

    private async Task SendWaitingMessagesAsync(CancellationToken stopping)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();
        var messages = await db.OutboxMessages
            .AsNoTracking()
            .OrderBy(message => message.CreatedAt)
            .Take(MaxMessagesAtOnce)
            .ToListAsync(stopping);

        foreach (var message in messages)
        {
            // Deleted only after RabbitMQ has confirmed it. A crash in between sends it twice, which is harmless.
            await publisher.PublishAsync(new CrawlRequested(message.MessageId, message.JobId, message.CreatedAt));
            await db.OutboxMessages.Where(sent => sent.MessageId == message.MessageId).ExecuteDeleteAsync(stopping);
            logger.LogInformation("Queued job {JobId} with message {MessageId}", message.JobId, message.MessageId);
        }
    }
}
