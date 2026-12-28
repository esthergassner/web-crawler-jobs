using System.Text.Json;
using RabbitMQ.Client;

namespace Crawler.Infrastructure.Messaging;

public class CrawlRequestPublisher(RabbitMqConnection rabbitMq)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // With confirmations on, publishing waits until RabbitMQ has accepted the message and throws if it doesn't.
    private static readonly CreateChannelOptions WithConfirmations = new(
        publisherConfirmationsEnabled: true,
        publisherConfirmationTrackingEnabled: true);

    public async Task PublishAsync(CrawlRequested message)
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
            routingKey: CrawlQueues.Main,
            mandatory: true,
            basicProperties: properties,
            body: JsonSerializer.SerializeToUtf8Bytes(message, CrawlRequested.JsonOptions),
            cancellationToken: timeout.Token);
    }
}
