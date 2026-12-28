using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Crawler.Infrastructure.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Crawler.Tests;

/// <summary>Runs the real API and worker together, from the web request to the saved result.</summary>
public class WorkerTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task A_job_created_through_the_api_is_crawled_by_the_worker()
    {
        await using var site = await StartSiteAsync();
        await using var worker = api.StartWorker();

        var jobId = await CreateJobAsync(site.Urls.Single());
        var job = await WaitUntilFinishedAsync(jobId);
        var tree = await api.Client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}/tree");

        Assert.Equal("Completed", job.GetProperty("status").GetString());
        Assert.Equal(2, job.GetProperty("pagesCrawled").GetInt32());
        Assert.Equal(0.5, tree.GetProperty("root").GetProperty("domainLinkRatio").GetDouble());
        Assert.EndsWith("/about", tree.GetProperty("root").GetProperty("children")[0].GetProperty("url").GetString());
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

    private static async Task<WebApplication> StartSiteAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var site = builder.Build();
        site.MapGet("/", () => Results.Text("<a href='/about'></a><a href='https://other.com'></a>", "text/html"));
        site.MapGet("/about", () => Results.Text("<a href='/'></a>", "text/html"));
        await site.StartAsync();
        return site;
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
