using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

using MassTransit;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Resources;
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

    var (inputs, inputsProblem) = await ResolveInputsAsync(command.Inputs ?? [], cancellationToken);
    if (inputsProblem is not null)
    {
      return new SubmitJobResult.InputsNotReady(inputsProblem);
    }
    if ((command.Outputs ?? []).FirstOrDefault(output => inputs.Any(input => ResourcePaths.Overlap(input.Path, output.Path))) is { } clash)
    {
      return new SubmitJobResult.InputsNotReady($"Output path '{clash.Path}' overlaps an input path.");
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
    };
    job.Inputs = [.. inputs.Select(input => new JobInput { JobId = job.CorrelationId, ResourceId = input.ResourceId, Path = input.Path })];

    var strategy = dbContext.Database.CreateExecutionStrategy();
    return await strategy.ExecuteAsync(
      async ct =>
      {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await InsertOrReplayAsync(
          scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>(),
          scope.ServiceProvider.GetRequiredService<IPublishEndpoint>(),
          job,
          ct);
      },
      cancellationToken);
  }

  private static async Task<SubmitJobResult> InsertOrReplayAsync(
    TaskFlowDbContext dbContext,
    IPublishEndpoint publishEndpoint,
    JobState job,
    CancellationToken ct)
  {
    await using var tx = await dbContext.Database.BeginTransactionAsync(ct);

    var inserted = await dbContext.Database
      .SqlQuery<Guid>($"""
        insert into jobs (
          correlation_id, current_state, command, name, description, tags, start_at, due_at,
          timeout_seconds, max_attempts, attempt_limit, retry_on, backoff_seconds, current_attempt,
          idempotency_key, request_hash, trace_parent, created_at, updated_at, outputs)
        values (
          {job.CorrelationId}, {job.CurrentState}, {job.Command}, {job.Name}, {job.Description}, {job.Tags},
          {job.StartAt}, {job.DueAt},
          {job.TimeoutSeconds}, {job.MaxAttempts}, {job.AttemptLimit}, {(int)job.RetryOn}, {job.BackoffSeconds}, {job.CurrentAttempt},
          {job.IdempotencyKey}, {job.RequestHash}, {job.TraceParent}, {job.CreatedAt}, {job.UpdatedAt},
          {OutputsJson(job.Outputs)}::jsonb)
        on conflict do nothing
        returning correlation_id as "Value"
        """)
      .ToListAsync(ct);

    if (inserted.Count == 1)
    {
      dbContext.Set<JobInput>().AddRange(job.Inputs);
      await publishEndpoint.Publish(new JobStatusChanged(job.CorrelationId, JobStatus.Scheduled, job.CurrentAttempt), ct);
      await dbContext.SaveChangesAsync(ct);
      await tx.CommitAsync(ct);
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

  private async Task<(IReadOnlyList<(Guid ResourceId, string Path)> Inputs, string? Problem)> ResolveInputsAsync(
    IReadOnlyList<SubmitJobInput> inputs,
    CancellationToken ct)
  {
    if (inputs.Count == 0)
    {
      return ([], null);
    }

    var ids = inputs.Select(input => input.ResourceId).Distinct().ToList();
    var resources = await dbContext.Resources
      .AsNoTracking()
      .Where(resource => ids.Contains(resource.Id))
      .Select(resource => new { resource.Id, resource.Name, resource.Status })
      .ToDictionaryAsync(resource => resource.Id, ct);
    if (ids.FirstOrDefault(id => !resources.ContainsKey(id)) is var missing && missing != Guid.Empty)
    {
      return ([], $"Resource {missing} does not exist.");
    }
    if (resources.Values.FirstOrDefault(resource => resource.Status != ResourceStatus.Ready) is { } notReady)
    {
      return ([], $"Resource {notReady.Id} is '{notReady.Status}'; only a ready resource can be an input.");
    }

    List<(Guid ResourceId, string Path)> resolved = [];
    foreach (var input in inputs)
    {
      var path = input.Path ?? ResourcePaths.DefaultInputPath(resources[input.ResourceId].Name);
      if (resolved.Find(other => ResourcePaths.Overlap(other.Path, path)) is { Path: not null } other)
      {
        return ([], $"Input path '{path}' overlaps the input path '{other.Path}'; set the paths explicitly.");
      }
      resolved.Add((input.ResourceId, path));
    }
    return (resolved, null);
  }

  private static string OutputsJson(IReadOnlyList<JobOutput> outputs) =>
    JsonSerializer.Serialize(outputs.Select(output => new Dictionary<string, string>
    {
      [nameof(JobOutput.Name)] = output.Name,
      [nameof(JobOutput.Path)] = output.Path,
    }));
}
