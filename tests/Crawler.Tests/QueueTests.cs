using System.Net.Http.Json;
using Crawler.Infrastructure.Messaging;
using RabbitMQ.Client;

namespace Crawler.Tests;

public class QueueTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task A_rejected_message_goes_to_the_dead_letter_queue()
    {
        await using var connection = await api.ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync();
        var message = await QueueJobAndReceiveAsync(channel);

        await channel.BasicRejectAsync(message.DeliveryTag, requeue: false);

        var dead = await ReceiveAsync(channel, CrawlQueues.Dead, TimeSpan.FromSeconds(5));
        Assert.Equal(message.BasicProperties.MessageId, dead.BasicProperties.MessageId);
    }

    [Fact]
    public async Task A_message_in_the_retry_queue_returns_to_the_main_queue()
    {
        await using var connection = await api.ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync();
        var message = await QueueJobAndReceiveAsync(channel);

        await channel.BasicPublishAsync("", CrawlQueues.Retry, message.Body);
        await channel.BasicAckAsync(message.DeliveryTag, multiple: false);

        var returned = await ReceiveAsync(channel, CrawlQueues.Main, TimeSpan.FromSeconds(20));
        Assert.Equal(message.Body.ToArray(), returned.Body.ToArray());
    }

    [Fact]
    public async Task Messages_are_saved_to_disk_so_they_survive_a_restart()
    {
        await using var connection = await api.ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync();

        var message = await QueueJobAndReceiveAsync(channel);

        Assert.Equal(DeliveryModes.Persistent, message.BasicProperties.DeliveryMode);
    }

    private async Task<BasicGetResult> QueueJobAndReceiveAsync(IChannel channel)
    {
        // The tests share this queue, so remove anything an earlier one left behind.
        await CrawlQueues.DeclareAsync(channel, CancellationToken.None);
        await channel.QueuePurgeAsync(CrawlQueues.Main);

        var response = await api.Client.PostAsJsonAsync("/api/jobs", new { url = "https://example.com" });
        response.EnsureSuccessStatusCode();
        return await ReceiveAsync(channel, CrawlQueues.Main, TimeSpan.FromSeconds(5));
    }

    private static async Task<BasicGetResult> ReceiveAsync(IChannel channel, string queue, TimeSpan timeLimit)
    {
        var deadline = DateTime.UtcNow + timeLimit;
        while (DateTime.UtcNow < deadline)
        {
            if (await channel.BasicGetAsync(queue, autoAck: false) is { } message)
            {
                return message;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"No message arrived in {queue}.");
    }
}
