using System.Net;
using System.Net.Sockets;
using System.Text;
using Crawler.Domain;
using Polly;
using Polly.Retry;
using Polly.Timeout;

namespace Crawler.Infrastructure.Fetching;

/// <summary>Downloads one page, retrying problems that may go away by themselves.</summary>
public sealed class PageFetcher : IPageFetcher, IDisposable
{
    private readonly FetchLimits _limits;
    private readonly HttpClient _http;
    private readonly ResiliencePipeline _retryAndTimeout;

    static PageFetcher()
    {
        // .NET knows older encodings, such as windows-1255 (Hebrew), only after this is registered.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public PageFetcher(FetchLimits limits)
    {
        _limits = limits;
        _http = CreateHttpClient();
        _retryAndTimeout = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransient),
                MaxRetryAttempts = limits.Retries,
                Delay = limits.RetryDelay,
                BackoffType = DelayBackoffType.Exponential,
            })
            .AddTimeout(limits.Timeout)
            .Build();
    }

    public async Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
    {
        try
        {
            return await _retryAndTimeout.ExecuteAsync(
                async attemptToken => await FetchOnceAsync(url, attemptToken), cancellationToken);
        }
        catch (Exception error) when (IsDownloadError(error))
        {
            return Failed(Describe(error));
        }
    }

    public void Dispose() => _http.Dispose();

    private async Task<FetchResult> FetchOnceAsync(Uri url, CancellationToken cancellationToken)
    {
        // Reading only the headers first avoids downloading files that aren't HTML.
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (IsRedirect(response))
        {
            return ReadRedirect(response, url);
        }

        response.EnsureSuccessStatusCode();
        if (!IsHtml(response))
        {
            return new FetchResult(FetchOutcome.NotHtml);
        }

        try
        {
            var body = await ReadBodyAsync(response, cancellationToken);
            return body is null
                ? Failed("It is too large.")
                : new FetchResult(FetchOutcome.Html, Decode(body, response));
        }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException)
        {
            // gzip and deflate report damaged data with the first exception, Brotli with the second.
            return Failed("Its content is damaged.");
        }
    }

    private static bool IsRedirect(HttpResponseMessage response)
    {
        return response.Headers.Location is not null
            && response.StatusCode is HttpStatusCode.MovedPermanently
                or HttpStatusCode.Found
                or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect
                or HttpStatusCode.PermanentRedirect;
    }

    private static FetchResult ReadRedirect(HttpResponseMessage response, Uri url)
    {
        var target = UrlRules.Normalize(response.Headers.Location!.OriginalString, url);
        return target is null
            ? Failed("It redirects to an address that can't be crawled.")
            : new FetchResult(FetchOutcome.Redirect, RedirectUrl: target);
    }

    private static FetchResult Failed(string error) => new(FetchOutcome.Failed, Error: error);

    /// <summary>Returns null when the page is over the size limit.</summary>
    private async Task<MemoryStream?> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var body = new MemoryStream();
        var buffer = new byte[81920];

        int bytesRead;
        while ((bytesRead = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (body.Length + bytesRead > _limits.MaxPageBytes)
            {
                return null;
            }

            body.Write(buffer, 0, bytesRead);
        }

        body.Position = 0;
        return body;
    }

    private static string Decode(MemoryStream body, HttpResponseMessage response)
    {
        using var reader = new StreamReader(body, GetEncoding(response));
        return reader.ReadToEnd();
    }

    private static Encoding GetEncoding(HttpResponseMessage response)
    {
        var name = response.Content.Headers.ContentType?.CharSet?.Trim('"');
        try
        {
            return string.IsNullOrEmpty(name) ? Encoding.UTF8 : Encoding.GetEncoding(name);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        {
            // An unknown name gives the first exception. UTF-7, which .NET refuses as unsafe, gives the second.
            return Encoding.UTF8;
        }
    }

    private static bool IsHtml(HttpResponseMessage response)
    {
        var type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
        return type is "text/html" or "application/xhtml+xml";
    }

    private static bool IsDownloadError(Exception error)
    {
        return error is HttpRequestException or IOException or TimeoutRejectedException;
    }

    // Worth retrying: no answer, a dropped connection, a busy server or a server error.
    // Not worth retrying: answers such as 404, which won't change.
    private static bool IsTransient(Exception error)
    {
        if (error is HttpRequestException { StatusCode: { } status })
        {
            return status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500;
        }

        return IsDownloadError(error) && error.InnerException is not PrivateAddressException;
    }

    private static string Describe(Exception error) => error switch
    {
        HttpRequestException { StatusCode: { } status } => $"The server answered with status {(int)status}.",
        { InnerException: PrivateAddressException } =>
            "It is on a private or local network, which is blocked unless ALLOW_PRIVATE_ADDRESSES is on.",
        TimeoutRejectedException => "The server took too long to answer.",
        _ => "Could not connect to the server.",
    };

    /// <summary>
    /// Checks the address that is really used. Checking the URL earlier isn't enough,
    /// because any website name can lead to a private address.
    /// </summary>
    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        if (!_limits.AllowPrivateAddresses && addresses.Any(PrivateNetworks.Contains))
        {
            throw new PrivateAddressException();
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectCallback = ConnectAsync,

            // The crawler decides whether a redirect may be followed.
            AllowAutoRedirect = false,

            // One client serves every job, so cookies from one crawl must not reach another.
            UseCookies = false,

            // Reconnecting now and then picks up changed server addresses.
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };

        // The timeout is handled above, so that it applies to each attempt.
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("web-crawler-jobs/1.0");
        http.DefaultRequestHeaders.Accept.ParseAdd("text/html, application/xhtml+xml");
        return http;
    }
}
