using System.Diagnostics;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.Coordinator.Runs.Http;

internal static class RunReads
{
  private sealed record TaskRow(Guid JobId, string? Key, string? Name, string Status, TriggerRule? Rule, int CurrentAttempt, int Reopens);

  public static RunHttpResponse FromSnapshot(CreatedRun created) =>
    Build(
      created.Run.CorrelationId, created.Run.Name, created.Run.CurrentState, created.Run.CreatedAt,
      created.Run.FinishedAt, created.Run.Priority,
      [.. created.Tasks.Select(job => new TaskRow(job.CorrelationId, job.TaskKey, job.Name, job.CurrentState, job.TriggerRule, job.CurrentAttempt, job.Reopens))],
      [.. created.Edges.Select(edge => (edge.ParentId, edge.ChildId))],
      created.Outputs) with
    {
      TriggerId = created.Run.TriggerId,
      TemplateId = created.Run.TemplateId,
      TemplateVersion = created.Run.TemplateVersion,
      Params = created.Run.Params,
    };

  public static async Task<RunHttpResponse?> LoadAsync(TaskFlowDbContext dbContext, Guid runId, CancellationToken ct)
  {
    var run = await dbContext.Set<RunState>()
      .AsNoTracking()
      .Where(r => r.CorrelationId == runId)
      .Select(r => new { r.Name, r.CurrentState, r.CreatedAt, r.FinishedAt, r.TriggerId, r.TemplateId, r.TemplateVersion, r.Params, r.Priority })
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

    return Build(runId, run.Name, run.CurrentState, run.CreatedAt, run.FinishedAt, run.Priority, tasks,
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
    JobPriority priority,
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
      JobPriorityNames.ToName(priority),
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

  public static void Tag(Guid runId) =>
    Activity.Current?.SetTag(OtelConstants.RunIdTag, runId.ToString());
}
