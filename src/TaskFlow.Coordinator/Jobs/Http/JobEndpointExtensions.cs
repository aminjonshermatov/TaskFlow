using System.Diagnostics;

using MassTransit;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Logs;
using TaskFlow.Coordinator.Resources;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Terminals;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Storage;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Jobs.Http;

public static class JobEndpointRouteBuilderExtensions
{
  private const string GetJobRouteName = "GetJob";
  private const int DefaultPageSize = 50;
  private const int MaxPageSize = 200;
  private const int DefaultLogPageSize = 200;
  private const int MaxLogPageSize = 1000;
  private const int MaxSearchLength = 200;
  private const int DefaultTagSuggestions = 20;
  private const int MaxTagSuggestions = 100;
  private const int TagSuggestionWindow = 5000;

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

    group.MapGet("/tags", ListTagsAsync)
        .WithName("ListJobTags");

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

    group.MapPost("/{jobId:guid}/retry", RetryAsync)
        .WithName("RetryJob")
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

    group.MapPost("/{jobId:guid}/pause", PauseAsync)
        .WithName("PauseJob")
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

    group.MapPost("/{jobId:guid}/resume", ResumeAsync)
        .WithName("ResumeJob")
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);

    group.MapPost("/{jobId:guid}/release-sandbox", ReleaseSandboxAsync)
        .WithName("ReleaseJobSandbox")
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
    if (!IdempotencyRequest.TryRead(rawIdempotencyKey, httpContext, out var idempotencyKey, out var keyProblem))
    {
      return keyProblem;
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

      case SubmitJobResult.InputsNotReady notReady:
        return TypedResults.Problem(
          statusCode: StatusCodes.Status422UnprocessableEntity,
          title: "An input resource cannot be used.",
          detail: notReady.Reason);

      default:
        throw new InvalidOperationException($"Unexpected submit result: {result}");
    }
  }

  private static void TagJob(Guid jobId) =>
    Activity.Current?.SetTag(OtelConstants.JobIdTag, jobId.ToString());

  private static async Task<Results<Ok<JobPageHttpResponse>, ValidationProblem>> ListAsync(
      [FromQuery] string[]? status,
      string? q,
      [FromQuery] string[]? tag,
      DateTimeOffset? createdFrom,
      DateTimeOffset? createdTo,
      Guid? runId,
      bool? standalone,
      int? limit,
      Guid? after,
      TaskFlowDbContext dbContext,
      CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    string[] statuses = [.. (status ?? []).Where(value => !string.IsNullOrEmpty(value)).Distinct(StringComparer.Ordinal)];
    if (statuses.FirstOrDefault(value => !JobStatus.All.Contains(value)) is { } unknown)
    {
      errors["status"] = [$"Unknown status '{unknown}'. Allowed: {string.Join(", ", JobStatus.All.Order(StringComparer.Ordinal))}."];
    }

    var search = string.IsNullOrEmpty(q) ? null : q;
    if (search is { Length: > MaxSearchLength })
    {
      errors["q"] = [$"Search text must be at most {MaxSearchLength} characters."];
    }

    string[] tags = [.. (tag ?? [])
      .Where(value => !string.IsNullOrEmpty(value))
      .Select(value => value.ToLowerInvariant())
      .Distinct(StringComparer.Ordinal)];
    if (JobTags.Validate(tags) is { } tagsError)
    {
      errors["tag"] = [tagsError];
    }

    if (createdFrom is { } from && createdTo is { } to && from >= to)
    {
      errors["createdFrom"] = ["createdFrom must be earlier than createdTo."];
    }

    var pageSize = limit ?? DefaultPageSize;
    if (pageSize is < 1 or > MaxPageSize)
    {
      errors["limit"] = [$"Limit must be between 1 and {MaxPageSize}."];
    }

    if (runId is not null && standalone is true)
    {
      errors["standalone"] = ["standalone=true lists jobs without a run; it cannot be combined with runId."];
    }

    if (errors.Count > 0)
    {
      return TypedResults.ValidationProblem(errors);
    }

    var query = dbContext.Jobs.AsNoTracking();
    if (runId is { } run)
    {
      query = query.Where(job => job.RunId == run);
    }
    else if (standalone is true)
    {
      query = query.Where(job => job.RunId == null);
    }
    if (statuses.Length == 1)
    {
      var only = statuses[0];
      query = query.Where(job => job.CurrentState == only);
    }
    else if (statuses.Length > 1)
    {
      query = query.Where(job => statuses.Contains(job.CurrentState));
    }
    if (search is not null)
    {
      var pattern = SqlLike.Contains(search);
      query = query.Where(job =>
        EF.Functions.ILike(job.Command, pattern, SqlLike.EscapeCharacter)
        || (job.Name != null && EF.Functions.ILike(job.Name, pattern, SqlLike.EscapeCharacter)));
    }
    if (tags.Length > 0)
    {
      query = query.Where(job => tags.All(required => job.Tags.Contains(required)));
    }
    if (createdFrom is { } lower)
    {
      var lowerId = JobIdBounds.SmallestAt(lower);
      var lowerUtc = lower.ToUniversalTime();
      query = query.Where(job => job.CorrelationId.CompareTo(lowerId) >= 0 && job.CreatedAt >= lowerUtc);
    }
    if (createdTo is { } upper)
    {
      var upperId = JobIdBounds.SmallestAfter(upper);
      var upperUtc = upper.ToUniversalTime();
      query = query.Where(job => job.CorrelationId.CompareTo(upperId) < 0 && job.CreatedAt < upperUtc);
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

  private static async Task<Results<Ok<IReadOnlyList<JobTagHttpResponse>>, ValidationProblem>> ListTagsAsync(
      string? q,
      int? limit,
      TaskFlowDbContext dbContext,
      CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    var fragment = string.IsNullOrEmpty(q) ? "" : q.ToLowerInvariant();
    if (fragment.Length > 0 && !JobTags.IsValidFragment(fragment))
    {
      errors["q"] = [$"Invalid tag search '{q}': {JobTags.FragmentDescription}."];
    }

    var count = limit ?? DefaultTagSuggestions;
    if (count is < 1 or > MaxTagSuggestions)
    {
      errors["limit"] = [$"Limit must be between 1 and {MaxTagSuggestions}."];
    }

    if (errors.Count > 0)
    {
      return TypedResults.ValidationProblem(errors);
    }

    var suggestions = await dbContext.Database
      .SqlQuery<JobTagHttpResponse>($"""
        select t.tag as tag, count(*)::int as count
        from (select tags from jobs order by correlation_id desc limit {TagSuggestionWindow}) recent
        cross join lateral unnest(recent.tags) as t(tag)
        where strpos(t.tag, {fragment}) > 0
        group by t.tag
        order by strpos(t.tag, {fragment}) = 1 desc, count(*) desc, t.tag collate "C"
        limit {count}
        """)
      .ToListAsync(ct);

    return TypedResults.Ok<IReadOnlyList<JobTagHttpResponse>>(suggestions);
  }

  private static async Task<Results<Ok<JobHttpResponse>, NotFound>> GetByIdAsync(
      Guid jobId,
      TaskFlowDbContext dbContext,
      IOptions<TerminalOptions> terminal,
      CancellationToken ct)
  {
    var job = await dbContext.Jobs
      .AsNoTracking()
      .Include(job => job.Attempts)
      .Include(job => job.Inputs)
      .AsSplitQuery()
      .FirstOrDefaultAsync(job => job.CorrelationId == jobId, ct);
    if (job is null)
    {
      return TypedResults.NotFound();
    }

    var outputs = job.Outputs.Count == 0
      ? []
      : await dbContext.Resources
        .AsNoTracking()
        .Where(resource => resource.CreatedByKind == ResourceCreator.Job
          && resource.CreatedByJobId == jobId
          && resource.CreatedByAttempt == job.CurrentAttempt)
        .ToListAsync(ct);
    List<Guid> inputIds = [.. job.Inputs.Where(input => input.ResourceId is not null).Select(input => input.ResourceId!.Value)];
    var inputs = inputIds.Count == 0
      ? []
      : await dbContext.Resources
        .AsNoTracking()
        .Where(resource => inputIds.Contains(resource.Id))
        .ToListAsync(ct);
    return TypedResults.Ok(JobHttpResponse.WithAttempts(job, outputs, inputs) with { TerminalEnabled = terminal.Value.IsAvailable });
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

  private static Task<Results<AcceptedAtRoute, NotFound, ProblemHttpResult>> PauseAsync(
      Guid jobId, TaskFlowDbContext dbContext, IPublishEndpoint publishEndpoint, CancellationToken ct) =>
    ChangePauseAsync(jobId, attempt => new PauseAttempt(jobId, attempt), pause: true, dbContext, publishEndpoint, ct);

  private static Task<Results<AcceptedAtRoute, NotFound, ProblemHttpResult>> ResumeAsync(
      Guid jobId, TaskFlowDbContext dbContext, IPublishEndpoint publishEndpoint, CancellationToken ct) =>
    ChangePauseAsync(jobId, attempt => new ResumeAttempt(jobId, attempt), pause: false, dbContext, publishEndpoint, ct);

  private static async Task<Results<AcceptedAtRoute, NotFound, ProblemHttpResult>> ChangePauseAsync(
      Guid jobId,
      Func<int, object> command,
      bool pause,
      TaskFlowDbContext dbContext,
      IPublishEndpoint publishEndpoint,
      CancellationToken ct)
  {
    TagJob(jobId);
    var job = await dbContext.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(job => new
      {
        job.CurrentState,
        job.CurrentAttempt,
        Current = job.Attempts.FirstOrDefault(attempt => attempt.Attempt == job.CurrentAttempt),
      })
      .SingleOrDefaultAsync(ct);
    if (job is null)
    {
      return TypedResults.NotFound();
    }

    if (job.CurrentState != JobStatus.Running)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Job is not running.",
        detail: $"Job {jobId} is '{job.CurrentState}'; only a running command can be paused or resumed.");
    }

    if (pause && job.Current is { PausedAt: null, PausedSeconds: >= JobLimits.PauseSecondsMax })
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "The pause limit is used up.",
        detail: $"Attempt {job.CurrentAttempt} of job {jobId} has already been paused for {JobLimits.PauseSecondsMax / 60} minutes in total.");
    }

    await publishEndpoint.Publish(command(job.CurrentAttempt), CancellationToken.None);
    await dbContext.SaveChangesAsync(CancellationToken.None);
    return TypedResults.AcceptedAtRoute(GetJobRouteName, new { jobId });
  }

  private static async Task<Results<AcceptedAtRoute, NotFound, ProblemHttpResult>> ReleaseSandboxAsync(
      Guid jobId,
      TaskFlowDbContext dbContext,
      IPublishEndpoint publishEndpoint,
      TimeProvider timeProvider,
      CancellationToken ct)
  {
    TagJob(jobId);
    var job = await dbContext.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(job => new { Current = job.Attempts.FirstOrDefault(attempt => attempt.Attempt == job.CurrentAttempt) })
      .SingleOrDefaultAsync(ct);
    if (job is null)
    {
      return TypedResults.NotFound();
    }

    if (job.Current?.IsSandboxHeld(timeProvider.GetUtcNow()) is not true)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "No sandbox is held.",
        detail: $"The sandbox of job {jobId} was not held or is already removed.");
    }

    await publishEndpoint.Publish(new ReleaseSandbox(jobId, job.Current.Attempt), CancellationToken.None);
    await dbContext.SaveChangesAsync(CancellationToken.None);
    return TypedResults.AcceptedAtRoute(GetJobRouteName, new { jobId });
  }

  private static async Task<Results<AcceptedAtRoute, ValidationProblem, NotFound, ProblemHttpResult>> RetryAsync(
      Guid jobId,
      RetryJobHttpRequest request,
      TaskFlowDbContext dbContext,
      IPublishEndpoint publishEndpoint,
      CancellationToken ct)
  {
    TagJob(jobId);
    var errors = new Dictionary<string, string[]>();
    if (request.Attempt is not >= 1)
    {
      errors["Attempt"] = ["Attempt is required and must be at least 1."];
    }
    var parsed = RetryDownstreamNames.Parse(request.Downstream);
    if (parsed is null)
    {
      errors["Downstream"] = [$"Downstream must be one of: {string.Join(", ", RetryDownstreamNames.Names.Order(StringComparer.Ordinal))}."];
    }
    if (errors.Count > 0 || parsed is not { } downstream)
    {
      return TypedResults.ValidationProblem(errors);
    }

    var job = await dbContext.Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(job => new { job.CurrentState, job.CurrentAttempt, job.RunId })
      .SingleOrDefaultAsync(ct);
    if (job is null)
    {
      return TypedResults.NotFound();
    }

    if (!JobStatus.Retryable.Contains(job.CurrentState))
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Job cannot be retried.",
        detail: $"Job {jobId} is '{job.CurrentState}'; only a failed, timed out or lost job can be retried.");
    }

    if (job.CurrentAttempt != request.Attempt)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Job has changed.",
        detail: $"Job {jobId} is at attempt {job.CurrentAttempt}, not {request.Attempt}.");
    }

    if (job.RunId is { } runId)
    {
      var run = await dbContext.Set<RunState>()
        .AsNoTracking()
        .Where(run => run.CorrelationId == runId)
        .Select(run => new
        {
          run.CurrentState,
          run.CancelRequestedAt,
          TaskStatus = run.Tasks.Where(task => task.JobId == jobId).Select(task => task.Status).FirstOrDefault(),
        })
        .SingleAsync(ct);
      if (run.CurrentState == RunStatus.Canceled || run.CancelRequestedAt is not null)
      {
        return TypedResults.Problem(
          statusCode: StatusCodes.Status409Conflict,
          title: "Run is canceled.",
          detail: $"Run {runId} of job {jobId} is canceled; its tasks cannot be retried.");
      }

      if (run.TaskStatus is null || !JobStatus.Retryable.Contains(run.TaskStatus))
      {
        return TypedResults.Problem(
          statusCode: StatusCodes.Status409Conflict,
          title: "Run has not seen the result yet.",
          detail: $"Run {runId} has not recorded that job {jobId} finished; retry in a moment.");
      }

      await publishEndpoint.Publish(new RetryRunTask(runId, jobId, job.CurrentAttempt, downstream), CancellationToken.None);
    }
    else
    {
      await publishEndpoint.Publish(new RetryJob(jobId, job.CurrentAttempt), CancellationToken.None);
    }

    await dbContext.SaveChangesAsync(CancellationToken.None);
    return TypedResults.AcceptedAtRoute(GetJobRouteName, new { jobId });
  }

  private static async Task<Results<Ok<JobLogPageHttpResponse>, ValidationProblem, NotFound, ProblemHttpResult>> GetLogsAsync(
      Guid jobId,
      int? beforeAttempt,
      long? beforeSeq,
      int? limit,
      LogArchiveStore archive,
      LogHistoryReader history,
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

    try
    {
      var page = await history.ReadPageAsync(jobId, before, pageSize, ct);
      return TypedResults.Ok(JobLogPageHttpResponse.FromPage(page));
    }
    catch (StorageUnavailableException)
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "The log storage is unavailable.",
        detail: "Older logs are kept in the object storage. Try again later.");
    }
  }
}
