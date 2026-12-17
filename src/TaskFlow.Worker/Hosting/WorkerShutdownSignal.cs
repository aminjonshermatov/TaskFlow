using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Hosting;

internal sealed class WorkerShutdownSignal : IDisposable
{
  private readonly CancellationTokenSource _jobDeadline;
  private readonly CancellationTokenRegistration _stopping;

  public WorkerShutdownSignal(
    IHostApplicationLifetime lifetime,
    IOptions<WorkerShutdownOptions> options,
    TimeProvider timeProvider)
  {
    var wait = options.Value.ShutdownJobWait;
    _jobDeadline = new CancellationTokenSource(Timeout.InfiniteTimeSpan, timeProvider);
    _stopping = lifetime.ApplicationStopping.Register(() => _jobDeadline.CancelAfter(wait));
  }

  public CancellationToken JobDeadline => _jobDeadline.Token;

  public void Dispose()
  {
    _stopping.Dispose();
    _jobDeadline.Dispose();
  }
}
