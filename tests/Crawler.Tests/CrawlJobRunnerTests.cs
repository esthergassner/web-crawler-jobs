using Crawler.Domain;
using Crawler.Infrastructure.Database;
using Crawler.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Crawler.Tests;

/// <summary>Runs jobs on a pretend site, saving to a real PostgreSQL.</summary>
public class CrawlJobRunnerTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IPageFetcher
{
    private const string Home = "https://example.com/";

    private readonly Dictionary<string, string> _pages = new()
    {
        [Home] = "<a href='/a'></a><a href='/b'></a><a href='https://other.com/'></a>",
        [Home + "a"] = "<a href='/'></a><a href='/b'></a>",
        [Home + "b"] = "",
    };

    private readonly List<string> _requests = [];
    private Func<CancellationToken, Task> _beforeFetch = _ => Task.CompletedTask;

    [Fact]
    public async Task A_job_is_crawled_saved_and_completed()
    {
        var jobId = await AddJobAsync(JobStatus.Pending);

        Assert.Equal(RunResult.Finished, await RunAsync(jobId));

        await using var db = database.CreateContext();
        var job = await db.Jobs.SingleAsync(j => j.Id == jobId);
        var pages = await db.Pages.Include(p => p.Edges).Where(p => p.JobId == jobId).OrderBy(p => p.Id).ToListAsync();

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.NotNull(job.StartedAt);
        Assert.True(job.CompletedAt >= job.StartedAt);
        Assert.Null(job.FailureReason);
        Assert.Equal(1, job.Attempts);

        Assert.Equal([Home, Home + "a", Home + "b"], pages.Select(p => p.Url));
        Assert.Equal([3, 2, 0], pages.Select(p => p.Edges.Count));
        Assert.Equal([null, pages[0].Id, pages[0].Id], pages.Select(p => p.ParentPageId));
        Assert.Equal(2.0 / 3, pages[0].DomainLinkRatio);
    }

    [Fact]
    public async Task A_job_whose_starting_page_is_broken_fails_with_the_reason()
    {
        _pages.Clear();
        var jobId = await AddJobAsync(JobStatus.Pending);

        await RunAsync(jobId);

        var job = await GetJobAsync(jobId);
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Contains("Not found.", job.FailureReason);
        Assert.NotNull(job.CompletedAt);
    }

    [Theory]
    [InlineData(JobStatus.Completed)]
    [InlineData(JobStatus.Failed)]
    [InlineData(JobStatus.Canceled)]
    public async Task A_message_for_a_finished_job_changes_nothing(JobStatus status)
    {
        var jobId = await AddJobAsync(status);

        Assert.Equal(RunResult.Finished, await RunAsync(jobId));

        Assert.Equal(status, (await GetJobAsync(jobId)).Status);
        Assert.Equal(0, await CountPagesAsync(jobId));
    }

    [Fact]
    public async Task An_unknown_job_is_reported()
    {
        Assert.Equal(RunResult.UnknownJob, await RunAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task A_job_canceled_during_the_crawl_stops_and_stays_canceled()
    {
        var jobId = await AddJobAsync(JobStatus.Pending);
        _beforeFetch = async _ =>
        {
            await using var db = database.CreateContext();
            await db.Jobs.Where(j => j.Id == jobId)
                .ExecuteUpdateAsync(job => job.SetProperty(j => j.Status, JobStatus.Canceled));
        };

        await RunAsync(jobId);

        Assert.Equal(JobStatus.Canceled, (await GetJobAsync(jobId)).Status);
        await using var readDb = database.CreateContext();
        Assert.Equal(1, await readDb.Pages.CountAsync(page => page.JobId == jobId));
    }

    [Fact]
    public async Task Two_workers_running_the_same_job_save_each_page_once()
    {
        var jobId = await AddJobAsync(JobStatus.Pending);
        _beforeFetch = _ => Task.Delay(20);

        await Task.WhenAll(RunAsync(jobId), RunAsync(jobId), RunAsync(jobId));

        await using var db = database.CreateContext();
        var pages = await db.Pages.Include(p => p.Edges).Where(p => p.JobId == jobId).ToListAsync();
        Assert.Equal(JobStatus.Completed, (await GetJobAsync(jobId)).Status);
        Assert.Equal(3, pages.Count);
        Assert.Equal(5, pages.Sum(p => p.Edges.Count));
    }

    [Fact]
    public async Task An_interrupted_job_continues_without_downloading_saved_pages_again()
    {
        var jobId = await AddJobAsync(JobStatus.Pending);
        _beforeFetch = _ => _requests.Count == 3 ? throw new InvalidOperationException("Stopped.") : Task.CompletedTask;
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(jobId));
        Assert.Equal(2, await CountPagesAsync(jobId));
        var startedAt = (await GetJobAsync(jobId)).StartedAt;

        _requests.Clear();
        _beforeFetch = _ => Task.CompletedTask;
        await RunAsync(jobId);

        var job = await GetJobAsync(jobId);
        Assert.Equal([Home + "b"], _requests);
        Assert.Equal(3, await CountPagesAsync(jobId));
        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal(startedAt, job.StartedAt);
    }

    [Fact]
    public async Task A_page_already_saved_with_another_result_is_not_mixed_with_the_new_one()
    {
        // As if a worker saved a failed starting page and crashed, and the site has since recovered.
        var jobId = await AddJobAsync(JobStatus.Running);
        await using (var db = database.CreateContext())
        {
            db.Pages.Add(new CrawledPage
            {
                JobId = jobId, Url = Home, Status = PageStatus.Failed, StatusReason = "It was down.",
            });
            await db.SaveChangesAsync();
        }

        await RunAsync(jobId);

        var job = await GetJobAsync(jobId);
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Contains("It was down.", job.FailureReason);
        Assert.Equal(1, await CountPagesAsync(jobId));
    }

    [Fact]
    public async Task A_job_that_keeps_stopping_unexpectedly_is_given_up_after_5_attempts()
    {
        var jobId = await AddJobAsync(JobStatus.Pending);
        _beforeFetch = _ => throw new InvalidOperationException("Something unexpected.");

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(jobId));
            Assert.Equal(JobStatus.Running, (await GetJobAsync(jobId)).Status);
        }

        Assert.Equal(RunResult.TooManyAttempts, await RunAsync(jobId));
        var job = await GetJobAsync(jobId);
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Contains("5 times", job.FailureReason);
    }

    [Fact]
    public async Task A_crawl_that_takes_too_long_fails()
    {
        var jobId = await AddJobAsync(JobStatus.Pending);
        _beforeFetch = cancellationToken => Task.Delay(Timeout.Infinite, cancellationToken);

        await RunAsync(jobId, new CrawlSettings { TimeLimit = TimeSpan.FromMilliseconds(200) });

        var job = await GetJobAsync(jobId);
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Contains("took longer", job.FailureReason);
    }

    [Fact]
    public async Task Stopping_the_worker_leaves_the_job_running_so_it_can_resume()
    {
        var jobId = await AddJobAsync(JobStatus.Pending);
        using var stopping = new CancellationTokenSource();
        _beforeFetch = cancellationToken =>
        {
            stopping.Cancel();
            return Task.Delay(Timeout.Infinite, cancellationToken);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(jobId, stopping: stopping.Token));

        Assert.Equal(JobStatus.Running, (await GetJobAsync(jobId)).Status);
    }

    async Task<FetchResult> IPageFetcher.FetchAsync(Uri url, CancellationToken cancellationToken)
    {
        lock (_requests)
        {
            _requests.Add(url.AbsoluteUri);
        }

        await _beforeFetch(cancellationToken);
        return _pages.TryGetValue(url.AbsoluteUri, out var html)
            ? new FetchResult(FetchOutcome.Html, html)
            : new FetchResult(FetchOutcome.Failed, Error: "Not found.");
    }

    private async Task<RunResult> RunAsync(Guid jobId, CrawlSettings? settings = null, CancellationToken stopping = default)
    {
        await using var db = database.CreateContext();
        var store = new CrawlStore(db, NullLogger<CrawlStore>.Instance);
        var runner = new CrawlJobRunner(
            store, new SiteCrawler(this, store), settings ?? new CrawlSettings(), NullLogger<CrawlJobRunner>.Instance);
        return await runner.RunAsync(jobId, stopping);
    }

    private async Task<Guid> AddJobAsync(JobStatus status)
    {
        await using var db = database.CreateContext();
        var job = new CrawlJob
        {
            Id = Guid.NewGuid(), Url = Home, MaxDepth = 2, Status = status, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task<CrawlJob> GetJobAsync(Guid jobId)
    {
        await using var db = database.CreateContext();
        return await db.Jobs.SingleAsync(j => j.Id == jobId);
    }

    private async Task<int> CountPagesAsync(Guid jobId)
    {
        await using var db = database.CreateContext();
        return await db.Pages.CountAsync(p => p.JobId == jobId);
    }
}
