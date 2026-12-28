using Crawler.Domain;

namespace Crawler.Api.Jobs;

public static class PageTree
{
    /// <summary>Arranges a job's pages into a tree, each page under the one where it was first found.</summary>
    public static PageNode? Build(IReadOnlyCollection<CrawledPage> pages)
    {
        var childrenByParent = pages.ToLookup(page => page.ParentPageId);
        var root = childrenByParent[null].SingleOrDefault();
        return root is null ? null : BuildNode(root, childrenByParent);
    }

    private static PageNode BuildNode(CrawledPage page, ILookup<long?, CrawledPage> childrenByParent)
    {
        var children = childrenByParent[page.Id]
            .Select(child => BuildNode(child, childrenByParent))
            .ToList();

        return new PageNode(
            page.RedirectedToUrl ?? page.Url,
            page.Depth,
            page.Status,
            page.StatusReason,
            page.InternalLinkCount,
            page.TotalLinkCount,
            page.DomainLinkRatio,
            children);
    }
}
