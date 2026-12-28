using System.Text.Json;
using Crawler.Infrastructure.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Crawler.Worker;

/// <summary>Waits for messages and runs the job named in each one.</summary>
public class CrawlQueueListener(
    RabbitMqConnection rabbitMq,
    CrawlRequestPublisher publisher,
    IServiceScopeFactory scopes,
    ILogger<CrawlQueueListener> logger) : BackgroundService
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    public bool IsListening { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await ListenUntilDisconnectedAsync(stopping);
                logger.LogWarning("Lost the connection to RabbitMQ or its queue");
            }
            catch (Exception error) when (!stopping.IsCancellationRequested)
            {
                logger.LogWarning(error, "Could not listen to RabbitMQ");
            }

            await Task.Delay(ReconnectDelay, stopping);
        }
    }

    private async Task ListenUntilDisconnectedAsync(CancellationToken stopping)
    {
        // Losing the connection also stops the current crawl: RabbitMQ will deliver its message again.
        using var listening = CancellationTokenSource.CreateLinkedTokenSource(stopping);

        var connection = await rabbitMq.GetAsync(stopping);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stopping);
        channel.ChannelShutdownAsync += (_, _) => listening.CancelAsync();
        await CrawlQueues.DeclareAsync(channel, stopping);

        // Take one message at a time, so that other workers can take the ones that are waiting.
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, stopping);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, delivery, listening.Token);

        // RabbitMQ can stop sending while the connection stays open, for example if the queue is deleted.
        consumer.UnregisteredAsync += (_, _) => listening.CancelAsync();
        await channel.BasicConsumeAsync(CrawlQueues.Main, autoAck: false, consumer, stopping);
        logger.LogInformation("Listening for crawl jobs");

        IsListening = true;
        await WaitUntilCanceledAsync(listening.Token);
        IsListening = false;
        stopping.ThrowIfCancellationRequested();
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        try
        {
            if (await TryProcessAsync(delivery, cancellationToken))
            {
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
            }
            else
            {
                // A rejected message goes to the dead-letter queue.
                await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping or disconnected. The message was not confirmed, so RabbitMQ will deliver it again.
        }
        catch (Exception error)
        {
            // Even queuing a retry failed, so give the message back to the main queue.
            logger.LogError(error, "Returned message {MessageId} to the queue", delivery.BasicProperties.MessageId);
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: true, cancellationToken);
        }
    }

    /// <summary>Returns false if the message can never succeed.</summary>
    private async Task<bool> TryProcessAsync(BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        var message = Read(delivery.Body);
        if (message is null)
        {
            logger.LogError("Message {MessageId} is unreadable", delivery.BasicProperties.MessageId);
            return false;
        }

        // Adds these ids to every log line written while the job runs.
        using var logScope = logger.BeginScope("Job {JobId}, message {MessageId}", message.JobId, message.MessageId);
        try
        {
            var result = await RunJobAsync(message.JobId, cancellationToken);
            if (result == RunResult.UnknownJob)
            {
                logger.LogError("Message {MessageId} names an unknown job, {JobId}", message.MessageId, message.JobId);
            }

            return result == RunResult.Finished;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(error, "Job {JobId} stopped unexpectedly and will be tried again", message.JobId);
            await publisher.PublishForRetryAsync(message);
            return true;
        }
    }

    private async Task<RunResult> RunJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        // Each job gets its own database context.
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CrawlJobRunner>().RunAsync(jobId, cancellationToken);
    }

    private static CrawlRequested? Read(ReadOnlyMemory<byte> body)
    {
        try
        {
            return JsonSerializer.Deserialize<CrawlRequested>(body.Span, CrawlRequested.JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task WaitUntilCanceledAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
