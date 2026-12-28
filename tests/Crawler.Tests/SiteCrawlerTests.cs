using Crawler.Domain;

namespace Crawler.Tests;

/// <summary>Crawls a pretend site, so these tests need no network or database.</summary>
public class SiteCrawlerTests : IPageFetcher, ICrawlStore
{
    private const string Site = "https://example.com";

    private readonly Dictionary<string, FetchResult> _site = [];
    private readonly List<string> _requests = [];
    private readonly List<CrawledPage> _saved = [];
    private int _failAfterRequests = int.MaxValue;

    [Fact]
    public async Task Visits_pages_level_by_level()
    {
        AddPage("/", "/a", "/b");
        AddPage("/a", "/a1");
        AddPage("/b", "/b1");
        AddPage("/a1");
        AddPage("/b1");

        Assert.Null((await CrawlAsync()).FailureReason);

        Assert.Equal(["/", "/a", "/b", "/a1", "/b1"], Requests());
        Assert.Equal([0, 1, 1, 2, 2], _saved.Select(page => page.Depth));
        Assert.Equal(Saved("/a").Id, Saved("/a1").ParentPageId);
        Assert.Null(Saved("/").ParentPageId);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    public async Task Stops_at_the_chosen_depth(int maxDepth, int expectedPages)
    {
        AddPage("/", "/1");
        AddPage("/1", "/2");
        AddPage("/2", "/3");
        AddPage("/3");

        await CrawlAsync(maxDepth);

        Assert.Equal(expectedPages, _saved.Count);
        Assert.Equal(1, _saved.Last().TotalLinkCount);
    }

    [Fact]
    public async Task Visits_each_page_once_even_when_pages_link_in_a_circle()
    {
        AddPage("/", "/a", "/#top", "/");
        AddPage("/a", "/", "/a", "/b#x", "/b");
        AddPage("/b", "/a", "/");

        await CrawlAsync(maxDepth: 5);

        Assert.Equal(["/", "/a", "/b"], Requests());
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    public async Task Stops_at_the_page_limit_and_says_if_pages_were_left(int maxPages, bool expectedLimitReached)
    {
        AddPage("/", "/a", "/b", "/");
        AddPage("/a", "/b", "/");
        AddPage("/b", "/a");

        var result = await CrawlAsync(maxPages: maxPages);

        Assert.Equal(Math.Min(maxPages, 3), _saved.Count);
        Assert.Equal(_saved.Count, _requests.Count);
        Assert.Equal(expectedLimitReached, result.PageLimitReached);
    }

    [Fact]
    public async Task Other_sites_are_saved_and_counted_but_never_visited()
    {
        AddPage("/", "/a", "https://other.com/", "https://blog.example.com/");
        AddPage("/a");

        await CrawlAsync();

        Assert.Equal(["/", "/a"], Requests());
        Assert.Equal(1.0 / 3, Saved("/").DomainLinkRatio);
        Assert.Equal(
            [Site + "/a", "https://other.com/", "https://blog.example.com/"],
            Saved("/").Edges.OrderBy(edge => edge.Position).Select(edge => edge.TargetUrl));
    }

    [Fact]
    public async Task One_broken_page_does_not_stop_the_crawl()
    {
        AddPage("/", "/broken", "/file.pdf", "/ok");
        _site[Site + "/file.pdf"] = new FetchResult(FetchOutcome.NotHtml);
        AddPage("/ok");

        Assert.Null((await CrawlAsync()).FailureReason);

        Assert.Equal(PageStatus.Failed, Saved("/broken").Status);
        Assert.Equal("Status 404.", Saved("/broken").StatusReason);
        Assert.Equal(PageStatus.Skipped, Saved("/file.pdf").Status);
        Assert.Equal(PageStatus.Crawled, Saved("/ok").Status);
    }

    [Fact]
    public async Task A_broken_starting_page_fails_the_crawl()
    {
        var reason = (await CrawlAsync()).FailureReason;

        Assert.Equal("The starting page could not be crawled. Status 404.", reason);
    }

    [Fact]
    public async Task A_starting_page_that_redirects_to_another_site_fails_the_crawl()
    {
        AddRedirect("/", "https://new.com/");

        var reason = (await CrawlAsync()).FailureReason;

        Assert.Contains("another site: https://new.com/", reason);
        Assert.Equal(["/"], Requests());
    }

    [Fact]
    public async Task A_starting_page_may_redirect_to_www()
    {
        AddRedirect("/", "https://www.example.com/home/");
        _site["https://www.example.com/home/"] = Html("a", "https://example.com/b");
        _site["https://www.example.com/home/a"] = Html();
        AddPage("/b");

        Assert.Null((await CrawlAsync()).FailureReason);

        Assert.Equal("https://www.example.com/home/", Saved("/").RedirectedToUrl);
        Assert.Equal(1, Saved("/").DomainLinkRatio);
        Assert.Contains(_saved, page => page.Url == "https://www.example.com/home/a");
        Assert.Equal(3, _saved.Count);
    }

    [Fact]
    public async Task Two_addresses_for_the_same_page_are_crawled_once()
    {
        AddPage("/", "/old", "/older", "/new");
        AddRedirect("/old", Site + "/new");
        AddRedirect("/older", Site + "/new");
        AddPage("/new", "/x");
        AddPage("/x");

        await CrawlAsync();

        Assert.Single(_requests, url => url == Site + "/new");
        Assert.Equal(PageStatus.Crawled, Saved("/old").Status);
        Assert.Equal(PageStatus.Skipped, Saved("/older").Status);
    }

    [Fact]
    public async Task Redirects_that_go_in_a_circle_stop()
    {
        AddPage("/", "/a");
        AddRedirect("/a", Site + "/b");
        AddRedirect("/b", Site + "/a");

        Assert.Null((await CrawlAsync()).FailureReason);

        Assert.Equal(["/", "/a", "/b"], Requests());
    }

    [Fact]
    public async Task Redirects_that_never_end_stop()
    {
        AddPage("/", "/r0");
        for (var i = 0; i < 50; i++)
        {
            AddRedirect($"/r{i}", $"{Site}/r{i + 1}");
        }

        Assert.Null((await CrawlAsync()).FailureReason);

        Assert.Equal(PageStatus.Failed, Saved("/r0").Status);
        Assert.Contains("too many times", Saved("/r0").StatusReason);
    }

    [Fact]
    public async Task An_interrupted_crawl_resumes_to_the_same_result_wherever_it_stopped()
    {
        AddPage("/", "/a", "/old", "/file", "/broken", "/b");
        AddPage("/a", "/", "/a1", "/new", "/old");
        AddRedirect("/old", Site + "/moved");
        AddRedirect("/moved", Site + "/new");
        AddPage("/new", "/n1", "/a");
        _site[Site + "/file"] = new FetchResult(FetchOutcome.NotHtml);
        AddPage("/b", "/b1", "/n1", "/b2");
        AddPage("/a1");
        AddPage("/n1");
        AddPage("/b1");
        AddPage("/b2");

        await CrawlAsync(maxPages: 9);
        var expectedPages = Describe(_saved);
        var expectedRequests = _requests.Count;
        Assert.Equal(9, expectedPages.Count);

        for (var stopAfter = 0; stopAfter < expectedRequests; stopAfter++)
        {
            _saved.Clear();
            _requests.Clear();
            _failAfterRequests = stopAfter;
            await Assert.ThrowsAsync<InvalidOperationException>(() => CrawlAsync(maxPages: 9));
            var savedBeforeStopping = _saved.Select(page => page.Url).ToList();

            _requests.Clear();
            _failAfterRequests = int.MaxValue;
            Assert.Null((await CrawlAsync(maxPages: 9)).FailureReason);

            Assert.Equal(expectedPages, Describe(_saved));
            Assert.Empty(_requests.Intersect(savedBeforeStopping));
        }
    }

    Task<IReadOnlyList<CrawledPage>> ICrawlStore.LoadPagesAsync(Guid jobId, CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<CrawledPage>>(_saved.ToList());
    }

    Task<FetchResult> IPageFetcher.FetchAsync(Uri url, CancellationToken cancellationToken)
    {
        if (_requests.Count >= _failAfterRequests)
        {
            throw new InvalidOperationException("The worker stopped here.");
        }

        _requests.Add(url.AbsoluteUri);
        var notFound = new FetchResult(FetchOutcome.Failed, Error: "Status 404.");
        return Task.FromResult(_site.GetValueOrDefault(url.AbsoluteUri, notFound));
    }

    public Task<bool> IsCanceledAsync(Guid jobId, CancellationToken cancellationToken) => Task.FromResult(false);

    Task<CrawledPage> ICrawlStore.SavePageAsync(CrawledPage page, CancellationToken cancellationToken)
    {
        _saved.Add(page);
        page.Id = _saved.Count;
        return Task.FromResult(page);
    }

    private Task<CrawlResult> CrawlAsync(int maxDepth = 2, int maxPages = 200)
    {
        var job = new CrawlJob { Id = Guid.NewGuid(), Url = Site + "/", MaxDepth = maxDepth };
        return new SiteCrawler(this, this).CrawlAsync(job, maxPages, CancellationToken.None);
    }

    private void AddPage(string path, params string[] links) => _site[Site + path] = Html(links);

    private void AddRedirect(string path, string target)
    {
        _site[Site + path] = new FetchResult(FetchOutcome.Redirect, RedirectUrl: target);
    }

    private static FetchResult Html(params string[] links)
    {
        return new FetchResult(FetchOutcome.Html, string.Concat(links.Select(link => $"<a href='{link}'>link</a>")));
    }

    private static List<string> Describe(IEnumerable<CrawledPage> pages)
    {
        return pages.Select(page => $"{page.Id} {page.Url} {page.Depth} {page.ParentPageId} {page.Status}").ToList();
    }

    private IEnumerable<string> Requests() => _requests.Select(url => url.Replace(Site, ""));

    private CrawledPage Saved(string path) => Assert.Single(_saved, page => page.Url == Site + path);
}
