using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Crawler.Domain;
using Crawler.Infrastructure.Database;
using Crawler.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Tests;

public class ApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Home = "https://example.com/";
    private static readonly TimeSpan StreamTimeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Creating_a_job_saves_it_and_queues_a_message()
    {
        var response = await api.Client.PostAsJsonAsync("/api/jobs", new { url = "HTTPS://Example.com#top" });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var jobId = (await ReadAsync(response)).GetProperty("jobId").GetGuid();
        Assert.EndsWith($"/api/jobs/{jobId}", response.Headers.Location!.ToString());

        var job = await GetAsync($"/api/jobs/{jobId}");
        Assert.Equal(Home, job.GetProperty("url").GetString());
        Assert.Equal(2, job.GetProperty("maxDepth").GetInt32());
        Assert.Equal("Pending", job.GetProperty("status").GetString());

        await AssertIsQueuedAsync(jobId);
    }

    [Theory]
    [InlineData("""{ "url": "example.com" }""", "http:// or https://")]
    [InlineData("""{ "url": "ftp://example.com" }""", "http:// or https://")]
    [InlineData("""{ "url": "" }""", "http:// or https://")]
    [InlineData("""{ "url": null }""", "http:// or https://")]
    [InlineData("{ }", "http:// or https://")]
    [InlineData("{ }", "2000 characters")]
    [InlineData("""{ "url": "https://example.com", "maxDepth": -1 }""", "between 0 and 5")]
    [InlineData("""{ "url": "https://example.com", "maxDepth": 6 }""", "between 0 and 5")]
    [InlineData("""{ "url": "https://example.com", "maxDepth": "two" }""", "maxDepth")]
    [InlineData("not json", "not valid")]
    public async Task Bad_requests_are_explained(string body, string expectedInError)
    {
        var response = await api.Client.PostAsync(
            "/api/jobs", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadAsStringAsync();
        Assert.Contains(expectedInError, error);
        Assert.DoesNotContain("Crawler.Api", error);
    }

    [Theory]
    [InlineData("null", 2)]
    [InlineData("0", 0)]
    [InlineData("5", 5)]
    public async Task Depth_is_optional_and_can_be_0_to_5(string maxDepth, int expected)
    {
        var body = $$"""{ "url": "https://example.com", "maxDepth": {{maxDepth}} }""";

        var response = await api.Client.PostAsync(
            "/api/jobs", new StringContent(body, Encoding.UTF8, "application/json"));

        var job = await GetAsync(response.Headers.Location!.ToString());
        Assert.Equal(expected, job.GetProperty("maxDepth").GetInt32());
    }

    [Fact]
    public async Task A_job_created_while_rabbitmq_is_down_is_queued_later()
    {
        // The new job's message stays in the database, and the API that can reach RabbitMQ sends it.
        await using var apiWithoutRabbitMq = api.StartApi("amqp://guest:guest@localhost:1");

        var response = await apiWithoutRabbitMq.CreateClient().PostAsJsonAsync("/api/jobs", new { url = Home });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await AssertIsQueuedAsync((await ReadAsync(response)).GetProperty("jobId").GetGuid());
    }

    [Fact]
    public async Task A_message_left_behind_by_a_crash_is_sent_and_then_removed()
    {
        var jobId = await AddJobAsync(DateTimeOffset.UtcNow);
        await using var db = api.CreateContext();
        db.OutboxMessages.Add(new OutboxMessage { MessageId = Guid.NewGuid(), JobId = jobId, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        await AssertIsQueuedAsync(jobId);

        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(jobId, await ReadQueuedJobIdsAsync());
        Assert.False(await db.OutboxMessages.AnyAsync(message => message.JobId == jobId));
    }

    [Fact]
    public async Task Health_depends_on_reaching_rabbitmq_and_the_database()
    {
        await using var apiWithoutRabbitMq = api.StartApi("amqp://guest:guest@localhost:1");

        var healthy = await api.Client.GetAsync("/health");
        var unhealthy = await apiWithoutRabbitMq.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, healthy.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unhealthy.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/tree")]
    [InlineData("/events")]
    public async Task An_unknown_job_is_not_found(string path)
    {
        var response = await api.Client.GetAsync($"/api/jobs/{Guid.NewGuid()}{path}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Pages_are_returned_as_a_tree_and_skipped_ones_are_only_counted()
    {
        var jobId = await AddJobAsync(DateTimeOffset.UtcNow);
        var home = await AddPageAsync(jobId, Home, null, 0);
        var about = await AddPageAsync(jobId, Home + "about", home, 1);
        await AddPageAsync(jobId, Home + "about/team", about, 2);
        await AddPageAsync(jobId, Home + "broken", home, 1, PageStatus.Failed);
        await AddPageAsync(jobId, Home + "guide.pdf", home, 1, PageStatus.Skipped);

        var root = (await GetAsync($"/api/jobs/{jobId}/tree")).GetProperty("root");
        var job = await GetAsync($"/api/jobs/{jobId}");

        Assert.Equal(Home, root.GetProperty("url").GetString());
        Assert.Equal([Home + "about", Home + "broken"], ChildUrls(root));
        Assert.Equal([Home + "about/team"], ChildUrls(root.GetProperty("children")[0]));
        Assert.Equal(3, job.GetProperty("pagesCrawled").GetInt32());
        Assert.Equal(1, job.GetProperty("pagesFailed").GetInt32());
        Assert.Equal(1, job.GetProperty("pagesSkipped").GetInt32());
    }

    [Fact]
    public async Task The_tree_shows_link_counts_ratio_and_the_final_address()
    {
        var jobId = await AddJobAsync(DateTimeOffset.UtcNow);
        await using (var db = api.CreateContext())
        {
            db.Pages.Add(new CrawledPage
            {
                JobId = jobId,
                Url = Home,
                RedirectedToUrl = Home + "start",
                InternalLinkCount = 1,
                TotalLinkCount = 4,
                DomainLinkRatio = 0.25,
            });
            await db.SaveChangesAsync();
        }

        var root = (await GetAsync($"/api/jobs/{jobId}/tree")).GetProperty("root");

        Assert.Equal(Home + "start", root.GetProperty("url").GetString());
        Assert.Equal(1, root.GetProperty("internalLinkCount").GetInt32());
        Assert.Equal(4, root.GetProperty("totalLinkCount").GetInt32());
        Assert.Equal(0.25, root.GetProperty("domainLinkRatio").GetDouble());
    }

    [Theory]
    [InlineData(JobStatus.Pending, HttpStatusCode.NoContent, JobStatus.Canceled)]
    [InlineData(JobStatus.Running, HttpStatusCode.NoContent, JobStatus.Canceled)]
    [InlineData(JobStatus.Completed, HttpStatusCode.Conflict, JobStatus.Completed)]
    [InlineData(JobStatus.Failed, HttpStatusCode.Conflict, JobStatus.Failed)]
    [InlineData(JobStatus.Canceled, HttpStatusCode.Conflict, JobStatus.Canceled)]
    public async Task Only_an_unfinished_job_can_be_canceled(
        JobStatus before, HttpStatusCode expectedAnswer, JobStatus expectedStatus)
    {
        var job = new CrawlJob { Id = Guid.NewGuid(), Url = Home, Status = before, CreatedAt = DateTimeOffset.UtcNow };
        await using (var db = api.CreateContext())
        {
            db.Jobs.Add(job);
            await db.SaveChangesAsync();
        }

        var response = await api.Client.PostAsync($"/api/jobs/{job.Id}/cancel", null);

        Assert.Equal(expectedAnswer, response.StatusCode);
        await using var readDb = api.CreateContext();
        Assert.Equal(expectedStatus, (await readDb.Jobs.SingleAsync(j => j.Id == job.Id)).Status);
    }

    [Fact]
    public async Task An_unknown_job_cannot_be_canceled()
    {
        var response = await api.Client.PostAsync($"/api/jobs/{Guid.NewGuid()}/cancel", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_job_with_no_pages_yet_has_an_empty_tree()
    {
        var jobId = await AddJobAsync(DateTimeOffset.UtcNow);

        var tree = await GetAsync($"/api/jobs/{jobId}/tree");

        Assert.Equal(JsonValueKind.Null, tree.GetProperty("root").ValueKind);
    }

    [Fact]
    public async Task A_finished_job_is_sent_once_and_the_stream_ends()
    {
        var jobId = await AddJobAsync(DateTimeOffset.UtcNow);
        await api.Client.PostAsync($"/api/jobs/{jobId}/cancel", null);

        var response = await api.Client.GetAsync($"/api/jobs/{jobId}/events").WaitAsync(StreamTimeout);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
        var sentJob = Assert.Single(body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal($"data: {await api.Client.GetStringAsync($"/api/jobs/{jobId}")}", sentJob);
    }

    [Fact]
    public async Task Changes_are_sent_while_connected_until_the_job_finishes()
    {
        var jobId = await AddJobAsync(DateTimeOffset.UtcNow);
        using var timeout = new CancellationTokenSource(StreamTimeout);
        await using var stream = await api.Client.GetStreamAsync($"/api/jobs/{jobId}/events", timeout.Token);
        using var reader = new StreamReader(stream);

        var first = await ReadEventAsync(reader, timeout.Token);
        await AddPageAsync(jobId, Home, null, 0);
        var second = await ReadEventAsync(reader, timeout.Token);
        await api.Client.PostAsync($"/api/jobs/{jobId}/cancel", null);
        var third = await ReadEventAsync(reader, timeout.Token);

        Assert.Equal("Pending", first.GetProperty("status").GetString());
        Assert.Equal(1, second.GetProperty("pagesCrawled").GetInt32());
        Assert.Equal("Canceled", third.GetProperty("status").GetString());
        Assert.Null(await reader.ReadLineAsync(timeout.Token));
    }

    [Fact]
    public async Task History_is_paged_with_the_newest_job_first()
    {
        // Dates in the future keep these jobs ahead of any that other tests create.
        var oldest = await AddJobAsync(DateTimeOffset.UtcNow.AddDays(1));
        var newest = await AddJobAsync(DateTimeOffset.UtcNow.AddDays(3));
        var middle = await AddJobAsync(DateTimeOffset.UtcNow.AddDays(2));

        var firstPage = await GetAsync("/api/jobs?page=1&pageSize=2");
        var secondPage = await GetAsync("/api/jobs?page=2&pageSize=2");

        Assert.Equal([newest, middle], JobIds(firstPage));
        Assert.Equal(oldest, JobIds(secondPage)[0]);
        Assert.True(firstPage.GetProperty("totalCount").GetInt32() >= 3);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=2147483647")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    public async Task History_rejects_impossible_pages(string query)
    {
        var response = await api.Client.GetAsync($"/api/jobs?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<JsonElement> GetAsync(string path)
    {
        var response = await api.Client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return await ReadAsync(response);
    }

    private static async Task<JsonElement> ReadEventAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var data = await reader.ReadLineAsync(cancellationToken);
        await reader.ReadLineAsync(cancellationToken); // An empty line ends each event.
        return JsonSerializer.Deserialize<JsonElement>(data!["data: ".Length..]);
    }

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        return response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] ChildUrls(JsonElement node)
    {
        return node.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("url").GetString()!).ToArray();
    }

    private static Guid[] JobIds(JsonElement list)
    {
        return list.GetProperty("items").EnumerateArray().Select(j => j.GetProperty("jobId").GetGuid()).ToArray();
    }

    private async Task AssertIsQueuedAsync(Guid jobId)
    {
        var queued = new List<Guid>();
        for (var attempt = 0; attempt < 50 && !queued.Contains(jobId); attempt++)
        {
            await Task.Delay(100);
            queued.AddRange(await ReadQueuedJobIdsAsync());
        }

        Assert.Single(queued, jobId);
    }

    private async Task<List<Guid>> ReadQueuedJobIdsAsync()
    {
        await using var connection = await api.ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync();
        await CrawlQueues.DeclareAsync(channel, CancellationToken.None);
        var jobIds = new List<Guid>();
        while (await channel.BasicGetAsync(CrawlQueues.Main, autoAck: true) is { } message)
        {
            jobIds.Add(JsonSerializer.Deserialize<CrawlRequested>(message.Body.Span, CrawlRequested.JsonOptions)!.JobId);
        }

        return jobIds;
    }

    private async Task<Guid> AddJobAsync(DateTimeOffset createdAt)
    {
        await using var db = api.CreateContext();
        var job = new CrawlJob { Id = Guid.NewGuid(), Url = Home, CreatedAt = createdAt };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task<long> AddPageAsync(
        Guid jobId, string url, long? parentId, int depth, PageStatus status = PageStatus.Crawled)
    {
        await using var db = api.CreateContext();
        var page = new CrawledPage { JobId = jobId, Url = url, ParentPageId = parentId, Depth = depth, Status = status };
        db.Pages.Add(page);
        await db.SaveChangesAsync();
        return page.Id;
    }
}
