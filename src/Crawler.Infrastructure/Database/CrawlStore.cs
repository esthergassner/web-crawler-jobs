using Crawler.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Crawler.Infrastructure.Database;

/// <summary>What the worker reads and writes while it runs a job.</summary>
public class CrawlStore(CrawlerDbContext db, ILogger<CrawlStore> logger) : ICrawlStore
{
    public Task<CrawlJob?> FindJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        return db.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
    }

    /// <summary>
    /// Marks a job as Running and counts the attempt. Returns false if it has already finished or been canceled.
    /// A job that is already Running may start again, because the worker may have crashed during it.
    /// </summary>
    public async Task<bool> TryStartJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var updatedRows = await db.Jobs
            .Where(job => job.Id == jobId && (job.Status == JobStatus.Pending || job.Status == JobStatus.Running))
            .ExecuteUpdateAsync(job => job
                .SetProperty(j => j.Status, JobStatus.Running)
                .SetProperty(j => j.Attempts, j => j.Attempts + 1)
                .SetProperty(j => j.StartedAt, j => j.StartedAt ?? DateTimeOffset.UtcNow), cancellationToken);
        return updatedRows == 1;
    }

    /// <summary>
    /// Marks a job as Completed, or as Failed when there is a reason. Returns false, changing nothing,
    /// if the job is no longer Running, for example because it was canceled.
    /// </summary>
    public async Task<bool> TryFinishJobAsync(Guid jobId, CrawlResult result, CancellationToken cancellationToken)
    {
        var status = result.FailureReason is null ? JobStatus.Completed : JobStatus.Failed;
        var updatedRows = await db.Jobs
            .Where(job => job.Id == jobId && job.Status == JobStatus.Running)
            .ExecuteUpdateAsync(job => job
                .SetProperty(j => j.Status, status)
                .SetProperty(j => j.FailureReason, result.FailureReason)
                .SetProperty(j => j.PageLimitReached, result.PageLimitReached)
                .SetProperty(j => j.CompletedAt, DateTimeOffset.UtcNow), cancellationToken);
        return updatedRows == 1;
    }

    public Task<bool> IsCanceledAsync(Guid jobId, CancellationToken cancellationToken)
    {
        return db.Jobs.AnyAsync(job => job.Id == jobId && job.Status == JobStatus.Canceled, cancellationToken);
    }

    public async Task<IReadOnlyList<CrawledPage>> LoadPagesAsync(Guid jobId, CancellationToken cancellationToken)
    {
        return await PagesWithInternalLinks()
            .Where(page => page.JobId == jobId)
            .ToListAsync(cancellationToken);
    }

    public async Task<CrawledPage> SavePageAsync(CrawledPage page, CancellationToken cancellationToken)
    {
        db.Pages.Add(page);
        try
        {
            // The page and its links are saved together or not at all.
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation(
                "Saved page {Url} at depth {Depth} as {PageStatus}. {StatusReason}",
                page.Url, page.Depth, page.Status, page.StatusReason);
            return page;
        }
        catch (DbUpdateException error) when (IsDuplicate(error))
        {
            // The other worker may have got a different result, so continue from what was saved.
            return await PagesWithInternalLinks()
                .SingleAsync(saved => saved.JobId == page.JobId && saved.Url == page.Url, cancellationToken);
        }
        finally
        {
            // Otherwise EF Core would keep every page and link of the job in memory.
            db.ChangeTracker.Clear();
        }
    }

    private IQueryable<CrawledPage> PagesWithInternalLinks()
    {
        return db.Pages
            .AsNoTracking()
            .Include(page => page.Edges.Where(edge => edge.IsInternal).OrderBy(edge => edge.Position));
    }

    private static bool IsDuplicate(DbUpdateException error)
    {
        return error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    }
}
