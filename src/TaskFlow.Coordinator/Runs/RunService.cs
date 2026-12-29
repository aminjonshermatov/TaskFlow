using System.Diagnostics;
using System.Security.Cryptography;

using MassTransit;

using Microsoft.EntityFrameworkCore;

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
    CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(requestHash);
    ArgumentOutOfRangeException.ThrowIfNotEqual(requestHash.Length, SHA256.HashSizeInBytes, nameof(requestHash));
    ArgumentNullException.ThrowIfNull(command);
    ArgumentOutOfRangeException.ThrowIfZero(command.Tasks.Count);

    var byKey = command.Tasks.ToDictionary(task => task.Key, StringComparer.Ordinal);
    var inputs = new Dictionary<string, IReadOnlyList<(Guid ResourceId, string Path)>>(StringComparer.Ordinal);
    foreach (var task in command.Tasks)
    {
      var (resolved, problem) = await JobInputResolver.ResolveAsync(
        dbContext,
        task.Job.Inputs ?? [],
        task.Job.Outputs ?? [],
        ParentOutputSelection.ParentTargets(task, byKey),
        ParentOutputSelection.ParentDirectories(task, byKey),
        cancellationToken);
      if (problem is not null)
      {
        return new SubmitRunResult.InputsNotReady($"Task '{task.Key}': {problem}");
      }
      inputs[task.Key] = resolved;
    }

    var now = PostgresTime.TruncateToMicroseconds(timeProvider.GetUtcNow());
    var traceParent = W3CTraceParent.Format(Activity.Current);
    var run = new RunState
    {
      CorrelationId = Guid.CreateVersion7(now),
      CurrentState = RunStatus.Running,
      Name = command.Name,
      IdempotencyKey = idempotencyKey?.Value,
      RequestHash = requestHash,
      TraceParent = traceParent,
      CreatedAt = now,
      UpdatedAt = now,
    };
    var jobs = command.Tasks.ToDictionary(task => task.Key, task => NewTask(run, task, inputs[task.Key], now), StringComparer.Ordinal);

    var strategy = dbContext.Database.CreateExecutionStrategy();
    return await strategy.ExecuteAsync(
      async ct =>
      {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await InsertOrReplayAsync(
          scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>(),
          scope.ServiceProvider.GetRequiredService<IPublishEndpoint>(),
          run,
          command,
          jobs,
          ct);
      },
      cancellationToken);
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
      TriggerRule = task.TriggerRule,
      Inputs = [.. inputs.Select((input, ordinal) => new JobInput { JobId = jobId, Ordinal = ordinal, ResourceId = input.ResourceId, Path = input.Path })],
      Outputs = [.. (task.Job.Outputs ?? []).Select(output => new JobOutput { Name = output.Name, Path = output.Path })],
    };
  }

  private static async Task<SubmitRunResult> InsertOrReplayAsync(
    TaskFlowDbContext dbContext,
    IPublishEndpoint publishEndpoint,
    RunState run,
    SubmitRunCommand command,
    IReadOnlyDictionary<string, JobState> jobs,
    CancellationToken ct)
  {
    await using var tx = await dbContext.Database.BeginTransactionAsync(ct);

    var inserted = await dbContext.Database
      .SqlQuery<Guid>($"""
        insert into runs (
          correlation_id, current_state, name, idempotency_key, request_hash, trace_parent, created_at, updated_at)
        values (
          {run.CorrelationId}, {run.CurrentState}, {run.Name}, {run.IdempotencyKey}, {run.RequestHash},
          {run.TraceParent}, {run.CreatedAt}, {run.UpdatedAt})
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
      await tx.CommitAsync(ct);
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
