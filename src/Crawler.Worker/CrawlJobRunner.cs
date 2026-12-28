using Crawler.Domain;
using Crawler.Infrastructure.Database;

namespace Crawler.Worker;

public enum RunResult
{
    /// <summary>The job has a final status, now or from before.</summary>
    Finished,
    UnknownJob,
    TooManyAttempts,
}

/// <summary>Runs one job from start to finish.</summary>
public class CrawlJobRunner(
    CrawlStore store, SiteCrawler crawler, CrawlSettings settings, ILogger<CrawlJobRunner> logger)
{
    public async Task<RunResult> RunAsync(Guid jobId, CancellationToken stopping)
    {
        var job = await store.FindJobAsync(jobId, stopping);
        if (job is null)
        {
            return RunResult.UnknownJob;
        }

        // The count is in the database because an attempt that crashes the worker can't report anything.
        if (job.Attempts >= settings.MaxAttempts
            && await store.TryFinishJobAsync(jobId, GaveUp(job.Attempts), stopping))
        {
            logger.LogError("Gave up on job {JobId} after {Attempts} attempts", jobId, job.Attempts);
            return RunResult.TooManyAttempts;
        }

        if (!await store.TryStartJobAsync(jobId, stopping))
        {
            logger.LogInformation("Ignored job {JobId}, which has already finished", jobId);
            return RunResult.Finished;
        }

        logger.LogInformation("Started job {JobId} for {Url}, attempt {Attempt}", jobId, job.Url, job.Attempts + 1);
        var result = await CrawlWithTimeLimitAsync(job, stopping);

        if (!await store.TryFinishJobAsync(jobId, result, stopping))
        {
            logger.LogInformation("Job {JobId} was canceled or finished elsewhere, so its status was kept", jobId);
        }
        else if (result.FailureReason is null)
        {
            logger.LogInformation("Completed job {JobId}", jobId);
        }
        else
        {
            logger.LogWarning("Job {JobId} failed: {FailureReason}", jobId, result.FailureReason);
        }

        return RunResult.Finished;
    }

    private static CrawlResult GaveUp(int attempts) => new($"The crawl stopped unexpectedly {attempts} times.");

    private async Task<CrawlResult> CrawlWithTimeLimitAsync(CrawlJob job, CancellationToken stopping)
    {
        using var timeLimit = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeLimit.CancelAfter(settings.TimeLimit);
        try
        {
            return await crawler.CrawlAsync(job, settings.MaxPagesPerJob, timeLimit.Token);
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            return new CrawlResult($"The crawl took longer than {settings.TimeLimit.TotalMinutes:0} minutes.");
        }
    }
}
