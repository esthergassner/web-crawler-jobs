namespace Crawler.Domain;

public static class DomainLinkRatio
{
    /// <summary>The share of links that stay on the starting site, from 0 to 1.</summary>
    public static double Calculate(IReadOnlyCollection<PageLink> links)
    {
        return links.Count == 0 ? 0 : (double)links.Count(link => link.IsInternal) / links.Count;
    }
}
