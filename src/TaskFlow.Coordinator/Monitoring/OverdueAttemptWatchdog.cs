using System.ComponentModel.DataAnnotations;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Monitoring;

internal sealed class AttemptWatchdogOptions
{
  public const string SectionName = "AttemptWatchdog";

  [Range(typeof(TimeSpan), "00:00:01", "00:10:00", ErrorMessage = "Interval must be in [1s, 10m]")]
  public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(15);

  [Range(1, 10_000)]
  public int BatchSize { get; set; } = 100;
}

[OptionsValidator]
internal sealed partial class ValidateAttemptWatchdogOptions : IValidateOptions<AttemptWatchdogOptions>
{
}

internal sealed record OverdueAttempt(Guid JobId, int Attempt);

internal sealed class OverdueAttemptStore(TaskFlowDbContext dbContext)
{
  public Task<List<OverdueAttempt>> FindAsync(DateTimeOffset now, TimeSpan grace, int limit, CancellationToken ct) =>
    dbContext.Database.SqlQuery<OverdueAttempt>($"""
      select j.correlation_id as job_id, j.current_attempt as attempt
      from jobs j
      join job_attempts a on a.job_id = j.correlation_id and a.attempt = j.current_attempt
      where j.current_state = {JobStatus.Running}
        and a.result is null
        and a.started_at + j.timeout_seconds * interval '1 second' + {grace}
          + case when a.pause_revision > 0 then {JobLimits.PauseSecondsMax} else 0 end * interval '1 second' < {now}
      order by a.started_at
      limit {limit}
      """).ToListAsync(ct);
}

internal sealed partial class OverdueAttemptWatchdog(
  IServiceScopeFactory scopeFactory,
  IBus bus,
  IOptions<AttemptWatchdogOptions> options,
  IOptions<StateGaugesOptions> stateGauges,
  TimeProvider timeProvider,
  ILogger<OverdueAttemptWatchdog> logger) : BackgroundService
{
  private readonly AttemptWatchdogOptions _options = options.Value;
  private readonly TimeSpan _grace = stateGauges.Value.StuckRunningGrace;

  internal async Task<int> CheckOnceAsync(CancellationToken ct)
  {
    List<OverdueAttempt> overdue;
    await using (var scope = scopeFactory.CreateAsyncScope())
    {
      overdue = await scope.ServiceProvider.GetRequiredService<OverdueAttemptStore>()
        .FindAsync(timeProvider.GetUtcNow(), _grace, _options.BatchSize, ct);
    }

    foreach (var attempt in overdue)
    {
      await bus.Publish(new AttemptOverdue(attempt.JobId, attempt.Attempt), ct);
    }

    if (overdue.Count > 0)
    {
      LogOverdueFound(overdue.Count);
    }
    return overdue.Count;
  }

  protected override async Task ExecuteAsync(CancellationToken ct)
  {
    using var timer = new PeriodicTimer(_options.Interval, timeProvider);
    try
    {
      do
      {
        try
        {
          await CheckOnceAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
          LogCheckFailed(e);
        }
      }
      while (await timer.WaitForNextTickAsync(ct));
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
    }
  }

  [LoggerMessage(1, LogLevel.Warning, "{Count} running attempts have no result timeout + grace after they started; AttemptOverdue published for each.")]
  private partial void LogOverdueFound(int count);

  [LoggerMessage(2, LogLevel.Warning, "Looking for overdue attempts failed; the next check runs on the next tick.")]
  private partial void LogCheckFailed(Exception exception);
}

internal static class AttemptWatchdogServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddAttemptWatchdog()
    {
      services
        .AddOptions<AttemptWatchdogOptions>()
        .BindConfiguration(AttemptWatchdogOptions.SectionName)
        .ValidateOnStart();
      services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AttemptWatchdogOptions>, ValidateAttemptWatchdogOptions>());
      services.TryAddScoped<OverdueAttemptStore>();
      services.AddHostedService<OverdueAttemptWatchdog>();

      return services;
    }
  }
}
