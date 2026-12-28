namespace Crawler.Domain;

public interface ICrawlStore
{
    /// <summary>Returns the pages an earlier attempt saved for this job, with their internal links in page order.</summary>
    Task<IReadOnlyList<CrawledPage>> LoadPagesAsync(Guid jobId, CancellationToken cancellationToken);

    Task<bool> IsCanceledAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a page together with its links, and returns it with its Id. If another worker has
    /// already saved the same address for this job, returns that page instead.
    /// </summary>
    Task<CrawledPage> SavePageAsync(CrawledPage page, CancellationToken cancellationToken);
}
