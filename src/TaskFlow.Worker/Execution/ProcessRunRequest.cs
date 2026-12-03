namespace TaskFlow.Worker.Execution;

internal sealed record ProcessRunRequest(
  Guid JobId,
  int Attempt,
  string Command,
  TimeSpan Timeout);
