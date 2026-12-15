using System.Diagnostics;
using System.Security.Cryptography;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Jobs;

public sealed class JobService(TaskFlowDbContext dbContext, TimeProvider timeProvider)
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

    var now = TruncateToMicroseconds(timeProvider.GetUtcNow());
    var startAt = TruncateToMicroseconds(command.StartAt >= now ? command.StartAt.Value : now).ToUniversalTime();

    var job = new JobState
    {
      CorrelationId = Guid.CreateVersion7(now),
      CurrentState = JobStatus.Scheduled,
      Command = command.Command,
      TimeoutSeconds = command.TimeoutSeconds,
      BackoffSeconds = command.BackoffSeconds,
      MaxAttempts = command.MaxAttempts,
      RetryOn = command.RetryOn,
      CurrentAttempt = 0,
      DueAt = startAt,
      StartAt = startAt,
      IdempotencyKey = idempotencyKey?.Value,
      RequestHash = requestHash,
      CreatedAt = now,
      UpdatedAt = now,
    };

    var inserted = await dbContext.Database
      .SqlQuery<Guid>($"""
        insert into jobs (
          correlation_id, current_state, command, start_at, due_at,
          timeout_seconds, max_attempts, retry_on, backoff_seconds, current_attempt,
          idempotency_key, request_hash, created_at, updated_at)
        values (
          {job.CorrelationId}, {job.CurrentState}, {job.Command}, {job.StartAt}, {job.DueAt},
          {job.TimeoutSeconds}, {job.MaxAttempts}, {(int)job.RetryOn}, {job.BackoffSeconds}, {job.CurrentAttempt},
          {job.IdempotencyKey}, {job.RequestHash}, {job.CreatedAt}, {job.UpdatedAt})
        on conflict (idempotency_key) where idempotency_key is not null do nothing
        returning correlation_id as "Value"
        """)
      .ToListAsync(cancellationToken);

    if (inserted.Count == 1)
    {
      return new SubmitJobResult.Created(job);
    }

    if (idempotencyKey is not { } key)
    {
      throw new UnreachableException("A job without an idempotency key cannot conflict on insert.");
    }

    var existing = await dbContext.Jobs
      .AsNoTracking()
      .SingleAsync(j => j.IdempotencyKey == key.Value, cancellationToken);

    return existing.RequestHash is not null
        && CryptographicOperations.FixedTimeEquals(existing.RequestHash, requestHash)
      ? new SubmitJobResult.Replayed(existing)
      : new SubmitJobResult.FingerprintMismatch();
  }

  private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
    value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond));
}
