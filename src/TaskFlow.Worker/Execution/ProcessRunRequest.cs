using TaskFlow.Contracts.Resources;

namespace TaskFlow.Worker.Execution;

internal sealed record ProcessRunRequest(
  Guid JobId,
  int Attempt,
  string Command,
  TimeSpan Timeout)
{
  public IReadOnlyList<InputDownload> Inputs { get; init; } = [];

  public IReadOnlyList<OutputUpload> Outputs { get; init; } = [];

  public Func<Task>? BeforeStart { get; init; }
}
