using System.ComponentModel.DataAnnotations;
using Crawler.Domain;

namespace Crawler.Api.Jobs;

public record CreateJobRequest(
    string? Url,
    [Range(0, 5, ErrorMessage = "Depth must be between 0 and 5.")] int? MaxDepth);

public record CreateJobResponse(Guid JobId);

public record JobDetails(
    Guid JobId,
    string Url,
    int MaxDepth,
    JobStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? FailureReason,
    bool PageLimitReached,
    int PagesCrawled,
    int PagesFailed,
    int PagesSkipped);

public record JobListItem(
    Guid JobId,
    string Url,
    JobStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt);

public record JobList(IReadOnlyList<JobListItem> Items, int Page, int PageSize, int TotalCount);

/// <summary>Root is null until the starting page has been visited.</summary>
public record JobTree(Guid JobId, PageNode? Root);

public record PageNode(
    string Url,
    int Depth,
    PageStatus Status,
    string? StatusReason,
    int InternalLinkCount,
    int TotalLinkCount,
    double DomainLinkRatio,
    IReadOnlyList<PageNode> Children);
