using MassTransit;

namespace TaskFlow.Coordinator.Events;

internal sealed partial class StatusEventsEndpointObserver(
  JobStatusHub hub, CoordinatorInstance instance, ILogger<StatusEventsEndpointObserver> logger) : IReceiveEndpointObserver
{
  private int _readyCount;

  public Task Ready(ReceiveEndpointReady ready)
  {
    if (ready.InputAddress.Segments[^1].TrimEnd('/') == JobStatusChangedConsumerDefinition.QueueName(instance.Id)
        && Interlocked.Increment(ref _readyCount) > 1)
    {
      LogReset(logger, hub.CloseAll());
    }
    return Task.CompletedTask;
  }

  public Task Stopping(ReceiveEndpointStopping stopping) => Task.CompletedTask;

  public Task Completed(ReceiveEndpointCompleted completed) => Task.CompletedTask;

  public Task Faulted(ReceiveEndpointFaulted faulted) => Task.CompletedTask;

  [LoggerMessage(1, LogLevel.Warning, "The job status queue was recreated after a broker outage; status changes in between are lost. Closed {Connections} SSE connections so clients reconnect and reload.")]
  private static partial void LogReset(ILogger logger, int connections);
}
