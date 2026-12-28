using Crawler.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Crawler.Infrastructure.Database;

/// <summary>What the worker reads and writes while it runs a job.</summary>
public class CrawlStore(CrawlerDbContext db) : ICrawlStore
{
    public Task<CrawlJob?> FindJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        return db.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
    }

    /// <summary>
    /// Marks a job as Running. Returns false if it has already finished or been canceled.
    /// A job that is already Running may start again, because the worker may have crashed during it.
    /// </summary>
    public async Task<bool> TryStartJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var updatedRows = await db.Jobs
            .Where(job => job.Id == jobId && (job.Status == JobStatus.Pending || job.Status == JobStatus.Running))
            .ExecuteUpdateAsync(job => job
                .SetProperty(j => j.Status, JobStatus.Running)
                .SetProperty(j => j.StartedAt, j => j.StartedAt ?? DateTimeOffset.UtcNow), cancellationToken);
        return updatedRows == 1;
    }

    /// <summary>
    /// Marks a job as Completed, or as Failed when there is a reason. Returns false, changing nothing,
    /// if the job is no longer Running, for example because it was canceled.
    /// </summary>
    public async Task<bool> TryFinishJobAsync(Guid jobId, string? failureReason, CancellationToken cancellationToken)
    {
        var status = failureReason is null ? JobStatus.Completed : JobStatus.Failed;
        var updatedRows = await db.Jobs
            .Where(job => job.Id == jobId && job.Status == JobStatus.Running)
            .ExecuteUpdateAsync(job => job
                .SetProperty(j => j.Status, status)
                .SetProperty(j => j.FailureReason, failureReason)
                .SetProperty(j => j.CompletedAt, DateTimeOffset.UtcNow), cancellationToken);
        return updatedRows == 1;
    }

    public async Task SavePageAsync(CrawledPage page, CancellationToken cancellationToken)
    {
        db.Pages.Add(page);
        try
        {
            // The page and its links are saved together or not at all.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (IsDuplicate(error))
        {
            // Another worker has saved this page for the same job, so use that one.
            page.Id = await db.Pages
                .Where(saved => saved.JobId == page.JobId && saved.Url == page.Url)
                .Select(saved => saved.Id)
                .SingleAsync(cancellationToken);
        }
        finally
        {
            // Otherwise EF Core would keep every page and link of the job in memory.
            db.ChangeTracker.Clear();
        }
    }

    private static bool IsDuplicate(DbUpdateException error)
    {
        return error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    }
}
