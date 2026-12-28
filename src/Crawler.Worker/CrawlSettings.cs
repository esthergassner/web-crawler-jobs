namespace Crawler.Worker;

public class CrawlSettings
{
    public int MaxPagesPerJob { get; init; } = 200;

    /// <summary>
    /// Must stay below 30 minutes, when RabbitMQ gives up on a message that hasn't been confirmed.
    /// </summary>
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromMinutes(20);
}
