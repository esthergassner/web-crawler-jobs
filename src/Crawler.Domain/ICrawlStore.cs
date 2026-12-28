namespace Crawler.Domain;

public interface ICrawlStore
{
    /// <summary>
    /// Saves a page together with its links, and returns it with its Id. If another worker has
    /// already saved the same address for this job, returns that page instead.
    /// </summary>
    Task<CrawledPage> SavePageAsync(CrawledPage page, CancellationToken cancellationToken);
}
