using System.Diagnostics;

using MassTransit;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Runs.Http;

public static class RunEndpointRouteBuilderExtensions
{
  internal const string GetRunRouteName = "GetRun";
  private const int DefaultPageSize = 50;
  private const int MaxPageSize = 200;

  public static IEndpointRouteBuilder MapRunEndpoints(this IEndpointRouteBuilder endpoints)
  {
    var group = endpoints
      .MapGroup("/api/runs")
      .WithTags("Runs")
      .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    group.MapPost("", SubmitAsync)
      .WithName("SubmitRun")
      .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    group.MapGet("", ListAsync)
      .WithName("ListRuns");

    group.MapGet("/{runId:guid}", GetByIdAsync)
      .WithName(GetRunRouteName)
      .ProducesProblem(StatusCodes.Status404NotFound);

    group.MapPost("/{runId:guid}/cancel", CancelAsync)
      .WithName("CancelRun")
      .ProducesProblem(StatusCodes.Status404NotFound)
      .ProducesProblem(StatusCodes.Status409Conflict);

    return endpoints;
  }

  private static async Task<Results<CreatedAtRoute<RunHttpResponse>, Ok<RunHttpResponse>, ValidationProblem, ProblemHttpResult>> SubmitAsync(
    [FromHeader(Name = IdempotencyHeaders.Key)] string? rawIdempotencyKey,
    SubmitRunHttpRequest request,
    RunService runService,
    RunMetrics metrics,
    TaskFlowDbContext dbContext,
    HttpContext httpContext,
    CancellationToken ct)
  {
    if (!IdempotencyRequest.TryRead(rawIdempotencyKey, httpContext, out var idempotencyKey, out var keyProblem))
    {
      return keyProblem;
    }

    if (!SubmitRunHttpRequest.TryToCommand(request, out var command, out var errors))
    {
      return TypedResults.ValidationProblem(errors);
    }

    var result = await runService.SubmitAsync(idempotencyKey, RunFingerprint.Compute(request), command, ct);
    switch (result)
    {
      case SubmitRunResult.Created created:
        TagRun(created.RunId);
        metrics.Submitted();
        var body = created.Snapshot is { } snapshot
          ? FromSnapshot(snapshot)
          : await LoadAsync(dbContext, created.RunId, ct) ?? throw new UnreachableException($"Run {created.RunId} was just created.");
        return TypedResults.CreatedAtRoute(body, GetRunRouteName, new { runId = created.RunId });

      case SubmitRunResult.Replayed replayed:
        TagRun(replayed.RunId);
        httpContext.Response.Headers[IdempotencyHeaders.Replayed] = "true";
        return TypedResults.Ok(
          await LoadAsync(dbContext, replayed.RunId, ct) ?? throw new UnreachableException($"Run {replayed.RunId} was found by its key."));

      case SubmitRunResult.InputsNotReady notReady:
        return TypedResults.Problem(
          statusCode: StatusCodes.Status422UnprocessableEntity,
          title: "An input resource cannot be used.",
          detail: notReady.Reason);

      case SubmitRunResult.FingerprintMismatch:
        return TypedResults.Problem(
          statusCode: StatusCodes.Status422UnprocessableEntity,
          title: "Idempotency-Key was already used for a different request.",
          detail: "Retry with the original request body, or use a new Idempotency-Key.");

      default:
        throw new InvalidOperationException($"Unexpected submit result: {result}");
    }
  }

  private static async Task<Results<Ok<RunPageHttpResponse>, ValidationProblem>> ListAsync(
    [FromQuery] string[]? status,
    int? limit,
    Guid? after,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    var errors = new Dictionary<string, string[]>();
    string[] statuses = [.. (status ?? []).Where(value => !string.IsNullOrEmpty(value)).Distinct(StringComparer.Ordinal)];
    if (statuses.FirstOrDefault(value => !RunStatus.All.Contains(value)) is { } unknown)
    {
      errors["status"] = [$"Unknown status '{unknown}'. Allowed: {string.Join(", ", RunStatus.All.Order(StringComparer.Ordinal))}."];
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

    var query = dbContext.Set<RunState>().AsNoTracking();
    if (statuses.Length > 0)
    {
      query = query.Where(run => statuses.Contains(run.CurrentState));
    }
    if (after is { } cursor)
    {
      query = query.Where(run => run.CorrelationId.CompareTo(cursor) < 0);
    }

    var runs = await query
      .OrderByDescending(run => run.CorrelationId)
      .Take(pageSize + 1)
      .Select(run => new { run.CorrelationId, run.Name, run.CurrentState, run.CreatedAt, run.FinishedAt })
      .ToListAsync(ct);

    var nextAfter = runs.Count > pageSize ? runs[pageSize - 1].CorrelationId : (Guid?)null;
    if (nextAfter is not null)
    {
      runs.RemoveAt(pageSize);
    }

    var ids = runs.Select(run => run.CorrelationId).ToList();
    var counts = (await dbContext.Jobs
        .AsNoTracking()
        .Where(job => job.RunId != null && ids.Contains(job.RunId.Value))
        .GroupBy(job => new { job.RunId, job.CurrentState })
        .Select(group => new { group.Key.RunId, group.Key.CurrentState, Count = group.Count() })
        .ToListAsync(ct))
      .ToLookup(count => count.RunId.GetValueOrDefault());

    var items = runs.Select(run =>
    {
      var byStatus = counts[run.CorrelationId].ToDictionary(count => count.CurrentState, count => count.Count, StringComparer.Ordinal);
      return new RunSummaryHttpResponse(
        run.CorrelationId, run.Name, run.CurrentState, run.CreatedAt, run.FinishedAt, byStatus.Values.Sum(), byStatus);
    }).ToList();

    return TypedResults.Ok(new RunPageHttpResponse(items, nextAfter));
  }

  private static async Task<Results<Ok<RunHttpResponse>, NotFound>> GetByIdAsync(
    Guid runId,
    TaskFlowDbContext dbContext,
    CancellationToken ct)
  {
    TagRun(runId);
    return await LoadAsync(dbContext, runId, ct) is { } run ? TypedResults.Ok(run) : TypedResults.NotFound();
  }

  private static async Task<Results<AcceptedAtRoute, NotFound, ProblemHttpResult>> CancelAsync(
    Guid runId,
    TaskFlowDbContext dbContext,
    IPublishEndpoint publishEndpoint,
    CancellationToken ct)
  {
    TagRun(runId);
    var status = await dbContext.Set<RunState>()
      .AsNoTracking()
      .Where(run => run.CorrelationId == runId)
      .Select(run => run.CurrentState)
      .SingleOrDefaultAsync(ct);

    if (status is null)
    {
      return TypedResults.NotFound();
    }

    if (RunStatus.Terminal.Contains(status))
    {
      return TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Run is already finished.",
        detail: $"Run {runId} is '{status}'; only a run that has not finished can be canceled.");
    }

    await publishEndpoint.Publish(new CancelRunRequested(runId), CancellationToken.None);
    await dbContext.SaveChangesAsync(CancellationToken.None);

    return TypedResults.AcceptedAtRoute(GetRunRouteName, new { runId });
  }

  private sealed record TaskRow(Guid JobId, string? Key, string? Name, string Status, TriggerRule? Rule, int CurrentAttempt, int Reopens);

  private static RunHttpResponse FromSnapshot(CreatedRun created) =>
    Build(
      created.Run.CorrelationId, created.Run.Name, created.Run.CurrentState, created.Run.CreatedAt, created.Run.FinishedAt,
      [.. created.Tasks.Select(job => new TaskRow(job.CorrelationId, job.TaskKey, job.Name, job.CurrentState, job.TriggerRule, job.CurrentAttempt, job.Reopens))],
      [.. created.Edges.Select(edge => (edge.ParentId, edge.ChildId))],
      created.Outputs) with
    {
      TriggerId = created.Run.TriggerId,
      TemplateId = created.Run.TemplateId,
      TemplateVersion = created.Run.TemplateVersion,
      Params = created.Run.Params,
    };

  internal static async Task<RunHttpResponse?> LoadAsync(TaskFlowDbContext dbContext, Guid runId, CancellationToken ct)
  {
    var run = await dbContext.Set<RunState>()
      .AsNoTracking()
      .Where(r => r.CorrelationId == runId)
      .Select(r => new { r.Name, r.CurrentState, r.CreatedAt, r.FinishedAt, r.TriggerId, r.TemplateId, r.TemplateVersion, r.Params })
      .SingleOrDefaultAsync(ct);
    if (run is null)
    {
      return null;
    }

    var tasks = await dbContext.Jobs
      .AsNoTracking()
      .Where(job => job.RunId == runId)
      .Select(job => new TaskRow(job.CorrelationId, job.TaskKey, job.Name, job.CurrentState, job.TriggerRule, job.CurrentAttempt, job.Reopens))
      .ToListAsync(ct);

    var edges = await dbContext.Set<JobEdge>()
      .AsNoTracking()
      .Where(edge => edge.RunId == runId)
      .Select(edge => new { edge.ParentId, edge.ChildId })
      .ToListAsync(ct);

    var outputs = await dbContext.Set<RunTaskOutput>()
      .AsNoTracking()
      .Where(output => output.RunId == runId)
      .ToListAsync(ct);

    return Build(runId, run.Name, run.CurrentState, run.CreatedAt, run.FinishedAt, tasks,
      [.. edges.Select(edge => (edge.ParentId, edge.ChildId))], outputs) with
    {
      TriggerId = run.TriggerId,
      TemplateId = run.TemplateId,
      TemplateVersion = run.TemplateVersion,
      Params = run.Params,
    };
  }

  private static RunHttpResponse Build(
    Guid runId,
    string? name,
    string status,
    DateTimeOffset createdAt,
    DateTimeOffset? finishedAt,
    IReadOnlyList<TaskRow> tasks,
    IReadOnlyList<(Guid ParentId, Guid ChildId)> edges,
    IReadOnlyList<RunTaskOutput> outputs)
  {
    var keyOf = tasks.ToDictionary(task => task.JobId, task => task.Key ?? "");
    var outputsOf = outputs.ToLookup(output => output.JobId);
    return new RunHttpResponse(
      runId,
      name,
      status,
      createdAt,
      finishedAt,
      [.. tasks
        .OrderBy(task => task.Key, StringComparer.Ordinal)
        .Select(task => new RunTaskHttpResponse(
          task.JobId,
          task.Key ?? "",
          task.Name,
          task.Status,
          TriggerRuleNames.ToName(task.Rule ?? TriggerRule.AllSuccess),
          task.CurrentAttempt,
          task.Reopens,
          [.. outputsOf[task.JobId]
            .OrderBy(output => output.OutputName, StringComparer.Ordinal)
            .Select(output => new RunTaskOutputHttpResponse(output.OutputName, output.ResourceId))]))],
      [.. edges
        .Select(edge => new[] { keyOf[edge.ParentId], keyOf[edge.ChildId] })
        .OrderBy(edge => edge[0], StringComparer.Ordinal)
        .ThenBy(edge => edge[1], StringComparer.Ordinal)]);
  }

  private static void TagRun(Guid runId) =>
    Activity.Current?.SetTag(OtelConstants.RunIdTag, runId.ToString());
}
