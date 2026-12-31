using System.Diagnostics;
using System.Net.WebSockets;

using MassTransit;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Terminals;
using TaskFlow.ServiceDefaults.Messaging;

namespace TaskFlow.Coordinator.Terminals;

internal sealed partial class TerminalGateway(
  IBus bus,
  IReceiveEndpointConnector connector,
  IOptions<TerminalOptions> options,
  IHostApplicationLifetime lifetime,
  TimeProvider timeProvider,
  ILogger<TerminalGateway> logger)
{
  private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

  public async Task RunAsync(WebSocket socket, Guid jobId, int attempt, int columns, int rows, CancellationToken aborted)
  {
    var sessionId = Guid.CreateVersion7();
    var connection = new TerminalConnection(sessionId, socket, options.Value, timeProvider);
    using var stopping = lifetime.ApplicationStopping.Register(() => connection.End(TerminalClose.Stopping));
    LogOpening(jobId, attempt, sessionId);
    try
    {
      await RunAsync(connection, sessionId, output => new OpenTerminal(sessionId, jobId, attempt, columns, rows, output), aborted);
    }
    catch (Exception exception)
    {
      LogFailed(exception, jobId, attempt, sessionId);
      connection.End(TerminalClose.Failed);
    }
    var close = await connection.CloseAsync();
    LogClosed(jobId, attempt, sessionId, close.Reason);
  }

  private async Task RunAsync(
    TerminalConnection connection, Guid sessionId, Func<Uri, OpenTerminal> requestTo, CancellationToken aborted)
  {
    using var opening = CancellationTokenSource.CreateLinkedTokenSource(aborted);
    opening.CancelAfter(options.Value.ReadyTimeout);
    var output = await connector.ConnectSessionEndpointAsync(
      TerminalQueues.Output(sessionId), connection.AddHandlers, opening.Token);
    try
    {
      await bus.Publish(requestTo(output.ReceiveEndpoint.InputAddress), opening.Token);
      Activity.Current = null;
      if (await connection.WaitUntilReadyAsync(aborted) is { } input)
      {
        await connection.RelayAsync(await bus.GetSendEndpoint(input), aborted);
      }
    }
    finally
    {
      using var timeout = new CancellationTokenSource(StopTimeout, timeProvider);
      await output.StopAsync(timeout.Token);
    }
  }

  [LoggerMessage(1, LogLevel.Information, "Job {JobId} attempt {Attempt}: opening terminal session {SessionId}.")]
  private partial void LogOpening(Guid jobId, int attempt, Guid sessionId);

  [LoggerMessage(2, LogLevel.Information, "Job {JobId} attempt {Attempt}: terminal session {SessionId} is closed ({Reason}).")]
  private partial void LogClosed(Guid jobId, int attempt, Guid sessionId, string reason);

  [LoggerMessage(3, LogLevel.Warning, "Job {JobId} attempt {Attempt}: terminal session {SessionId} failed.")]
  private partial void LogFailed(Exception exception, Guid jobId, int attempt, Guid sessionId);
}
