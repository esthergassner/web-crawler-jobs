using Crawler.Domain;

namespace Crawler.Tests;

/// <summary>Crawls a pretend site where every download takes a different time.</summary>
public class DownloadsAheadTests : IPageFetcher, ICrawlStore
{
    private const string Home = "https://example.com/";

    private readonly List<string> _saved = [];
    private int _running;
    private int _mostAtOnce;
    private int _canceled;
    private bool _failToSave;

    [Fact]
    public async Task Five_pages_are_downloaded_at_once_but_saved_in_order()
    {
        await CrawlAsync();

        Assert.Equal(5, _mostAtOnce);
        Assert.Equal(Enumerable.Range(1, 20).Select(i => $"{Home}{i}").Prepend(Home), _saved);
    }

    [Fact]
    public async Task Downloads_that_are_still_running_stop_when_the_crawl_is_interrupted()
    {
        _failToSave = true;

        await Assert.ThrowsAsync<InvalidOperationException>(CrawlAsync);

        Assert.Equal(0, _running);
        Assert.Equal(4, _canceled);
    }

    public async Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
    {
        var running = Interlocked.Increment(ref _running);
        lock (_saved)
        {
            _mostAtOnce = Math.Max(_mostAtOnce, running);
        }

        try
        {
            await Task.Delay(AnswerTime(url), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _canceled);
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }

        var links = url.AbsolutePath == "/" ? Enumerable.Range(1, 20).Select(i => $"<a href='/{i}'>link</a>") : [];
        return new FetchResult(FetchOutcome.Html, string.Concat(links));
    }

    public Task<IReadOnlyList<CrawledPage>> LoadPagesAsync(Guid jobId, CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<CrawledPage>>([]);
    }

    public Task<bool> IsCanceledAsync(Guid jobId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<CrawledPage> SavePageAsync(CrawledPage page, CancellationToken cancellationToken)
    {
        if (_failToSave && page.Url != Home)
        {
            throw new InvalidOperationException("The database is down.");
        }

        _saved.Add(page.Url);
        page.Id = _saved.Count;
        return Task.FromResult(page);
    }

    private TimeSpan AnswerTime(Uri url)
    {
        if (url.AbsolutePath == "/")
        {
            return TimeSpan.FromMilliseconds(20);
        }

        var number = int.Parse(url.AbsolutePath[1..]);
        if (_failToSave && number > 1)
        {
            return TimeSpan.FromMinutes(1); // Still running when saving page 1 fails.
        }

        // Later pages answer sooner, so saving pages as they arrive would mix up their order.
        return TimeSpan.FromMilliseconds(20 + (20 - number) * 10);
    }

    private Task<CrawlResult> CrawlAsync()
    {
        var job = new CrawlJob { Id = Guid.NewGuid(), Url = Home, MaxDepth = 1 };
        return new SiteCrawler(this, this).CrawlAsync(job, maxPages: 200, CancellationToken.None);
    }
}
