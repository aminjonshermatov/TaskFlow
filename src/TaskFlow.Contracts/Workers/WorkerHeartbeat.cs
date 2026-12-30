namespace TaskFlow.Contracts.Workers;

public sealed record WorkerHeartbeat(
  string WorkerId,
  string Host,
  DateTimeOffset At,
  int Slots = 1,
  IReadOnlyList<Guid>? RunningJobIds = null);
