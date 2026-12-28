namespace Crawler.Infrastructure.Fetching;

public record FetchLimits
{
    /// <summary>The longest one attempt may take, including downloading the page.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    public int Retries { get; init; } = 2;

    /// <summary>The wait before the first retry. It doubles for the next one.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    public int MaxPageBytes { get; init; } = 2 * 1024 * 1024;

    /// <summary>Off by default, so that users can't reach internal services through the crawler.</summary>
    public bool AllowPrivateAddresses { get; init; }
}
