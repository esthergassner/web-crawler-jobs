using Crawler.Domain;
using Crawler.Infrastructure.Database;
using Crawler.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Api.Jobs;

public class JobService(CrawlerDbContext db, CrawlRequestPublisher publisher, ILogger<JobService> logger)
{
    /// <summary>
    /// Saves a job and queues it. Returns null if it couldn't be queued.
    /// Takes no cancellation token on purpose: if the user closes the browser between the two steps,
    /// stopping there would leave a job that never runs.
    /// </summary>
    public async Task<Guid?> CreateAsync(string url, int maxDepth)
    {
        var job = new CrawlJob
        {
            Id = Guid.NewGuid(),
            Url = url,
            MaxDepth = maxDepth,
            Status = JobStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        try
        {
            await publisher.PublishAsync(new CrawlRequested(Guid.NewGuid(), job.Id, job.CreatedAt));
        }
        catch (Exception error)
        {
            logger.LogError(error, "Could not queue job {JobId}", job.Id);
            await MarkAsNotQueuedAsync(job.Id);
            return null;
        }

        logger.LogInformation("Queued job {JobId} for {Url}", job.Id, job.Url);
        return job.Id;
    }

    public Task<JobDetails?> GetAsync(Guid jobId, CancellationToken cancellationToken)
    {
        return db.Jobs
            .Where(job => job.Id == jobId)
            .Select(job => new JobDetails(
                job.Id,
                job.Url,
                job.MaxDepth,
                job.Status,
                job.CreatedAt,
                job.StartedAt,
                job.CompletedAt,
                job.FailureReason,
                job.PageLimitReached,
                db.Pages.Count(page => page.JobId == job.Id && page.Status == PageStatus.Crawled),
                db.Pages.Count(page => page.JobId == job.Id && page.Status == PageStatus.Failed),
                db.Pages.Count(page => page.JobId == job.Id && page.Status == PageStatus.Skipped)))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>Returns false if the job is unknown or has already finished. The worker stops before its next page.</summary>
    public async Task<bool> TryCancelAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var updatedRows = await db.Jobs
            .Where(job => job.Id == jobId && (job.Status == JobStatus.Pending || job.Status == JobStatus.Running))
            .ExecuteUpdateAsync(job => job
                .SetProperty(j => j.Status, JobStatus.Canceled)
                .SetProperty(j => j.CompletedAt, DateTimeOffset.UtcNow), cancellationToken);
        return updatedRows == 1;
    }

    public async Task<JobTree?> GetTreeAsync(Guid jobId, CancellationToken cancellationToken)
    {
        if (!await db.Jobs.AnyAsync(job => job.Id == jobId, cancellationToken))
        {
            return null;
        }

        var pages = await db.Pages
            .AsNoTracking()
            .Where(page => page.JobId == jobId && page.Status != PageStatus.Skipped)
            .OrderBy(page => page.Id)
            .ToListAsync(cancellationToken);

        return new JobTree(jobId, PageTree.Build(pages));
    }

    public async Task<JobList> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var totalCount = await db.Jobs.CountAsync(cancellationToken);
        var items = await db.Jobs
            .OrderByDescending(job => job.CreatedAt)
            .ThenByDescending(job => job.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(job => new JobListItem(
                job.Id, job.Url, job.Status, job.CreatedAt, job.StartedAt, job.CompletedAt))
            .ToListAsync(cancellationToken);

        return new JobList(items, page, pageSize, totalCount);
    }

    // Without a confirmation we can't be sure the message was lost: it may still arrive.
    // Only a Pending job is changed, in case the worker has already started it.
    private Task MarkAsNotQueuedAsync(Guid jobId)
    {
        return db.Jobs
            .Where(job => job.Id == jobId && job.Status == JobStatus.Pending)
            .ExecuteUpdateAsync(job => job
                .SetProperty(j => j.Status, JobStatus.Failed)
                .SetProperty(j => j.FailureReason, "The job could not be queued. Please start a new crawl.")
                .SetProperty(j => j.CompletedAt, DateTimeOffset.UtcNow));
    }
}
