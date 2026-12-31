using System.Diagnostics;

using MassTransit;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Terminals;
using TaskFlow.ServiceDefaults.Messaging;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution.Terminals;

namespace TaskFlow.Worker.Terminals;

internal sealed partial class TerminalHost(
  AttemptTerminals terminals,
  IBus bus,
  IReceiveEndpointConnector connector,
  IOptions<TerminalOptions> options,
  WorkerMetrics metrics,
  TimeProvider timeProvider,
  ILogger<TerminalHost> logger)
{
  private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

  public bool TryOpen(OpenTerminal request)
  {
    if (!options.Value.Enabled || !terminals.IsRunning(request.JobId, request.Attempt))
    {
      return false;
    }
    _ = RunAsync(request);
    return true;
  }

  private async Task RunAsync(OpenTerminal request)
  {
    try
    {
      var output = await bus.GetSendEndpoint(request.Output);
      var end = await RunSessionAsync(request, output);
      LogEnded(request.JobId, request.Attempt, request.SessionId, end.Reason, end.Detail);
      if (end.Reason is { } reason)
      {
        using var timeout = new CancellationTokenSource(CloseTimeout, timeProvider);
        Activity.Current = null;
        await output.Send(new TerminalClosed(request.SessionId, reason), timeout.Token);
      }
    }
    catch (Exception exception)
    {
      LogFailed(exception, request.JobId, request.Attempt, request.SessionId);
    }
  }

  private async Task<TerminalEnd> RunSessionAsync(OpenTerminal request, ISendEndpoint output)
  {
    using var opening = new CancellationTokenSource(options.Value.SilenceTimeout, timeProvider);
    TerminalSession? opened;
    try
    {
      opened = await terminals.OpenAsync(
        request.JobId, request.Attempt, TerminalSize.Of(request.Columns, request.Rows), opening.Token);
    }
    catch (TerminalLimitReachedException exception)
    {
      return new TerminalEnd(TerminalCloseReason.LimitReached, exception.Message);
    }
    catch (TerminalUnavailableException exception)
    {
      return new TerminalEnd(TerminalCloseReason.Failed, exception.Message);
    }
    if (opened is null)
    {
      return new TerminalEnd(TerminalCloseReason.AttemptFinished);
    }

    await using var session = opened;
    using var counted = metrics.Terminal();
    var relay = new TerminalRelay(request.SessionId, session, output, options.Value, timeProvider);
    var input = await connector.ConnectSessionEndpointAsync(
      TerminalQueues.Input(request.SessionId), relay.AddHandlers, opening.Token);
    try
    {
      await bus.Publish(new AttemptTerminalOpened(request.JobId, request.Attempt, timeProvider.GetUtcNow()), opening.Token);
      Activity.Current = null;
      await output.Send(new TerminalReady(request.SessionId, input.ReceiveEndpoint.InputAddress), opening.Token);
      LogOpened(request.JobId, request.Attempt, request.SessionId);
      return await relay.RunAsync();
    }
    finally
    {
      using var timeout = new CancellationTokenSource(CloseTimeout, timeProvider);
      await input.StopAsync(timeout.Token);
    }
  }

  [LoggerMessage(1, LogLevel.Information, "Job {JobId} attempt {Attempt}: terminal session {SessionId} is open.")]
  private partial void LogOpened(Guid jobId, int attempt, Guid sessionId);

  [LoggerMessage(2, LogLevel.Information, "Job {JobId} attempt {Attempt}: terminal session {SessionId} ended ({Reason}). {Detail}")]
  private partial void LogEnded(Guid jobId, int attempt, Guid sessionId, TerminalCloseReason? reason, string? detail);

  [LoggerMessage(3, LogLevel.Warning, "Job {JobId} attempt {Attempt}: terminal session {SessionId} failed.")]
  private partial void LogFailed(Exception exception, Guid jobId, int attempt, Guid sessionId);
}
