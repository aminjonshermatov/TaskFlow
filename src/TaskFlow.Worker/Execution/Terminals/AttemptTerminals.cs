using System.Collections.Concurrent;

using Microsoft.Extensions.Options;

using TaskFlow.Worker.Execution.Cgroups;

namespace TaskFlow.Worker.Execution.Terminals;

internal sealed record TerminalAttempt(
  Guid JobId, int Attempt, string Workdir, JobCgroup Cgroup, IReadOnlyDictionary<string, string> Environment);

internal sealed partial class AttemptTerminals(
  IOptions<ProcessRunnerOptions> options,
  TimeProvider timeProvider,
  ILogger<AttemptTerminals> logger)
{
  public const int MaxSessions = 4;

  private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(4);
  private static readonly TimeSpan SandboxPollInterval = TimeSpan.FromMilliseconds(50);

  private readonly ConcurrentDictionary<(Guid JobId, int Attempt), Registration> _attempts = new();

  public Registration Register(TerminalAttempt attempt)
  {
    var registration = new Registration(this, attempt);
    if (!_attempts.TryAdd((attempt.JobId, attempt.Attempt), registration))
    {
      throw new InvalidOperationException($"Attempt {attempt.Attempt} of job {attempt.JobId} already runs on this worker.");
    }
    return registration;
  }

  public bool IsRunning(Guid jobId, int attempt) => _attempts.ContainsKey((jobId, attempt));

  public Task<TerminalSession?> OpenAsync(Guid jobId, int attempt, TerminalSize size, CancellationToken ct) =>
    _attempts.TryGetValue((jobId, attempt), out var registration)
      ? registration.OpenAsync(size, ct)
      : Task.FromResult<TerminalSession?>(null);

  private async Task<TerminalSession> StartAsync(
    TerminalAttempt attempt, TerminalSize size, CancellationToken attemptEnded, CancellationToken ct)
  {
    while (true)
    {
      if (await SandboxEntrance.FindAsync(attempt.Cgroup, ct) is { } entrance)
      {
        try
        {
          var session = await TerminalSession.StartAsync(attempt, entrance, options.Value, size, timeProvider, attemptEnded, ct);
          LogOpened(attempt.JobId, attempt.Attempt);
          return session;
        }
        catch
        {
          entrance.Dispose();
          throw;
        }
      }
      await Task.Delay(SandboxPollInterval, timeProvider, ct);
    }
  }

  internal sealed class Registration(AttemptTerminals owner, TerminalAttempt attempt) : IAsyncDisposable
  {
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _closed = new();
    private readonly List<TerminalSession> _sessions = [];

    public async Task<TerminalSession?> OpenAsync(TerminalSize size, CancellationToken ct)
    {
      await _gate.WaitAsync(ct);
      try
      {
        if (_closed.IsCancellationRequested)
        {
          return null;
        }

        _sessions.RemoveAll(session => session.IsClosed);
        if (_sessions.Count >= MaxSessions)
        {
          throw new TerminalLimitReachedException($"The attempt already has {MaxSessions} terminals.");
        }

        using var timeout = new CancellationTokenSource(OpenTimeout, owner.TimeProvider);
        using var opening = CancellationTokenSource.CreateLinkedTokenSource(ct, _closed.Token, timeout.Token);
        try
        {
          var opened = await owner.StartAsync(attempt, size, _closed.Token, opening.Token);
          _sessions.Add(opened);
          return opened;
        }
        catch (Exception) when (_closed.IsCancellationRequested)
        {
          return null;
        }
        catch (OperationCanceledException exception) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
          throw new TerminalUnavailableException($"The terminal did not open within {OpenTimeout}.", exception);
        }
      }
      finally
      {
        _gate.Release();
      }
    }

    public async Task StopOpeningAsync()
    {
      await _closed.CancelAsync();
      await _gate.WaitAsync();
      _gate.Release();
    }

    public async Task CloseAsync()
    {
      await StopOpeningAsync();
      if (_sessions.Count > 0)
      {
        await Task.WhenAll(_sessions.Select(session => session.DisposeAsync().AsTask()));
        owner.LogClosed(attempt.JobId, attempt.Attempt, _sessions.Count);
        _sessions.Clear();
      }
    }

    public async ValueTask DisposeAsync()
    {
      owner._attempts.TryRemove(KeyValuePair.Create((attempt.JobId, attempt.Attempt), this));
      await CloseAsync();
    }
  }

  private TimeProvider TimeProvider => timeProvider;

  [LoggerMessage(1, LogLevel.Information, "Job {JobId} attempt {Attempt}: a terminal is open.")]
  private partial void LogOpened(Guid jobId, int attempt);

  [LoggerMessage(2, LogLevel.Information, "Job {JobId} attempt {Attempt}: closed {Count} terminals with the attempt.")]
  private partial void LogClosed(Guid jobId, int attempt, int count);
}
