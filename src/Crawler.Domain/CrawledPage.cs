namespace Crawler.Domain;

public enum PageStatus
{
    Crawled,

    /// <summary>The page couldn't be downloaded.</summary>
    Failed,

    /// <summary>Not HTML, or a redirect to another site or to a page already visited.</summary>
    Skipped,
}

/// <summary>An address the crawler visited. Each address appears once per job.</summary>
public class CrawledPage
{
    public long Id { get; set; }
    public Guid JobId { get; set; }

    /// <summary>The page where this one was first found. Null for the starting page.</summary>
    public long? ParentPageId { get; set; }

    public required string Url { get; set; }
    public string? RedirectedToUrl { get; set; }
    public int Depth { get; set; }
    public PageStatus Status { get; set; }

    /// <summary>Why the page failed or was skipped.</summary>
    public string? StatusReason { get; set; }

    public int InternalLinkCount { get; set; }
    public int TotalLinkCount { get; set; }
    public double DomainLinkRatio { get; set; }
    public List<PageEdge> Edges { get; set; } = [];
}
