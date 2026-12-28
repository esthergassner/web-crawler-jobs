namespace Crawler.Domain;

public interface ICrawlStore
{
    /// <summary>Saves a page together with its links, and sets the page's Id.</summary>
    Task SavePageAsync(CrawledPage page, CancellationToken cancellationToken);
}
