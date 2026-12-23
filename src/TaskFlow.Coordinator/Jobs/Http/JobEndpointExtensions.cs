using System.Diagnostics;

using MassTransit;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Logs;
using TaskFlow.Persistence;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Jobs.Http;

public static class JobEndpointRouteBuilderExtensions
{
  private const string GetJobRouteName = "GetJob";
  private const int DefaultPageSize = 50;
  private const int MaxPageSize = 200;
  private const int DefaultLogPageSize = 200;
  private const int MaxLogPageSize = 1000;

  public static IEndpointRouteBuilder MapJobEndpoints(
      this IEndpointRouteBuilder endpoints)
  {
    var group = endpoints
        .MapGroup("/api/jobs")
        .WithTags("Jobs")
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    group.MapPost("", SubmitAsync)
        .WithName("SubmitJob")
        .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    group.MapGet("", ListAsync)
        .WithName("ListJobs");

    group.MapGet("/{jobId:guid}", GetByIdAsync)
        .WithName(GetJobRouteName)
        .ProducesProblem(StatusCodes.Status404NotFound);

    group.MapGet("/{jobId:guid}/logs", GetLogsAsync)
        .WithName("GetJobLogs")
        .ProducesProblem(StatusCodes.Status404NotFound);

    group.MapGet("/{jobId:guid}/logs/stream", JobLogStreamEndpoint.HandleAsync)
        .WithName(JobLogStreamEndpoint.OperationId)
        .ProducesProblem(StatusCodes.Status404NotFound);

    group.MapPost("/{jobId:guid}/cancel", CancelAsync)
        .WithName("CancelJob")
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

    return endpoints;
  }

  private static async Task<Results<CreatedAtRoute<JobHttpResponse>, Ok<JobHttpResponse>, ValidationProblem, ProblemHttpResult>> SubmitAsync(
    [FromHeader(Name = IdempotencyHeaders.Key)] string? rawIdempotencyKey,
    SubmitJobHttpRequest request,
    JobService jobService,
    JobMetrics metrics,
    HttpContext httpContext,
    CancellationToken ct)
  {
    IdempotencyKey? idempotencyKey = null;
    if (rawIdempotencyKey is not null)
    {
      if (httpContext.Request.Headers[IdempotencyHeaders.Key].Count > 1)
      {
        return IdempotencyKeyProblem("Idempotency-Key must be sent exactly once.");
      }
      if (!IdempotencyKey.TryParse(rawIdempotencyKey, out var parsedKey, out var keyError))
      {
        return IdempotencyKeyProblem(keyError);
      }
      idempotencyKey = parsedKey;
    }

    if (!SubmitJobHttpRequest.TryToCommand(request, out var command, out var errors))
    {
      return TypedResults.ValidationProblem(errors);
    }

    var requestHash = RequestFingerprint.Compute(request);
    var result = await jobService.SubmitAsync(idempotencyKey, requestHash, command, ct);

    switch (result)
    {
      case SubmitJobResult.Created created:
        TagJob(created.Job.CorrelationId);
        metrics.Submitted();
        return TypedResults.CreatedAtRoute(
          JobHttpResponse.FromDomain(created.Job),
          GetJobRouteName,
          new { jobId = created.Job.CorrelationId });

      case SubmitJobResult.Replayed replayed:
        TagJob(replayed.Job.CorrelationId);
        metrics.IdempotentReplay(JobMetrics.Replayed);
        httpContext.Response.Headers[IdempotencyHeaders.Replayed] = "true";
        return TypedResults.Ok(JobHttpResponse.FromDomain(replayed.Job));

      case SubmitJobResult.FingerprintMismatch:
        metrics.IdempotentReplay(JobMetrics.Mismatch);
        return TypedResults.Problem(
          statusCode: StatusCodes.Status422UnprocessableEntity,
          title: "Idempotency-Key was already used for a different request.",
          detail: "Retry with the original request body, or use a new Idempotency-Key.");

      default:
        throw new InvalidOperationException($"Unexpected submit result: {result}");
    }
  }

  private static void TagJob(Guid jobId) =>
    Activity.Current?.SetTag(OtelConstants.JobIdTag, jobId.ToString());

  private static ValidationProblem IdempotencyKeyProblem(string error) =>
    TypedResults.ValidationProblem(new Dictionary<string, string[]>
    {
      [IdempotencyHeaders.Key] = [error],
    });

  private static async Task<Results<Ok<JobPageHttpResponse>, ValidationProblem>> ListAsync(
      string? status,
      int? limit,
      Guid? after,
      TaskFlowDbContext dbContext,
      CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    var statusFilter = string.IsNullOrEmpty(status) ? null : status;
    if (statusFilter is not null && !JobStatus.All.Contains(statusFilter))
    {
      errors["status"] = [$"Unknown status '{statusFilter}'. Allowed: {string.Join(", ", JobStatus.All.Order(StringComparer.Ordinal))}."];
    }

    var pageSize = limit ?? DefaultPageSize;
    if (pageSize is < 1 or > MaxPageSize)
    {
      errors["limit"] = [$"Limit must be between 1 and {MaxPageSize}."];
    }

    if (errors.Count > 0)
    {
      return TypedResults.ValidationProblem(errors);
    }

    var query = dbContext.Jobs.AsNoTracking();
    if (statusFilter is not null)
    {
      query = query.Where(job => job.CurrentState == statusFilter);
    }
    if (after is { } cursor)
    {
      query = query.Where(job => job.CorrelationId.CompareTo(cursor) < 0);
    }

    var items = await query
      .OrderByDescending(job => job.CorrelationId)
      .Take(pageSize + 1)
      .Select(JobHttpResponse.Projection)
      .ToListAsync(ct);

    if (items.Count <= pageSize)
    {
      return TypedResults.Ok(new JobPageHttpResponse(items, NextAfter: null));
    }

    items.RemoveAt(pageSize);
    return TypedResults.Ok(new JobPageHttpResponse(items, NextAfter: items[^1].Id));
  }

  private static async Task<Results<Ok<JobHttpResponse>, NotFound>> GetByIdAsync(
      Guid jobId,
      TaskFlowDbContext dbContext,
      CancellationToken ct)
  {
    var job = await dbContext.Jobs
      .AsNoTracking()
      .Include(job => job.Attempts)
      .FirstOrDefaultAsync(job => job.CorrelationId == jobId, ct);

    return job is null
        ? TypedResults.NotFound()
        : TypedResults.Ok(JobHttpResponse.WithAttempts(job));
  }

  private static async Task<Results<AcceptedAtRoute, NotFound, ProblemHttpResult>> CancelAsync(
      Guid jobId,
      TaskFlowDbContext dbContext,
      IPublishEndpoint publishEndpoint,
      CancellationToken ct)
  {
    TagJob(jobId);
    var status = await dbContext.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(job => job.CurrentState)
      .SingleOrDefaultAsync(ct);

    if (status is null)
    {
      return TypedResults.NotFound();
    }

    if (JobStatus.Terminal.Contains(status))
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Job is already finished.",
        detail: $"Job {jobId} is '{status}'; only a job that has not finished can be canceled.");
    }

    await publishEndpoint.Publish(new CancelJobRequested(jobId), CancellationToken.None);
    await dbContext.SaveChangesAsync(CancellationToken.None);

    return TypedResults.AcceptedAtRoute(GetJobRouteName, new { jobId });
  }

  private static async Task<Results<Ok<JobLogPageHttpResponse>, ValidationProblem, NotFound>> GetLogsAsync(
      Guid jobId,
      int? beforeAttempt,
      long? beforeSeq,
      int? limit,
      LogArchiveStore archive,
      CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    var pageSize = limit ?? DefaultLogPageSize;
    if (pageSize is < 1 or > MaxLogPageSize)
    {
      errors["limit"] = [$"Limit must be between 1 and {MaxLogPageSize}."];
    }

    LogLineKey? before = null;
    if (beforeAttempt is null != beforeSeq is null)
    {
      errors[beforeAttempt is null ? "beforeAttempt" : "beforeSeq"] = ["beforeAttempt and beforeSeq must be given together."];
    }
    else if (beforeAttempt is { } attempt && beforeSeq is { } seq)
    {
      if (attempt < 1)
      {
        errors["beforeAttempt"] = ["beforeAttempt must be at least 1."];
      }
      if (seq < 0)
      {
        errors["beforeSeq"] = ["beforeSeq must not be negative."];
      }
      before = new LogLineKey(attempt, seq);
    }

    if (errors.Count > 0)
    {
      return TypedResults.ValidationProblem(errors);
    }

    if (!await archive.JobExistsAsync(jobId, ct))
    {
      return TypedResults.NotFound();
    }

    var page = await archive.ReadPageAsync(jobId, before, pageSize, ct);
    return TypedResults.Ok(JobLogPageHttpResponse.FromPage(page));
  }
}
