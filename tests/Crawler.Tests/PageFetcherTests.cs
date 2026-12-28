using System.Text;
using Crawler.Domain;
using Crawler.Infrastructure.Fetching;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Crawler.Tests;

/// <summary>Downloads pages from a small web server started by the test.</summary>
public class PageFetcherTests : IAsyncLifetime
{
    private static readonly FetchLimits QuickLimits = new()
    {
        Timeout = TimeSpan.FromMilliseconds(500),
        RetryDelay = TimeSpan.FromMilliseconds(1),
        MaxPageBytes = 1000,
        AllowPrivateAddresses = true, // The test server runs on this computer.
    };

    private readonly PageFetcher _fetcher = new(QuickLimits);
    private WebApplication _server = null!;
    private RequestDelegate _respond = _ => Task.CompletedTask;
    private int _requestCount;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _server = builder.Build();
        _server.Run(context =>
        {
            Interlocked.Increment(ref _requestCount);
            return _respond(context);
        });
        await _server.StartAsync();
    }

    public async Task DisposeAsync()
    {
        _fetcher.Dispose();
        await _server.DisposeAsync();
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("text/html; charset=utf-8")]
    [InlineData("TEXT/HTML; charset=\"nonsense\"")]
    [InlineData("text/html; charset=utf-7")]
    [InlineData("application/xhtml+xml")]
    public async Task Html_pages_are_downloaded(string contentType)
    {
        Respond(context => WriteAsync(context, contentType, "<p>café</p>"));

        var result = await FetchAsync();

        Assert.Equal(FetchOutcome.Html, result.Outcome);
        Assert.Equal("<p>café</p>", result.Html);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("[::ffff:127.0.0.1]")]
    public async Task Private_addresses_are_refused_without_connecting(string host)
    {
        using var fetcher = new PageFetcher(new FetchLimits { RetryDelay = TimeSpan.FromMinutes(1) });
        var port = new Uri(_server.Urls.Single()).Port;

        var result = await fetcher.FetchAsync(new Uri($"http://{host}:{port}"), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10)); // A retry would take longer.

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Contains("private or local network", result.Error);
        Assert.Equal(0, _requestCount);
    }

    [Fact]
    public async Task All_addresses_of_a_website_are_tried()
    {
        // "localhost" usually leads to ::1 as well, where the test server doesn't listen.
        using var fetcher = new PageFetcher(new FetchLimits { AllowPrivateAddresses = true });
        Respond(context => WriteAsync(context, "text/html", "found"));
        var port = new Uri(_server.Urls.Single()).Port;

        var result = await fetcher.FetchAsync(new Uri($"http://localhost:{port}"), CancellationToken.None);

        Assert.Equal("found", result.Html);
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("br")]
    [InlineData("deflate")]
    public async Task A_page_with_damaged_compression_fails(string compression)
    {
        Respond(context =>
        {
            context.Response.Headers.ContentEncoding = compression;
            return WriteAsync(context, "text/html", "this text is not compressed at all");
        });

        var result = await FetchAsync();

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Contains("damaged", result.Error);
    }

    [Fact]
    public async Task Older_text_encodings_are_understood()
    {
        byte[] shalomInWindows1255 = [0xF9, 0xEC, 0xE5, 0xED];
        Respond(async context =>
        {
            context.Response.ContentType = "text/html; charset=windows-1255";
            await context.Response.Body.WriteAsync(shalomInWindows1255);
        });

        Assert.Equal("שלום", (await FetchAsync()).Html);
    }

    [Theory]
    [InlineData("application/pdf")]
    [InlineData("image/png")]
    [InlineData(null)]
    public async Task Other_files_are_reported_as_not_html(string? contentType)
    {
        Respond(context => WriteAsync(context, contentType, "data"));

        Assert.Equal(FetchOutcome.NotHtml, (await FetchAsync()).Outcome);
    }

    [Theory]
    [InlineData(301, "/new#top", "/new")]
    [InlineData(302, "other", "/other")]
    [InlineData(303, "/new", "/new")]
    [InlineData(307, "/new", "/new")]
    [InlineData(308, "/new", "/new")]
    public async Task A_redirect_is_reported_but_not_followed(int status, string location, string expectedPath)
    {
        RespondWithRedirect(status, location);

        var result = await FetchAsync();

        Assert.Equal(FetchOutcome.Redirect, result.Outcome);
        Assert.Equal(_server.Urls.Single() + expectedPath, result.RedirectUrl);
        Assert.Equal(1, _requestCount);
    }

    [Theory]
    [InlineData("ftp://example.com/")]
    [InlineData("http://exa mple.com/")]
    [InlineData(null)]
    public async Task An_unusable_redirect_fails(string? location)
    {
        RespondWithRedirect(302, location);

        Assert.Equal(FetchOutcome.Failed, (await FetchAsync()).Outcome);
    }

    [Theory]
    [InlineData(404, 1)]
    [InlineData(403, 1)]
    [InlineData(408, 3)]
    [InlineData(429, 3)]
    [InlineData(500, 3)]
    [InlineData(503, 3)]
    public async Task Only_errors_that_may_go_away_are_retried(int status, int expectedRequests)
    {
        Respond(context =>
        {
            context.Response.StatusCode = status;
            return Task.CompletedTask;
        });

        var result = await FetchAsync();

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Contains(status.ToString(), result.Error);
        Assert.Equal(expectedRequests, _requestCount);
    }

    [Fact]
    public async Task Cookies_are_not_kept_between_pages()
    {
        string? cookie = null;
        Respond(context =>
        {
            cookie = context.Request.Headers.Cookie;
            context.Response.Cookies.Append("visitor", "1");
            return WriteAsync(context, "text/html", "page");
        });

        await FetchAsync();
        await FetchAsync();

        Assert.Equal(2, _requestCount);
        Assert.Null(cookie);
    }

    [Fact]
    public async Task A_page_that_recovers_is_downloaded()
    {
        Respond(context =>
        {
            if (_requestCount < 3)
            {
                context.Response.StatusCode = 503;
                return Task.CompletedTask;
            }

            return WriteAsync(context, "text/html", "back");
        });

        Assert.Equal("back", (await FetchAsync()).Html);
    }

    [Fact]
    public async Task A_server_that_never_answers_times_out_and_is_retried()
    {
        Respond(context => Task.Delay(Timeout.Infinite, context.RequestAborted));

        var result = await FetchAsync();

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Contains("too long", result.Error);
        Assert.Equal(3, _requestCount);
    }

    [Fact]
    public async Task A_download_that_stalls_halfway_times_out()
    {
        Respond(async context =>
        {
            await WriteAsync(context, "text/html", "<p>start");
            await context.Response.Body.FlushAsync();
            await Task.Delay(Timeout.Infinite, context.RequestAborted);
        });

        Assert.Contains("too long", (await FetchAsync()).Error);
    }

    [Theory]
    [InlineData(1000, FetchOutcome.Html)]
    [InlineData(1001, FetchOutcome.Failed)]
    public async Task Pages_over_the_size_limit_fail(int size, FetchOutcome expected)
    {
        Respond(context => WriteAsync(context, "text/html", new string('a', size)));

        Assert.Equal(expected, (await FetchAsync()).Outcome);
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_fails()
    {
        // Windows can take a few seconds to refuse a connection, so this uses the normal timeout.
        using var fetcher = new PageFetcher(new FetchLimits { Retries = 1, AllowPrivateAddresses = true });

        var result = await fetcher.FetchAsync(new Uri("http://127.0.0.1:1/"), CancellationToken.None);

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Contains("connect", result.Error);
    }

    [Fact]
    public async Task Stopping_the_worker_is_not_reported_as_a_failed_page()
    {
        Respond(context => Task.Delay(Timeout.Infinite, context.RequestAborted));
        using var stopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _fetcher.FetchAsync(new Uri(_server.Urls.Single() + "/page"), stopping.Token));
    }

    private void Respond(RequestDelegate respond) => _respond = respond;

    private void RespondWithRedirect(int status, string? location)
    {
        Respond(context =>
        {
            context.Response.StatusCode = status;
            context.Response.Headers.Location = location;
            return Task.CompletedTask;
        });
    }

    private Task<FetchResult> FetchAsync()
    {
        return _fetcher.FetchAsync(new Uri(_server.Urls.Single() + "/page"), CancellationToken.None);
    }

    private static async Task WriteAsync(HttpContext context, string? contentType, string body)
    {
        context.Response.ContentType = contentType;
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(body));
    }
}
