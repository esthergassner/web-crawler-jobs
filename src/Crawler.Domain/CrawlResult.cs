namespace Crawler.Domain;

/// <summary>How a crawl ended. FailureReason is null if it succeeded.</summary>
public record CrawlResult(string? FailureReason = null, bool PageLimitReached = false);
