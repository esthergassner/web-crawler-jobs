namespace Crawler.Domain;

public enum JobStatus
{
    Pending,
    Running,
    Completed,
    Failed,
    Canceled,
}

public class CrawlJob
{
    public Guid Id { get; set; }
    public required string Url { get; set; }
    public int MaxDepth { get; set; }
    public JobStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? FailureReason { get; set; }

    /// <summary>True if the crawl stopped at the page limit with pages still left to visit.</summary>
    public bool PageLimitReached { get; set; }

    /// <summary>How many times a worker has started this job.</summary>
    public int Attempts { get; set; }
}
