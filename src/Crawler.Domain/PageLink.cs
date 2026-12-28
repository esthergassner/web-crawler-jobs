namespace Crawler.Domain;

/// <summary>A link found on a page. Internal means it stays on the site the crawl started from.</summary>
public record PageLink(string Url, bool IsInternal);
