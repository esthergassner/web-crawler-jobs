namespace Crawler.Domain;

public interface IPageFetcher
{
    Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken);
}

public enum FetchOutcome
{
    Html,
    NotHtml,
    Failed,
}

/// <summary>
/// The result of downloading one address. FinalUrl differs from the requested address after a redirect.
/// </summary>
public record FetchResult(FetchOutcome Outcome, Uri FinalUrl, string Html = "", string? Error = null);
