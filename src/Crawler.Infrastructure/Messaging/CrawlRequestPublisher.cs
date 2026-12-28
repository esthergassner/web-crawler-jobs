using System.Text.Json;
using RabbitMQ.Client;

namespace Crawler.Infrastructure.Messaging;

public class CrawlRequestPublisher(RabbitMqConnection rabbitMq)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // With confirmations on, publishing waits until RabbitMQ has accepted the message and throws if it doesn't.
    private static readonly CreateChannelOptions WithConfirmations = new(
        publisherConfirmationsEnabled: true,
        publisherConfirmationTrackingEnabled: true);

    public Task PublishAsync(CrawlRequested message) => SendAsync(CrawlQueues.Main, message);

    /// <summary>Delivers the message to the workers again after a short wait.</summary>
    public Task PublishForRetryAsync(CrawlRequested message) => SendAsync(CrawlQueues.Retry, message);

    private async Task SendAsync(string queue, CrawlRequested message)
    {
        using var timeout = new CancellationTokenSource(Timeout);

        var connection = await rabbitMq.GetAsync(timeout.Token);
        await using var channel = await connection.CreateChannelAsync(WithConfirmations, timeout.Token);
        await CrawlQueues.DeclareAsync(channel, timeout.Token);

        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = message.MessageId.ToString(),
            Persistent = true,
        };

        await channel.BasicPublishAsync(
            exchange: "",
            routingKey: queue,
            mandatory: true,
            basicProperties: properties,
            body: JsonSerializer.SerializeToUtf8Bytes(message, CrawlRequested.JsonOptions),
            cancellationToken: timeout.Token);
    }
}
