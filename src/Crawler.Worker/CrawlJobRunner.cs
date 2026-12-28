using Crawler.Domain;
using Crawler.Infrastructure.Database;

namespace Crawler.Worker;

/// <summary>Runs one job from start to finish.</summary>
public class CrawlJobRunner(
    CrawlStore store, SiteCrawler crawler, CrawlSettings settings, ILogger<CrawlJobRunner> logger)
{
    /// <summary>Returns false if the job doesn't exist.</summary>
    public async Task<bool> RunAsync(Guid jobId, CancellationToken stopping)
    {
        var job = await store.FindJobAsync(jobId, stopping);
        if (job is null)
        {
            return false;
        }

        if (!await store.TryStartJobAsync(jobId, stopping))
        {
            logger.LogInformation("Ignored job {JobId}, which has already finished", jobId);
            return true;
        }

        logger.LogInformation("Started job {JobId} for {Url}", jobId, job.Url);
        var failureReason = await CrawlWithTimeLimitAsync(job, stopping);

        if (await store.TryFinishJobAsync(jobId, failureReason, stopping))
        {
            logger.LogInformation("Finished job {JobId}. Failure reason: {FailureReason}", jobId, failureReason ?? "none");
        }

        return true;
    }

    private async Task<string?> CrawlWithTimeLimitAsync(CrawlJob job, CancellationToken stopping)
    {
        using var timeLimit = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeLimit.CancelAfter(settings.TimeLimit);
        try
        {
            return await crawler.CrawlAsync(job, settings.MaxPagesPerJob, timeLimit.Token);
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            return $"The crawl took longer than {settings.TimeLimit.TotalMinutes:0} minutes.";
        }
    }
}
