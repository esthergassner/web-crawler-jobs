namespace Crawler.Domain;

/// <summary>
/// A link from a page (the parent) to an address (the child). The child is stored as
/// an address because many links, such as those to other sites, are never visited.
/// </summary>
public class PageEdge
{
    public long PageId { get; set; }
    public required string TargetUrl { get; set; }
    public bool IsInternal { get; set; }

    /// <summary>The link's place on the page, so a resumed crawl follows links in the same order.</summary>
    public int Position { get; set; }
}
