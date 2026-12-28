using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Crawler.Domain;
using Crawler.Infrastructure.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Crawler.Tests;

/// <summary>Runs the real API and worker together, from the web request to the saved result.</summary>
public class WorkerTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task The_html_files_in_the_Site_folder_are_crawled_into_the_right_tree()
    {
        await using var site = await StartSiteAsync();
        await using var worker = api.StartWorker();

        var jobId = await CreateJobAsync(site.Urls.Single());
        var job = await WaitUntilFinishedAsync(jobId);
        var tree = await api.Client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}/tree");

        Assert.Equal("Completed", job.GetProperty("status").GetString());
        Assert.Equal(5, job.GetProperty("pagesCrawled").GetInt32());
        Assert.Equal(1, job.GetProperty("pagesFailed").GetInt32());
        Assert.Equal(1, job.GetProperty("pagesSkipped").GetInt32());

        string[] expectedTree =
        [
            "/ 4/5 0.80 Crawled",
            "  /about.html 2/2 1.00 Crawled",
            "    /team/ada.html 2/3 0.67 Crawled",
            "  /products/ 2/2 1.00 Crawled",
            "    /products/widget.html 0/0 0.00 Crawled",
            "  /missing.html 0/0 0.00 Failed",
        ];
        Assert.Equal(expectedTree, Describe(tree.GetProperty("root")));
    }

    [Fact]
    public async Task Log_lines_written_during_a_crawl_carry_the_job_id()
    {
        var log = new LogRecorder();
        await using var site = await StartSiteAsync();
        await using var worker = api.StartWorker(services => services.AddSingleton<ILoggerProvider>(log));

        var jobId = await CreateJobAsync(site.Urls.Single());
        await WaitUntilFinishedAsync(jobId);

        var savedPages = log.Lines.Where(line => line.Message.StartsWith("Saved page")).ToList();
        Assert.Equal(7, savedPages.Count);
        Assert.All(savedPages, line => Assert.Contains(jobId.ToString(), line.Scope));
    }

    [Fact]
    public async Task The_worker_reports_that_it_is_healthy()
    {
        await using var worker = api.StartWorker();
        var client = worker.CreateClient();

        await WaitForAsync(async () => (await client.GetAsync("/health")).IsSuccessStatusCode ? client : null);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{ "jobId": "00000000-0000-0000-0000-000000000001" }""")]
    public async Task A_message_that_can_never_work_goes_to_the_dead_letter_queue(string body)
    {
        await using var worker = api.StartWorker();
        await using var connection = await api.ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync();
        await CrawlQueues.DeclareAsync(channel, CancellationToken.None);

        await channel.BasicPublishAsync("", CrawlQueues.Main, Encoding.UTF8.GetBytes(body));

        var dead = await WaitForAsync(() => channel.BasicGetAsync(CrawlQueues.Dead, autoAck: true));
        Assert.Equal(body, Encoding.UTF8.GetString(dead.Body.Span));
    }

    [Fact]
    public async Task A_job_that_stops_unexpectedly_is_retried()
    {
        var fetcher = new FetcherThatThrowsOnce();
        await using var worker = api.StartWorker(services => services.AddSingleton<IPageFetcher>(fetcher));

        // The retry comes after 10 seconds.
        var jobId = await CreateJobAsync("https://example.com");
        var job = await WaitUntilFinishedAsync(jobId);

        Assert.Equal("Completed", job.GetProperty("status").GetString());
        await using var db = api.CreateContext();
        Assert.Equal(2, (await db.Jobs.SingleAsync(j => j.Id == jobId)).Attempts);
    }

    [Fact]
    public async Task Losing_the_connection_during_a_crawl_restarts_the_job()
    {
        var fetcher = new FetcherThatHangsOnce();
        await using var worker = api.StartWorker(services => services.AddSingleton<IPageFetcher>(fetcher));
        var jobId = await CreateJobAsync("https://example.com");
        await fetcher.Hanging.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await api.CloseAllRabbitMqConnectionsAsync();

        var job = await WaitUntilFinishedAsync(jobId);
        Assert.Equal("Completed", job.GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_job_that_has_failed_too_often_is_marked_failed_and_its_message_is_dead_lettered()
    {
        var jobId = Guid.NewGuid();
        await using (var db = api.CreateContext())
        {
            db.Jobs.Add(new CrawlJob
            {
                Id = jobId,
                Url = "https://example.com/",
                Status = JobStatus.Running,
                Attempts = 5,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        await using var worker = api.StartWorker();
        await using var connection = await api.ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync();
        await CrawlQueues.DeclareAsync(channel, CancellationToken.None);
        await channel.BasicPublishAsync(
            "", CrawlQueues.Main, Encoding.UTF8.GetBytes($$"""{ "jobId": "{{jobId}}" }"""));

        var dead = await WaitForAsync(() => channel.BasicGetAsync(CrawlQueues.Dead, autoAck: true));
        var job = await WaitUntilFinishedAsync(jobId);

        Assert.Contains(jobId.ToString(), Encoding.UTF8.GetString(dead.Body.Span));
        Assert.Equal("Failed", job.GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_bad_message_does_not_stop_the_next_job()
    {
        await using var site = await StartSiteAsync();
        await using var worker = api.StartWorker();
        await using var connection = await api.ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync();
        await CrawlQueues.DeclareAsync(channel, CancellationToken.None);

        await channel.BasicPublishAsync("", CrawlQueues.Main, "bad"u8.ToArray());
        var job = await WaitUntilFinishedAsync(await CreateJobAsync(site.Urls.Single()));

        Assert.Equal("Completed", job.GetProperty("status").GetString());
        await channel.QueuePurgeAsync(CrawlQueues.Dead);
    }

    [Fact]
    public async Task The_worker_listens_again_after_its_queue_is_deleted()
    {
        await using var site = await StartSiteAsync();
        await using var worker = api.StartWorker();
        await WaitUntilFinishedAsync(await CreateJobAsync(site.Urls.Single()));
        await using var connection = await api.ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync();

        await channel.QueueDeleteAsync(CrawlQueues.Main);

        // Creating a job also creates the queue again.
        var job = await WaitUntilFinishedAsync(await CreateJobAsync(site.Urls.Single()));
        Assert.Equal("Completed", job.GetProperty("status").GetString());
    }

    private class FetcherThatThrowsOnce : IPageFetcher
    {
        private int _calls;

        public Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
        {
            return Interlocked.Increment(ref _calls) == 1
                ? throw new InvalidOperationException("Something unexpected.")
                : Task.FromResult(new FetchResult(FetchOutcome.Html));
        }
    }

    /// <summary>The first download never ends by itself. Only stopping the crawl can end it.</summary>
    private class FetcherThatHangsOnce : IPageFetcher
    {
        public TaskCompletionSource Hanging { get; } = new();

        public async Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
        {
            if (Hanging.TrySetResult())
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return new FetchResult(FetchOutcome.Html);
        }
    }

    private static async Task<WebApplication> StartSiteAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "Site"),
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var site = builder.Build();
        site.UseDefaultFiles();
        site.UseStaticFiles();
        await site.StartAsync();
        return site;
    }

    private static IEnumerable<string> Describe(JsonElement node, string indent = "")
    {
        var path = new Uri(node.GetProperty("url").GetString()!).AbsolutePath;
        var links = $"{node.GetProperty("internalLinkCount")}/{node.GetProperty("totalLinkCount")}";
        var ratio = node.GetProperty("domainLinkRatio").GetDouble().ToString("0.00", CultureInfo.InvariantCulture);
        var children = node.GetProperty("children").EnumerateArray();
        return children
            .SelectMany(child => Describe(child, indent + "  "))
            .Prepend($"{indent}{path} {links} {ratio} {node.GetProperty("status")}");
    }

    private async Task<Guid> CreateJobAsync(string url)
    {
        var response = await api.Client.PostAsJsonAsync("/api/jobs", new { url });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("jobId").GetGuid();
    }

    private async Task<JsonElement> WaitUntilFinishedAsync(Guid jobId)
    {
        var finished = await WaitForAsync(async () =>
        {
            var job = await api.Client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}");
            return job.GetProperty("completedAt").ValueKind == JsonValueKind.Null ? null : (object)job;
        });
        return (JsonElement)finished;
    }

    private static async Task<T> WaitForAsync<T>(Func<Task<T?>> read) where T : class
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            if (await read() is { } value)
            {
                return value;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("Nothing arrived in time.");
    }
}
