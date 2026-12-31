using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;

namespace TaskFlow.Worker.Execution;

internal sealed record ProcessRunRequest(
  Guid JobId,
  int Attempt,
  string Command,
  TimeSpan Timeout,
  AttemptLimits Limits)
{
  public IReadOnlyList<InputDownload> Inputs { get; init; } = [];

  public IReadOnlyList<OutputUpload> Outputs { get; init; } = [];

  public IReadOnlyList<MissingInput> Missing { get; init; } = [];

  public static readonly IReadOnlyDictionary<string, string> NoParams = new Dictionary<string, string>();

  public IReadOnlyDictionary<string, string> Params { get; init; } = NoParams;

  public bool HasInputs => Inputs.Count > 0 || Missing.Count > 0;

  public SandboxHold? Hold { get; init; }

  public Func<Task>? BeforeStart { get; init; }

  public Func<AttemptPauseChanged, Task>? PauseChanged { get; init; }
}
