namespace Crawler.Domain;

/// <summary>
/// Crawls one site level by level: the starting page, then the pages it links to, then theirs.
/// If an earlier attempt was interrupted, it follows the same path again, but uses the pages
/// that were already saved instead of downloading them.
/// The next few pages are downloaded ahead, but pages are always handled one by one, in the same order.
/// </summary>
public class SiteCrawler(IPageFetcher fetcher, ICrawlStore store)
{
    private const int MaxRedirects = 10;
    private const int MaxDownloadsAtOnce = 5;

    private record PageToVisit(string Url, int Depth, long? ParentPageId);

    /// <summary>
    /// The crawl fails only if the starting page can't be crawled. If the job is canceled, it stops before the next page.
    /// </summary>
    public async Task<CrawlResult> CrawlAsync(CrawlJob job, int maxPages, CancellationToken cancellationToken)
    {
        var startUrl = new Uri(job.Url);
        var savedPages = (await store.LoadPagesAsync(job.Id, cancellationToken)).ToDictionary(page => page.Url);
        var visited = new HashSet<string>();
        var toVisit = new Queue<PageToVisit>();
        toVisit.Enqueue(new PageToVisit(job.Url, Depth: 0, ParentPageId: null));

        await using var downloads = new DownloadsAhead(fetcher, cancellationToken);
        var pageCount = 0;
        while (pageCount < maxPages && toVisit.TryDequeue(out var next))
        {
            if (!visited.Add(next.Url))
            {
                continue;
            }

            if (await store.IsCanceledAsync(job.Id, cancellationToken))
            {
                return new CrawlResult();
            }

            // This page and the ones after it, without going over the page limit.
            var pagesToStart = Math.Min(MaxDownloadsAtOnce, maxPages - pageCount);
            var upcoming = NextUrls(toVisit, visited).Take(pagesToStart - 1).Prepend(next.Url);
            foreach (var url in upcoming.Where(url => !savedPages.ContainsKey(url)))
            {
                downloads.Start(url);
            }

            if (!savedPages.TryGetValue(next.Url, out var page))
            {
                page = await VisitAsync(next, startUrl, visited, downloads);
                page.JobId = job.Id;
                page = await store.SavePageAsync(page, cancellationToken);
            }

            pageCount++;
            if (page.RedirectedToUrl is not null)
            {
                visited.Add(page.RedirectedToUrl);
            }

            var isStartingPage = next.ParentPageId is null;
            if (isStartingPage && page.Status != PageStatus.Crawled)
            {
                return new CrawlResult($"The starting page could not be crawled. {page.StatusReason}");
            }

            if (page.Depth < job.MaxDepth)
            {
                AddInternalLinks(page, toVisit);
            }
        }

        var pagesAreLeft = toVisit.Any(next => !visited.Contains(next.Url));
        return new CrawlResult(PageLimitReached: pagesAreLeft);
    }

    private static IEnumerable<string> NextUrls(Queue<PageToVisit> toVisit, HashSet<string> visited)
    {
        return toVisit.Select(next => next.Url).Where(url => !visited.Contains(url)).Distinct();
    }

    private static void AddInternalLinks(CrawledPage page, Queue<PageToVisit> toVisit)
    {
        foreach (var edge in page.Edges.Where(edge => edge.IsInternal))
        {
            toVisit.Enqueue(new PageToVisit(edge.TargetUrl, page.Depth + 1, page.Id));
        }
    }

    /// <summary>Downloads a page, following redirects as long as they stay on the site and lead somewhere new.</summary>
    private static async Task<CrawledPage> VisitAsync(
        PageToVisit next, Uri startUrl, HashSet<string> visited, DownloadsAhead downloads)
    {
        var page = new CrawledPage { Url = next.Url, Depth = next.Depth, ParentPageId = next.ParentPageId };
        var url = new Uri(next.Url);

        for (var redirects = 0; redirects <= MaxRedirects; redirects++)
        {
            var result = await downloads.GetAsync(url.AbsoluteUri);
            if (result.Outcome != FetchOutcome.Redirect)
            {
                FillIn(page, result, url, startUrl);
                return page;
            }

            page.RedirectedToUrl = result.RedirectUrl!;
            url = new Uri(page.RedirectedToUrl);

            if (!UrlRules.IsSameSite(url, startUrl))
            {
                return WithoutContent(page, PageStatus.Skipped, $"It redirects to another site: {url.AbsoluteUri}");
            }

            if (!visited.Add(page.RedirectedToUrl))
            {
                return WithoutContent(page, PageStatus.Skipped, "It redirects to a page that was already visited.");
            }
        }

        return WithoutContent(page, PageStatus.Failed, "It redirects too many times.");
    }

    private static void FillIn(CrawledPage page, FetchResult result, Uri url, Uri startUrl)
    {
        switch (result.Outcome)
        {
            case FetchOutcome.Html:
                AddLinks(page, LinkExtractor.Extract(result.Html, url, startUrl));
                break;
            case FetchOutcome.NotHtml:
                WithoutContent(page, PageStatus.Skipped, "It is not an HTML page.");
                break;
            default:
                WithoutContent(page, PageStatus.Failed, result.Error);
                break;
        }
    }

    private static void AddLinks(CrawledPage page, IReadOnlyList<PageLink> links)
    {
        page.Status = PageStatus.Crawled;
        page.InternalLinkCount = links.Count(link => link.IsInternal);
        page.TotalLinkCount = links.Count;
        page.DomainLinkRatio = DomainLinkRatio.Calculate(links);
        page.Edges = links
            .Select((link, position) => new PageEdge
            {
                TargetUrl = link.Url,
                IsInternal = link.IsInternal,
                Position = position,
            })
            .ToList();
    }

    private static CrawledPage WithoutContent(CrawledPage page, PageStatus status, string? reason)
    {
        page.Status = status;
        page.StatusReason = reason;
        return page;
    }
}
