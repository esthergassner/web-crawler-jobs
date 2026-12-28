using Crawler.Domain;
using Crawler.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Crawler.Tests;

public class DatabaseTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>
{
    private const string Home = "https://example.com/";

    [Fact]
    public async Task A_job_with_pages_and_edges_can_be_saved_and_read_back()
    {
        var jobId = await AddJobAsync();
        await using (var db = database.CreateContext())
        {
            var home = NewPage(jobId, Home);
            home.DomainLinkRatio = 0.5;
            home.Edges.Add(new PageEdge { TargetUrl = Home + "about", IsInternal = true, Position = 0 });
            home.Edges.Add(new PageEdge { TargetUrl = "https://other.com/", IsInternal = false, Position = 1 });
            db.Pages.Add(home);
            await db.SaveChangesAsync();

            var about = NewPage(jobId, Home + "about");
            about.ParentPageId = home.Id;
            db.Pages.Add(about);
            await db.SaveChangesAsync();
        }

        await using var readDb = database.CreateContext();
        var job = await readDb.Jobs.SingleAsync(j => j.Id == jobId);
        var pages = await readDb.Pages.Include(p => p.Edges).Where(p => p.JobId == jobId).OrderBy(p => p.Id).ToListAsync();

        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Equal(2, pages.Count);
        Assert.Equal(0.5, pages[0].DomainLinkRatio);
        Assert.Equal(2, pages[0].Edges.Count);
        Assert.Equal(pages[0].Id, pages[1].ParentPageId);
    }

    [Fact]
    public async Task The_same_address_cannot_be_saved_twice_in_one_job()
    {
        var jobId = await AddJobAsync();
        await SavePageAsync(jobId, Home);

        await AssertDuplicateIsRejectedAsync(() => SavePageAsync(jobId, Home));
    }

    [Fact]
    public async Task Two_jobs_can_crawl_the_same_address()
    {
        await SavePageAsync(await AddJobAsync(), Home);
        await SavePageAsync(await AddJobAsync(), Home);
    }

    [Fact]
    public async Task The_same_link_cannot_be_saved_twice_for_one_page()
    {
        var pageId = await SavePageAsync(await AddJobAsync(), Home);
        await SaveEdgeAsync(pageId);

        await AssertDuplicateIsRejectedAsync(() => SaveEdgeAsync(pageId));
    }

    [Fact]
    public async Task An_address_of_the_maximum_length_fits_in_the_unique_indexes()
    {
        // Random text, because PostgreSQL compresses repeated text and would hide the limit.
        var random = new Random(1);
        var tail = string.Concat(Enumerable.Range(0, UrlRules.MaxLength - Home.Length)
            .Select(_ => (char)random.Next('a', 'z' + 1)));

        await SavePageAsync(await AddJobAsync(), Home + tail);
    }

    [Fact]
    public async Task A_resumed_crawl_reads_internal_links_in_their_order_on_the_page()
    {
        var jobId = await AddJobAsync();
        await using (var db = database.CreateContext())
        {
            var home = NewPage(jobId, Home);
            home.Edges.Add(new PageEdge { TargetUrl = Home + "c", IsInternal = true, Position = 0 });
            home.Edges.Add(new PageEdge { TargetUrl = "https://other.com/", IsInternal = false, Position = 1 });
            home.Edges.Add(new PageEdge { TargetUrl = Home + "a", IsInternal = true, Position = 2 });
            home.Edges.Add(new PageEdge { TargetUrl = Home + "b", IsInternal = true, Position = 3 });
            db.Pages.Add(home);
            await db.SaveChangesAsync();
        }

        await using var readDb = database.CreateContext();
        var store = new CrawlStore(readDb, NullLogger<CrawlStore>.Instance);
        var pages = await store.LoadPagesAsync(jobId, CancellationToken.None);

        string[] expected = [Home + "c", Home + "a", Home + "b"];
        Assert.Equal(expected, pages.Single().Edges.Select(edge => edge.TargetUrl));
    }

    private static async Task AssertDuplicateIsRejectedAsync(Func<Task> save)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(save);
        var databaseError = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, databaseError.SqlState);
    }

    private async Task<Guid> AddJobAsync()
    {
        await using var db = database.CreateContext();
        var job = new CrawlJob { Id = Guid.NewGuid(), Url = Home, MaxDepth = 2, CreatedAt = DateTimeOffset.UtcNow };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task<long> SavePageAsync(Guid jobId, string url)
    {
        await using var db = database.CreateContext();
        var page = NewPage(jobId, url);
        db.Pages.Add(page);
        await db.SaveChangesAsync();
        return page.Id;
    }

    private async Task SaveEdgeAsync(long pageId)
    {
        await using var db = database.CreateContext();
        db.Edges.Add(new PageEdge { PageId = pageId, TargetUrl = Home + "about", IsInternal = true });
        await db.SaveChangesAsync();
    }

    private static CrawledPage NewPage(Guid jobId, string url) => new() { JobId = jobId, Url = url };
}
