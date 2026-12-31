using System.Net.WebSockets;

using TaskFlow.Contracts.Terminals;

namespace TaskFlow.Coordinator.Terminals;

internal sealed record TerminalClose(WebSocketCloseStatus Status, string Reason)
{
  public static readonly TerminalClose ShellExited = new(WebSocketCloseStatus.NormalClosure, "shell-exited");
  public static readonly TerminalClose AttemptFinished = new(WebSocketCloseStatus.NormalClosure, "attempt-finished");
  public static readonly TerminalClose ClientClosed = new(WebSocketCloseStatus.NormalClosure, "client-closed");
  public static readonly TerminalClose LimitReached = new(WebSocketCloseStatus.PolicyViolation, "limit-reached");
  public static readonly TerminalClose InvalidMessage = new(WebSocketCloseStatus.InvalidPayloadData, "invalid-message");
  public static readonly TerminalClose NoAnswer = new(WebSocketCloseStatus.InternalServerError, "no-answer");
  public static readonly TerminalClose WorkerLost = new(WebSocketCloseStatus.InternalServerError, "worker-lost");
  public static readonly TerminalClose Failed = new(WebSocketCloseStatus.InternalServerError, "failed");
  public static readonly TerminalClose Stopping = new(WebSocketCloseStatus.EndpointUnavailable, "coordinator-stopping");

  public static TerminalClose Of(TerminalCloseReason reason) => reason switch
  {
    TerminalCloseReason.ShellExited => ShellExited,
    TerminalCloseReason.AttemptFinished => AttemptFinished,
    TerminalCloseReason.ClientClosed => ClientClosed,
    TerminalCloseReason.LimitReached => LimitReached,
    _ => Failed,
  };
}
