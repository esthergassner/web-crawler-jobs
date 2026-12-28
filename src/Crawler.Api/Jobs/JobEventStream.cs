using System.Text.Json;
using Crawler.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Crawler.Api.Jobs;

/// <summary>Keeps a response open and sends the job to the browser each time it changes (server-sent events).</summary>
public class JobEventStream(JobService jobs, IOptions<JsonOptions> json, IHostApplicationLifetime application)
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    public async Task SendAsync(JobDetails job, HttpResponse response, CancellationToken browserLeft)
    {
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no"; // Tells nginx to pass each event on immediately.

        // Without ApplicationStopping, open streams would delay the API's shutdown.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(browserLeft, application.ApplicationStopping);
        try
        {
            await SendJobAsync(job, response, stop.Token);
            await SendChangesAsync(job, response, stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The browser left or the API is stopping, so there is nothing more to send.
        }
    }

    private async Task SendChangesAsync(JobDetails lastSent, HttpResponse response, CancellationToken stop)
    {
        var lastWrite = DateTimeOffset.UtcNow;
        while (lastSent.Status is JobStatus.Pending or JobStatus.Running)
        {
            await Task.Delay(CheckInterval, stop);
            var latest = await jobs.GetAsync(lastSent.JobId, stop);
            if (latest is null)
            {
                return;
            }

            if (latest != lastSent)
            {
                await SendJobAsync(latest, response, stop);
                lastSent = latest;
                lastWrite = DateTimeOffset.UtcNow;
            }
            else if (DateTimeOffset.UtcNow - lastWrite >= HeartbeatInterval)
            {
                // Browsers ignore comment lines. This one stops nginx from closing a quiet connection.
                await WriteAsync(": still here\n\n", response, stop);
                lastWrite = DateTimeOffset.UtcNow;
            }
        }
    }

    private Task SendJobAsync(JobDetails job, HttpResponse response, CancellationToken stop)
    {
        var jobJson = JsonSerializer.Serialize(job, json.Value.JsonSerializerOptions);
        return WriteAsync($"data: {jobJson}\n\n", response, stop);
    }

    private static async Task WriteAsync(string text, HttpResponse response, CancellationToken stop)
    {
        await response.WriteAsync(text, stop);
        await response.Body.FlushAsync(stop);
    }
}
