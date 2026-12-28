using System.ComponentModel.DataAnnotations;
using Crawler.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Crawler.Api.Jobs;

[ApiController]
[Route("api/jobs")]
public class JobsController(JobService jobs, JobEventStream eventStream) : ControllerBase
{
    private const int DefaultMaxDepth = 2;

    [HttpPost]
    public async Task<ActionResult<CreateJobResponse>> Create(CreateJobRequest request)
    {
        var url = UrlRules.Normalize(request.Url ?? "");
        if (url is null)
        {
            ModelState.AddModelError(
                "url",
                $"Enter a full web address, starting with http:// or https:// and up to {UrlRules.MaxLength} characters long.");
            return ValidationProblem();
        }

        var jobId = await jobs.CreateAsync(url, request.MaxDepth ?? DefaultMaxDepth);
        if (jobId is null)
        {
            return Problem(
                "The crawl could not be started right now. Please try again shortly.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return AcceptedAtAction(nameof(Get), new { jobId }, new CreateJobResponse(jobId.Value));
    }

    [HttpGet("{jobId:guid}")]
    public async Task<ActionResult<JobDetails>> Get(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await jobs.GetAsync(jobId, cancellationToken);
        return job is null ? NotFound() : job;
    }

    [HttpGet("{jobId:guid}/events")]
    public async Task<IActionResult> GetEvents(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await jobs.GetAsync(jobId, cancellationToken);
        if (job is null)
        {
            return NotFound();
        }

        await eventStream.SendAsync(job, Response, cancellationToken);
        return new EmptyResult();
    }

    [HttpPost("{jobId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid jobId, CancellationToken cancellationToken)
    {
        if (await jobs.TryCancelAsync(jobId, cancellationToken))
        {
            return NoContent();
        }

        return await jobs.GetAsync(jobId, cancellationToken) is null
            ? NotFound()
            : Problem("This job has already finished.", statusCode: StatusCodes.Status409Conflict);
    }

    [HttpGet("{jobId:guid}/tree")]
    public async Task<ActionResult<JobTree>> GetTree(Guid jobId, CancellationToken cancellationToken)
    {
        var tree = await jobs.GetTreeAsync(jobId, cancellationToken);
        return tree is null ? NotFound() : tree;
    }

    [HttpGet]
    public Task<JobList> List(
        CancellationToken cancellationToken,
        [Range(1, 1_000_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        return jobs.ListAsync(page, pageSize, cancellationToken);
    }
}
