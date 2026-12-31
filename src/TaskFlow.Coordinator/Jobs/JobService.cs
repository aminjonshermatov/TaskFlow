using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

using MassTransit;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Tracing;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Jobs;

public sealed class JobService(TaskFlowDbContext dbContext, IServiceScopeFactory scopeFactory, TimeProvider timeProvider)
{
  public async Task<SubmitJobResult> SubmitAsync(
    IdempotencyKey? idempotencyKey,
    byte[] requestHash,
    SubmitJobCommand command,
    CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(requestHash);
    ArgumentOutOfRangeException.ThrowIfNotEqual(requestHash.Length, SHA256.HashSizeInBytes, nameof(requestHash));
    ArgumentNullException.ThrowIfNull(command);
    ArgumentException.ThrowIfNullOrWhiteSpace(command.Command);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(command.TimeoutSeconds);

    var (job, problem) = await PrepareAsync(dbContext, idempotencyKey, requestHash, command, triggerId: null, cancellationToken);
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
        var result = await InsertOrReplayAsync(scoped, scope.ServiceProvider.GetRequiredService<IPublishEndpoint>(), job!, ct);
        await tx.CommitAsync(ct);
        return result;
      },
      cancellationToken);
  }

  public async Task<SubmitJobResult> CreateInTransactionAsync(
    TaskFlowDbContext transaction,
    IPublishEndpoint publishEndpoint,
    IdempotencyKey idempotencyKey,
    byte[] requestHash,
    SubmitJobCommand command,
    Guid triggerId,
    CancellationToken ct)
  {
    var (job, problem) = await PrepareAsync(transaction, idempotencyKey, requestHash, command, triggerId, ct);
    return problem ?? await InsertOrReplayAsync(transaction, publishEndpoint, job!, ct);
  }

  private async Task<(JobState? Job, SubmitJobResult? Problem)> PrepareAsync(
    TaskFlowDbContext db,
    IdempotencyKey? idempotencyKey,
    byte[] requestHash,
    SubmitJobCommand command,
    Guid? triggerId,
    CancellationToken ct)
  {
    var (inputs, inputsProblem) = await JobInputResolver.ResolveAsync(db, command.Inputs ?? [], command.Outputs ?? [], [], [], ct);
    if (inputsProblem is not null)
    {
      return (null, new SubmitJobResult.InputsNotReady(inputsProblem));
    }

    var now = PostgresTime.TruncateToMicroseconds(timeProvider.GetUtcNow());
    var startAt = PostgresTime.StartAt(command.StartAt, now);

    var job = new JobState
    {
      CorrelationId = Guid.CreateVersion7(now),
      CurrentState = JobStatus.Scheduled,
      Command = command.Command,
      Name = command.Name,
      Description = command.Description,
      Tags = command.Tags ?? [],
      TimeoutSeconds = command.TimeoutSeconds,
      MemoryMiB = command.MemoryMiB,
      CpuMillis = command.CpuMillis,
      HoldMinutes = command.HoldMinutes,
      Priority = command.Priority ?? JobPriority.Normal,
      BackoffSeconds = command.BackoffSeconds,
      MaxAttempts = command.MaxAttempts,
      AttemptLimit = command.MaxAttempts,
      RetryOn = command.RetryOn,
      CurrentAttempt = 0,
      DueAt = startAt,
      StartAt = startAt,
      IdempotencyKey = idempotencyKey?.Value,
      RequestHash = requestHash,
      TraceParent = W3CTraceParent.Format(Activity.Current),
      CreatedAt = now,
      UpdatedAt = now,
      Outputs = [.. (command.Outputs ?? []).Select(output => new JobOutput { Name = output.Name, Path = output.Path })],
      Params = command.Params is null ? [] : new Dictionary<string, string>(command.Params, StringComparer.Ordinal),
      TriggerId = triggerId,
    };
    job.Inputs = [.. inputs.Select((input, ordinal) => new JobInput { JobId = job.CorrelationId, Ordinal = ordinal, ResourceId = input.ResourceId, Path = input.Path })];
    return (job, null);
  }

  private static async Task<SubmitJobResult> InsertOrReplayAsync(
    TaskFlowDbContext dbContext,
    IPublishEndpoint publishEndpoint,
    JobState job,
    CancellationToken ct)
  {
    var inserted = await dbContext.Database
      .SqlQuery<Guid>($"""
        insert into jobs (
          correlation_id, current_state, command, name, description, tags, start_at, due_at,
          timeout_seconds, max_attempts, attempt_limit, retry_on, backoff_seconds, current_attempt,
          idempotency_key, request_hash, trace_parent, created_at, updated_at, outputs, trigger_id, params,
          memory_mib, cpu_millis, hold_minutes, priority)
        values (
          {job.CorrelationId}, {job.CurrentState}, {job.Command}, {job.Name}, {job.Description}, {job.Tags},
          {job.StartAt}, {job.DueAt},
          {job.TimeoutSeconds}, {job.MaxAttempts}, {job.AttemptLimit}, {(int)job.RetryOn}, {job.BackoffSeconds}, {job.CurrentAttempt},
          {job.IdempotencyKey}, {job.RequestHash}, {job.TraceParent}, {job.CreatedAt}, {job.UpdatedAt},
          {OutputsJson(job.Outputs)}::jsonb, {job.TriggerId}, {JsonSerializer.Serialize(job.Params)}::jsonb,
          {job.MemoryMiB}, {job.CpuMillis}, {job.HoldMinutes}, {(int)job.Priority})
        on conflict do nothing
        returning correlation_id as "Value"
        """)
      .ToListAsync(ct);

    if (inserted.Count == 1)
    {
      dbContext.Set<JobInput>().AddRange(job.Inputs);
      await publishEndpoint.Publish(new JobStatusChanged(job.CorrelationId, JobStatus.Scheduled, job.CurrentAttempt), ct);
      await dbContext.SaveChangesAsync(ct);
      return new SubmitJobResult.Created(job);
    }

    var own = await dbContext.Jobs
      .AsNoTracking()
      .Include(j => j.Inputs)
      .SingleOrDefaultAsync(j => j.CorrelationId == job.CorrelationId, ct);
    if (own is not null)
    {
      return new SubmitJobResult.Created(own);
    }

    if (job.IdempotencyKey is not { } key)
    {
      throw new UnreachableException(
        $"Insert of job {job.CorrelationId} without an idempotency key conflicted on another unique index of jobs.");
    }

    var existing = await dbContext.Jobs
      .AsNoTracking()
      .Include(j => j.Inputs)
      .SingleAsync(j => j.IdempotencyKey == key, ct);

    return existing.RequestHash is not null
        && CryptographicOperations.FixedTimeEquals(existing.RequestHash, job.RequestHash)
      ? new SubmitJobResult.Replayed(existing)
      : new SubmitJobResult.FingerprintMismatch();
  }

  private static string OutputsJson(IReadOnlyList<JobOutput> outputs) =>
    JsonSerializer.Serialize(outputs.Select(output => new Dictionary<string, string>
    {
      [nameof(JobOutput.Name)] = output.Name,
      [nameof(JobOutput.Path)] = output.Path,
    }));
}
