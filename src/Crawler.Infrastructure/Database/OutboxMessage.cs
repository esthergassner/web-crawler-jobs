namespace Crawler.Infrastructure.Database;

/// <summary>A message that still has to be sent to RabbitMQ. It is saved together with its job, and deleted once sent.</summary>
public class OutboxMessage
{
    public Guid MessageId { get; init; }

    public Guid JobId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}
