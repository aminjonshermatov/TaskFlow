using System.Collections.Concurrent;

using TaskFlow.Worker.Execution.Cgroups;

namespace TaskFlow.Worker.Execution.Pauses;

internal sealed class AttemptPauses(TimeProvider timeProvider, ILogger<AttemptPauses> logger)
{
  private readonly ConcurrentDictionary<(Guid JobId, int Attempt), PausableAttempt> _attempts = new();

  public PausableAttempt Register(ProcessRunRequest request, JobCgroup cgroup)
  {
    var key = (request.JobId, request.Attempt);
    var attempt = new PausableAttempt(
      request, cgroup, timeProvider, logger, ended => _attempts.TryRemove(KeyValuePair.Create(key, ended)));
    _attempts[key] = attempt;
    return attempt;
  }

  public Task<bool> PauseAsync(Guid jobId, int attempt) =>
    _attempts.TryGetValue((jobId, attempt), out var found) ? found.PauseAsync() : Task.FromResult(false);

  public Task<bool> ResumeAsync(Guid jobId, int attempt) =>
    _attempts.TryGetValue((jobId, attempt), out var found) ? found.ResumeAsync() : Task.FromResult(false);
}
