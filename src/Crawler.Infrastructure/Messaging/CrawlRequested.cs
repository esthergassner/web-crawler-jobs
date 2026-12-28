using System.Text.Json;

namespace Crawler.Infrastructure.Messaging;

/// <summary>Asks the worker to crawl a job. The job's details stay in the database.</summary>
public record CrawlRequested(Guid MessageId, Guid JobId, DateTimeOffset CreatedAt)
{
    /// <summary>Writes property names in camelCase, the usual style for JSON.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}
