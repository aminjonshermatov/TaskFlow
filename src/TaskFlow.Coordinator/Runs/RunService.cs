using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

using MassTransit;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Tracing;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Runs;

public sealed class RunService(TaskFlowDbContext dbContext, IServiceScopeFactory scopeFactory, TimeProvider timeProvider)
{
  public async Task<SubmitRunResult> SubmitAsync(
    IdempotencyKey? idempotencyKey,
    byte[] requestHash,
    SubmitRunCommand command,
    CancellationToken cancellationToken,
    RunOrigin? origin = null)
  {
    ArgumentNullException.ThrowIfNull(requestHash);
    ArgumentOutOfRangeException.ThrowIfNotEqual(requestHash.Length, SHA256.HashSizeInBytes, nameof(requestHash));
    ArgumentNullException.ThrowIfNull(command);
    ArgumentOutOfRangeException.ThrowIfZero(command.Tasks.Count);

    var (prepared, problem) = await PrepareAsync(dbContext, idempotencyKey, requestHash, command, origin ?? RunOrigin.Api, cancellationToken);
    if (problem is not null)
    {
      return problem;
    }

    var strategy = dbContext.Database.CreateExecutionStrategy();
    return await strategy.ExecuteAsync(
      async ct =>
      {
        await using var scope = scopeFactory.CreateAsyncScope();
        var scoped = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        await using var tx = await scoped.Database.BeginTransactionAsync(ct);
        var result = await InsertOrReplayAsync(
          scoped,
          scope.ServiceProvider.GetRequiredService<IPublishEndpoint>(),
          prepared!.Run,
          command,
          prepared.Jobs,
          ct);
        await tx.CommitAsync(ct);
        return result;
      },
      cancellationToken);
  }

  public async Task<SubmitRunResult> CreateInTransactionAsync(
    TaskFlowDbContext transaction,
    IPublishEndpoint publishEndpoint,
    IdempotencyKey idempotencyKey,
    byte[] requestHash,
    SubmitRunCommand command,
    RunOrigin origin,
    CancellationToken ct)
  {
    var (prepared, problem) = await PrepareAsync(transaction, idempotencyKey, requestHash, command, origin, ct);
    return problem ?? await InsertOrReplayAsync(transaction, publishEndpoint, prepared!.Run, command, prepared.Jobs, ct);
  }

  private sealed record PreparedRun(RunState Run, IReadOnlyDictionary<string, JobState> Jobs);

  private async Task<(PreparedRun? Run, SubmitRunResult? Problem)> PrepareAsync(
    TaskFlowDbContext db,
    IdempotencyKey? idempotencyKey,
    byte[] requestHash,
    SubmitRunCommand command,
    RunOrigin origin,
    CancellationToken cancellationToken)
  {
    var (inputs, inputsProblem) = await ResolveInputsAsync(db, command, cancellationToken);
    if (inputsProblem is not null)
    {
      return (null, inputsProblem);
    }
    var parameters = new Dictionary<string, string>(origin.Params ?? new Dictionary<string, string>(), StringComparer.Ordinal);

    var now = PostgresTime.TruncateToMicroseconds(timeProvider.GetUtcNow());
    var traceParent = W3CTraceParent.Format(Activity.Current);
    var run = new RunState
    {
      CorrelationId = Guid.CreateVersion7(now),
      CurrentState = RunStatus.Running,
      Name = command.Name,
      Priority = command.Priority ?? JobPriority.Normal,
      IdempotencyKey = idempotencyKey?.Value,
      RequestHash = requestHash,
      TraceParent = traceParent,
      CreatedAt = now,
      UpdatedAt = now,
      TriggerId = origin.TriggerId,
      TemplateId = origin.TemplateId,
      TemplateVersion = origin.TemplateVersion,
      Params = parameters,
    };
    var jobs = command.Tasks.ToDictionary(task => task.Key, task => NewTask(run, task, inputs![task.Key], now), StringComparer.Ordinal);
    return (new PreparedRun(run, jobs), null);
  }

  public static async Task<string?> CheckInputsAsync(TaskFlowDbContext db, SubmitRunCommand command, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(command);
    var (_, problem) = await ResolveInputsAsync(db, command, ct);
    return problem?.Reason;
  }

  private static async Task<(Dictionary<string, IReadOnlyList<(Guid ResourceId, string Path)>>? Inputs, SubmitRunResult.InputsNotReady? Problem)> ResolveInputsAsync(
    TaskFlowDbContext db,
    SubmitRunCommand command,
    CancellationToken ct)
  {
    var byKey = command.Tasks.ToDictionary(task => task.Key, StringComparer.Ordinal);
    var inputs = new Dictionary<string, IReadOnlyList<(Guid ResourceId, string Path)>>(StringComparer.Ordinal);
    foreach (var task in command.Tasks)
    {
      var (resolved, problem) = await JobInputResolver.ResolveAsync(
        db,
        task.Job.Inputs ?? [],
        task.Job.Outputs ?? [],
        ParentOutputSelection.ParentTargets(task, byKey),
        ParentOutputSelection.ParentDirectories(task, byKey),
        ct);
      if (problem is not null)
      {
        return (null, new SubmitRunResult.InputsNotReady($"Task '{task.Key}': {problem}"));
      }
      inputs[task.Key] = resolved;
    }
    return (inputs, null);
  }

  private static JobState NewTask(
    RunState run,
    SubmitRunTaskCommand task,
    IReadOnlyList<(Guid ResourceId, string Path)> inputs,
    DateTimeOffset now)
  {
    var startAt = PostgresTime.StartAt(task.Job.StartAt, now);
    var root = task.DependsOn.Count == 0;
    var jobId = Guid.CreateVersion7(now);
    return new JobState
    {
      CorrelationId = jobId,
      CurrentState = root ? JobStatus.Scheduled : JobStatus.Blocked,
      Command = task.Job.Command,
      Name = task.Job.Name,
      Description = task.Job.Description,
      Tags = task.Job.Tags ?? [],
      TimeoutSeconds = task.Job.TimeoutSeconds,
      MemoryMiB = task.Job.MemoryMiB,
      CpuMillis = task.Job.CpuMillis,
      HoldMinutes = task.Job.HoldMinutes,
      Priority = task.Job.Priority ?? run.Priority,
      BackoffSeconds = task.Job.BackoffSeconds,
      MaxAttempts = task.Job.MaxAttempts,
      AttemptLimit = task.Job.MaxAttempts,
      RetryOn = task.Job.RetryOn,
      DueAt = root ? startAt : null,
      StartAt = startAt,
      TraceParent = run.TraceParent,
      CreatedAt = now,
      UpdatedAt = now,
      RunId = run.CorrelationId,
      TaskKey = task.Key,
      Params = MergeParams(run.Params, task.Job.Params),
      TriggerRule = task.TriggerRule,
      Inputs = [.. inputs.Select((input, ordinal) => new JobInput { JobId = jobId, Ordinal = ordinal, ResourceId = input.ResourceId, Path = input.Path })],
      Outputs = [.. (task.Job.Outputs ?? []).Select(output => new JobOutput { Name = output.Name, Path = output.Path })],
    };
  }

  private static Dictionary<string, string> MergeParams(
    IReadOnlyDictionary<string, string> template,
    IReadOnlyDictionary<string, string>? task)
  {
    var merged = new Dictionary<string, string>(template, StringComparer.Ordinal);
    foreach (var (name, value) in task ?? new Dictionary<string, string>())
    {
      merged[name] = value;
    }
    return merged;
  }

  private static async Task<SubmitRunResult> InsertOrReplayAsync(
    TaskFlowDbContext dbContext,
    IPublishEndpoint publishEndpoint,
    RunState run,
    SubmitRunCommand command,
    IReadOnlyDictionary<string, JobState> jobs,
    CancellationToken ct)
  {
    var inserted = await dbContext.Database
      .SqlQuery<Guid>($"""
        insert into runs (
          correlation_id, current_state, name, idempotency_key, request_hash, trace_parent, created_at, updated_at, trigger_id,
          template_id, template_version, params, priority)
        values (
          {run.CorrelationId}, {run.CurrentState}, {run.Name}, {run.IdempotencyKey}, {run.RequestHash},
          {run.TraceParent}, {run.CreatedAt}, {run.UpdatedAt}, {run.TriggerId},
          {run.TemplateId}, {run.TemplateVersion}, {JsonSerializer.Serialize(run.Params)}::jsonb, {(int)run.Priority})
        on conflict do nothing
        returning correlation_id as "Value"
        """)
      .ToListAsync(ct);

    if (inserted.Count == 1)
    {
      dbContext.Jobs.AddRange(jobs.Values);
      dbContext.Set<RunTask>().AddRange(command.Tasks.Select(task => new RunTask
      {
        RunId = run.CorrelationId,
        JobId = jobs[task.Key].CorrelationId,
        TaskKey = task.Key,
        TriggerRule = task.TriggerRule,
        ParentOutputs = task.ParentOutputs is null ? null : [.. task.ParentOutputs],
      }));
      List<RunTaskOutput> outputs = [.. command.Tasks.SelectMany(task => (task.Job.Outputs ?? []).Select(output => new RunTaskOutput
      {
        RunId = run.CorrelationId,
        JobId = jobs[task.Key].CorrelationId,
        OutputName = output.Name,
      }))];
      dbContext.Set<RunTaskOutput>().AddRange(outputs);
      List<JobEdge> edges = [.. command.Tasks.SelectMany(task => task.DependsOn.Select(parent => new JobEdge
      {
        RunId = run.CorrelationId,
        ParentId = jobs[parent].CorrelationId,
        ChildId = jobs[task.Key].CorrelationId,
      }))];
      dbContext.Set<JobEdge>().AddRange(edges);
      await publishEndpoint.Publish(new RunStatusChanged(run.CorrelationId, RunStatus.Running), ct);
      await dbContext.SaveChangesAsync(ct);
      return new SubmitRunResult.Created(run.CorrelationId, new CreatedRun(run, [.. jobs.Values], edges, outputs));
    }

    if (await dbContext.Set<RunState>().AsNoTracking().AnyAsync(r => r.CorrelationId == run.CorrelationId, ct))
    {
      return new SubmitRunResult.Created(run.CorrelationId, Snapshot: null);
    }

    if (run.IdempotencyKey is not { } key)
    {
      throw new UnreachableException(
        $"Insert of run {run.CorrelationId} without an idempotency key conflicted on another unique index of runs.");
    }

    var existing = await dbContext.Set<RunState>()
      .AsNoTracking()
      .Where(r => r.IdempotencyKey == key)
      .Select(r => new { r.CorrelationId, r.RequestHash })
      .SingleAsync(ct);

    return existing.RequestHash is not null && CryptographicOperations.FixedTimeEquals(existing.RequestHash, run.RequestHash)
      ? new SubmitRunResult.Replayed(existing.CorrelationId)
      : new SubmitRunResult.FingerprintMismatch();
  }
}
