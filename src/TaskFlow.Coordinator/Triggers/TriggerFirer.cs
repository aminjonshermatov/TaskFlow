using System.Globalization;
using System.Text.Json;

using MassTransit;

using Microsoft.EntityFrameworkCore;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Coordinator.Templates;
using TaskFlow.Coordinator.Triggers.Http;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Triggers;

internal sealed partial class TriggerFirer(
  TaskFlowDbContext dbContext,
  IPublishEndpoint publishEndpoint,
  JobService jobs,
  RunService runs,
  TriggerMetrics metrics,
  TemplateMetrics templateMetrics,
  TimeProvider timeProvider,
  ILogger<TriggerFirer> logger)
{
  public async Task<bool> FireNextAsync(CancellationToken cancellationToken)
  {
    var strategy = dbContext.Database.CreateExecutionStrategy();
    var fired = await strategy.ExecuteAsync(
      async ct =>
      {
        dbContext.ChangeTracker.Clear();
        await using var tx = await dbContext.Database.BeginTransactionAsync(ct);
        var now = timeProvider.GetUtcNow();
        var locked = await dbContext.Triggers
          .FromSql($"""
            select * from triggers
            where not paused and next_fire_at <= {now}
            order by next_fire_at
            limit 1
            for update skip locked
            """)
          .ToListAsync(ct);
        if (locked is not [var trigger])
        {
          return null;
        }

        var fire = await FireAsync(trigger, now, ct);
        dbContext.TriggerFires.Add(fire);
        await dbContext.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new Fired(fire.TriggerId, fire.ScheduledAt, fire.Outcome, fire.Missed, fire.Error, trigger.Kind == TriggerKind.Template);
      },
      cancellationToken);

    if (fired is null)
    {
      return false;
    }
    metrics.Fired(fired.Outcome, fired.Missed);
    if (fired.Outcome == TriggerFireOutcome.Created && fired.FromTemplate)
    {
      templateMetrics.RunCreated(TemplateMetrics.SourceTrigger);
    }
    if (fired.Outcome == TriggerFireOutcome.Failed)
    {
      LogFireFailed(fired.TriggerId, fired.ScheduledAt, fired.Error);
    }
    return true;
  }

  private async Task<TriggerFire> FireAsync(Trigger trigger, DateTimeOffset now, CancellationToken ct)
  {
    var scheduledAt = trigger.NextFireAt!.Value;
    var fire = new TriggerFire
    {
      Id = Guid.CreateVersion7(now),
      TriggerId = trigger.Id,
      ScheduledAt = scheduledAt,
      FiredAt = now,
      Outcome = TriggerFireOutcome.Failed,
    };

    if (!TriggerSchedule.TryParse(trigger.Cron, trigger.TimeZone, out var schedule, out var cronError, out var zoneError))
    {
      trigger.Paused = true;
      trigger.NextFireAt = null;
      fire.Error = $"The schedule is not valid any more, the trigger is paused: {cronError ?? zoneError}";
      return fire;
    }

    var (next, missed) = schedule.Advance(scheduledAt, now);
    trigger.NextFireAt = next;
    trigger.UpdatedAt = now;
    fire.Missed = missed;

    if (trigger.Overlap == TriggerOverlap.Skip && await PreviousIsRunningAsync(trigger, ct))
    {
      fire.Outcome = TriggerFireOutcome.SkippedOverlap;
      return fire;
    }

    var key = IdempotencyKeyOf(trigger.Id, scheduledAt);
    var (jobId, runId, error) = trigger.Kind switch
    {
      TriggerKind.Run => await CreateRunAsync(trigger, key, ct),
      TriggerKind.Template => await CreateTemplateRunAsync(trigger, key, ct),
      _ => await CreateJobAsync(trigger, key, ct),
    };
    if (error is not null)
    {
      fire.Error = error.Length > TriggerLimits.ErrorMaxLength ? error[..TriggerLimits.ErrorMaxLength] : error;
      return fire;
    }

    fire.Outcome = TriggerFireOutcome.Created;
    fire.JobId = jobId;
    fire.RunId = runId;
    trigger.LastJobId = jobId ?? trigger.LastJobId;
    trigger.LastRunId = runId ?? trigger.LastRunId;
    return fire;
  }

  private async Task<(Guid? JobId, Guid? RunId, string? Error)> CreateJobAsync(Trigger trigger, IdempotencyKey key, CancellationToken ct)
  {
    SubmitJobHttpRequest request;
    try
    {
      request = TriggerBodies.Read<SubmitJobHttpRequest>(trigger.Body);
    }
    catch (JsonException exception)
    {
      return (null, null, $"The stored job body cannot be read: {exception.Message}");
    }
    if (!SubmitJobHttpRequest.TryToCommand(request, out var command, out var errors))
    {
      return (null, null, $"The stored job body is not valid: {Describe(errors)}");
    }

    var result = await jobs.CreateInTransactionAsync(
      dbContext, publishEndpoint, key, RequestFingerprint.Compute(request), command, trigger.Id, ct);
    return result switch
    {
      SubmitJobResult.Created created => (created.Job.CorrelationId, null, null),
      SubmitJobResult.Replayed replayed => (replayed.Job.CorrelationId, null, null),
      SubmitJobResult.InputsNotReady notReady => (null, null, notReady.Reason),
      _ => (null, null, "The job of this fire already exists with another body."),
    };
  }

  private async Task<(Guid? JobId, Guid? RunId, string? Error)> CreateRunAsync(Trigger trigger, IdempotencyKey key, CancellationToken ct)
  {
    SubmitRunHttpRequest request;
    try
    {
      request = TriggerBodies.Read<SubmitRunHttpRequest>(trigger.Body);
    }
    catch (JsonException exception)
    {
      return (null, null, $"The stored run body cannot be read: {exception.Message}");
    }
    if (!SubmitRunHttpRequest.TryToCommand(request, out var command, out var errors))
    {
      return (null, null, $"The stored run body is not valid: {Describe(errors)}");
    }

    var result = await runs.CreateInTransactionAsync(
      dbContext, publishEndpoint, key, RunFingerprint.Compute(request), command, new RunOrigin(TriggerId: trigger.Id), ct);
    return result switch
    {
      SubmitRunResult.Created created => (null, created.RunId, null),
      SubmitRunResult.Replayed replayed => (null, replayed.RunId, null),
      SubmitRunResult.InputsNotReady notReady => (null, null, notReady.Reason),
      _ => (null, null, "The run of this fire already exists with another body."),
    };
  }

  private async Task<(Guid? JobId, Guid? RunId, string? Error)> CreateTemplateRunAsync(Trigger trigger, IdempotencyKey key, CancellationToken ct)
  {
    TemplateTriggerHttpRequest request;
    try
    {
      request = TriggerBodies.Read<TemplateTriggerHttpRequest>(trigger.Body);
    }
    catch (JsonException exception)
    {
      return (null, null, $"The stored template reference cannot be read: {exception.Message}");
    }

    var plan = await TemplateRuns.PlanAsync(
      dbContext, request.TemplateId, request.Version, request.Params, name: trigger.Name, request.Priority, trigger.Id, errorPrefix: "", ct);
    switch (plan)
    {
      case TemplateRunPlan.NotFound notFound:
        return (null, null, notFound.Reason);
      case TemplateRunPlan.Archived archived:
        trigger.Paused = true;
        trigger.NextFireAt = null;
        return (null, null, $"{archived.Reason} The trigger is paused.");
      case TemplateRunPlan.Invalid invalid:
        return (null, null, $"The template no longer accepts this trigger: {TemplateRuns.Describe(invalid.Errors)}");
    }

    var ready = (TemplateRunPlan.Ready)plan;
    var result = await runs.CreateInTransactionAsync(dbContext, publishEndpoint, key, ready.Fingerprint, ready.Command, ready.Origin, ct);
    return result switch
    {
      SubmitRunResult.Created created => (null, created.RunId, null),
      SubmitRunResult.Replayed replayed => (null, replayed.RunId, null),
      SubmitRunResult.InputsNotReady notReady => (null, null, notReady.Reason),
      _ => (null, null, "The run of this fire already exists with another body."),
    };
  }

  private async Task<bool> PreviousIsRunningAsync(Trigger trigger, CancellationToken ct)
  {
    if (trigger.LastRunId is { } runId)
    {
      string[] terminal = [.. RunStatus.Terminal];
      return await dbContext.Set<RunState>()
        .AnyAsync(run => run.CorrelationId == runId && !terminal.Contains(run.CurrentState), ct);
    }
    if (trigger.LastJobId is { } jobId)
    {
      string[] terminal = [.. JobStatus.Terminal];
      return await dbContext.Jobs
        .AnyAsync(job => job.CorrelationId == jobId && !terminal.Contains(job.CurrentState), ct);
    }
    return false;
  }

  internal static IdempotencyKey IdempotencyKeyOf(Guid triggerId, DateTimeOffset scheduledAt)
  {
    var raw = $"trigger:{triggerId}:{scheduledAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}";
    return IdempotencyKey.TryParse(raw, out var key, out var error)
      ? key
      : throw new InvalidOperationException($"Trigger idempotency key '{raw}' is not valid: {error}");
  }

  private static string Describe(Dictionary<string, string[]> errors) =>
    string.Join(" ", errors.Select(error => $"{error.Key}: {string.Join(" ", error.Value)}"));

  private sealed record Fired(Guid TriggerId, DateTimeOffset ScheduledAt, string Outcome, int Missed, string? Error, bool FromTemplate);

  [LoggerMessage(1, LogLevel.Warning, "Trigger {TriggerId} could not create its launch for {ScheduledAt}: {Error}")]
  private partial void LogFireFailed(Guid triggerId, DateTimeOffset scheduledAt, string? error);
}
