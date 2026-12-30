using MassTransit;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Workers;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Hosting;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Heartbeats;

internal sealed partial class HeartbeatService(
  IBus bus,
  WorkerIdentity worker,
  JobCancellationRegistry jobs,
  IOptions<HeartbeatOptions> options,
  IOptions<WorkerSlotsOptions> slots,
  IOptions<AttemptLimitsOptions> limits,
  TimeProvider timeProvider,
  ILogger<HeartbeatService> logger) : BackgroundService
{
  private readonly TimeSpan _interval = options.Value.Interval;
  private readonly string _host = string.IsNullOrWhiteSpace(options.Value.Host) ? Environment.MachineName : options.Value.Host;

  protected override async Task ExecuteAsync(CancellationToken ct)
  {
    using var timer = new PeriodicTimer(_interval, timeProvider);
    try
    {
      do
      {
        await PublishOnceAsync(ct);
      }
      while (await timer.WaitForNextTickAsync(ct));
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
    }
  }

  private async Task PublishOnceAsync(CancellationToken ct)
  {
    using var timeout = new CancellationTokenSource(_interval, timeProvider);
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
    var heartbeat = new WorkerHeartbeat(worker.Id, _host, timeProvider.GetUtcNow(), slots.Value.Slots, jobs.RunningJobIds, limits.Value.ToWorkerLimits());
    try
    {
      await bus.Publish(heartbeat, context => context.TimeToLive = _interval, linked.Token);
    }
    catch (Exception e) when (!ct.IsCancellationRequested)
    {
      LogPublishFailed(e, _interval);
    }
  }

  [LoggerMessage(1, LogLevel.Warning, "Publishing the worker heartbeat failed; the next one goes in {Interval}.")]
  private partial void LogPublishFailed(Exception exception, TimeSpan interval);
}
