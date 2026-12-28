using RabbitMQ.Client;

namespace Crawler.Infrastructure.Messaging;

public static class CrawlQueues
{
    public const string Main = "crawl-jobs";
    public const string Retry = "crawl-jobs.retry";
    public const string Dead = "crawl-jobs.dead";

    private const int RetryDelayMilliseconds = 10_000;

    /// <summary>
    /// Creates the queues if they don't exist. The API and worker both call this,
    /// so it doesn't matter which one starts first.
    /// </summary>
    public static async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await DeclareQueueAsync(channel, Dead, [], cancellationToken);

        // A message the worker rejects moves to the dead-letter queue.
        await DeclareQueueAsync(channel, Main, SendRejectedAndExpiredTo(Dead), cancellationToken);

        // Nothing reads this queue. Messages wait here until they expire, then return to the main queue.
        var retryArguments = SendRejectedAndExpiredTo(Main);
        retryArguments["x-message-ttl"] = RetryDelayMilliseconds;
        await DeclareQueueAsync(channel, Retry, retryArguments, cancellationToken);
    }

    private static Dictionary<string, object?> SendRejectedAndExpiredTo(string queue) => new()
    {
        ["x-dead-letter-exchange"] = "",
        ["x-dead-letter-routing-key"] = queue,
    };

    private static Task DeclareQueueAsync(
        IChannel channel, string queue, Dictionary<string, object?> arguments, CancellationToken cancellationToken)
    {
        // Durable queues survive a RabbitMQ restart.
        return channel.QueueDeclareAsync(
            queue, durable: true, exclusive: false, autoDelete: false, arguments, cancellationToken: cancellationToken);
    }
}
