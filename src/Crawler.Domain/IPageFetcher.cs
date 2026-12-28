namespace Crawler.Domain;

public interface IPageFetcher
{
    Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken);
}

public enum FetchOutcome
{
    Html,
    NotHtml,

    /// <summary>The address points to another one, given in RedirectUrl.</summary>
    Redirect,

    Failed,
}

/// <summary>The result of requesting one address. Redirects are reported, not followed.</summary>
public record FetchResult(FetchOutcome Outcome, string Html = "", string? RedirectUrl = null, string? Error = null);
