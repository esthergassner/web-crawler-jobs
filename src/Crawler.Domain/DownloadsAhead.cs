namespace Crawler.Domain;

/// <summary>Downloads pages in the background before the crawl reaches them, to save waiting time.</summary>
internal sealed class DownloadsAhead(IPageFetcher fetcher, CancellationToken crawlToken) : IAsyncDisposable
{
    private readonly Dictionary<string, Task<FetchResult>> _started = [];
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(crawlToken);

    public void Start(string url)
    {
        if (!_started.ContainsKey(url))
        {
            _started[url] = DownloadAsync(url);
        }
    }

    /// <summary>Returns the page, waiting for it if necessary. Downloads it now if that hasn't started yet.</summary>
    public Task<FetchResult> GetAsync(string url)
    {
        return _started.Remove(url, out var download) ? download : DownloadAsync(url);
    }

    /// <summary>Stops the downloads that are no longer needed, for example after the crawl was interrupted.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();

        // Their results and errors no longer matter.
        Task allStopped = Task.WhenAll(_started.Values);
        await allStopped.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }

    // Being async, it keeps any error until the crawl asks for this page.
    private async Task<FetchResult> DownloadAsync(string url) => await fetcher.FetchAsync(new Uri(url), _stop.Token);
}
