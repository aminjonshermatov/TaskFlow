using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Execution;

public sealed class ProcessRunnerTests : IAsyncLifetime
{
  private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(1);

  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-test-jobs-{Guid.CreateVersion7():N}");
  private CgroupTestRoot? _cgroupRoot;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public ValueTask InitializeAsync()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    _cgroupRoot = CgroupTestRoot.Create();
    return ValueTask.CompletedTask;
  }

  public async ValueTask DisposeAsync()
  {
    if (_cgroupRoot is not null)
    {
      await _cgroupRoot.DisposeAsync();
    }

    if (Directory.Exists(_workRoot))
    {
      Directory.Delete(_workRoot, recursive: true);
    }
  }

  [Fact]
  public async Task EchoSucceeds()
  {
    var sink = new CollectingOutputSink();

    var result = await RunAsync("echo hi", sink);

    Assert.Equal(new ProcessRunResult(JobResult.Succeeded, 0, null), result);
    Assert.Equal(["hi"], sink.Stdout);
  }

  [Fact]
  public async Task NonZeroExitFails()
  {
    var result = await RunAsync("exit 3");

    Assert.Equal(new ProcessRunResult(JobResult.Failed, 3, null), result);
  }

  [Fact]
  public async Task StdoutAndStderrAreSeparated()
  {
    var sink = new CollectingOutputSink();

    await RunAsync("echo out; echo err >&2", sink);

    Assert.Equal(["out"], sink.Stdout);
    Assert.Equal(["err"], sink.Stderr);
  }

  [Fact]
  public async Task CommandIsPassedVerbatim()
  {
    var sink = new CollectingOutputSink();

    await RunAsync("""printf '%s\n' "a  b" '$HOME' "it's" """, sink);

    Assert.Equal(["a  b", "$HOME", "it's"], sink.Stdout);
  }

  [Fact]
  public async Task EnvironmentContainsOnlyAllowedVariables()
  {
    var sink = new CollectingOutputSink();
    var request = NewRequest("env");

    await CreateRunner().RunAsync(request, sink, Ct);

    var env = sink.Stdout
      .Select(line => line.Split('=', 2))
      .ToDictionary(kv => kv[0], kv => kv[1]);

    string[] allowed = ["PATH", "HOME", "TASKFLOW_JOB_ID", "TASKFLOW_ATTEMPT", "PWD", "SHLVL", "_"];
    Assert.All(env.Keys, key => Assert.Contains(key, allowed));

    Assert.Equal(new ProcessRunnerOptions().JobPath, env["PATH"]);
    Assert.Equal(WorkdirOf(request), env["HOME"]);
    Assert.Equal(request.JobId.ToString(), env["TASKFLOW_JOB_ID"]);
    Assert.Equal(request.Attempt.ToString(CultureInfo.InvariantCulture), env["TASKFLOW_ATTEMPT"]);
  }

  [Fact]
  public async Task RunsInWorkdirAndRemovesIt()
  {
    var sink = new CollectingOutputSink();
    var request = NewRequest("pwd; touch file");

    var result = await CreateRunner().RunAsync(request, sink, Ct);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal([WorkdirOf(request)], sink.Stdout);
    Assert.False(Directory.Exists(WorkdirOf(request)));
  }

  [Fact]
  public async Task AttemptCgroupIsRemoved()
  {
    await RunAsync("true");

    Assert.Empty(Directory.EnumerateDirectories(Path.Combine(CgroupRoot.Path, "jobs")));
  }

  [Fact]
  public async Task CommandRunsInsideAttemptCgroup()
  {
    var sink = new CollectingOutputSink();
    var request = NewRequest("cat /proc/self/cgroup");

    await CreateRunner().RunAsync(request, sink, Ct);

    string expected = $"/jobs/{request.JobId}-{request.Attempt}";
    Assert.Single(sink.Stdout, line => line.EndsWith(expected, StringComparison.Ordinal));
  }

  [Fact]
  public async Task StdinIsClosed()
  {
    var stopwatch = Stopwatch.StartNew();

    var result = await RunAsync("cat");

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Took {stopwatch.Elapsed}.");
  }

  [Fact]
  public async Task BackgroundOrphanIsKilledWhenShellExits()
  {
    var sink = new CollectingOutputSink();
    var stopwatch = Stopwatch.StartNew();

    var result = await RunAsync("sleep 999 & echo $!", sink);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Took {stopwatch.Elapsed}.");
    int orphan = int.Parse(Assert.Single(sink.Stdout), CultureInfo.InvariantCulture);
    Assert.False(Directory.Exists($"/proc/{orphan}"), $"Orphan {orphan} is still alive.");
  }

  [Fact]
  public async Task MissingShellFailsWithError()
  {
    var runner = CreateRunner(o => o.Shell = "/nonexistent/bash");

    var result = await runner.RunAsync(NewRequest("echo hi"), new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.Failed, result.Result);
    Assert.Null(result.ExitCode);
    Assert.Contains("/nonexistent/bash", result.Error, StringComparison.Ordinal);
  }

  [Fact]
  public async Task UnwritableWorkRootFailsWithError()
  {
    var runner = CreateRunner(o => o.WorkRoot = "/proc/taskflow-jobs");

    var result = await runner.RunAsync(NewRequest("echo hi"), new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.Failed, result.Result);
    Assert.Contains("workdir", result.Error, StringComparison.Ordinal);
  }

  [Fact]
  public async Task LotsOfOutputDoesNotHang()
  {
    var sink = new CountingOutputSink();
    var stopwatch = Stopwatch.StartNew();

    // 10 MiB of "y\n" on stdout and 1 MiB on stderr: far beyond the 64 KiB pipe buffer.
    // 2>/dev/null hides "yes: Broken pipe" once head closes the pipe.
    var result = await RunAsync("yes 2>/dev/null | head -c 10M; yes e 2>/dev/null | head -c 1M >&2", sink);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal(5 * 1024 * 1024, sink.StdoutLines);
    Assert.Equal(512 * 1024, sink.StderrLines);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), $"Took {stopwatch.Elapsed}.");
  }

  [Fact]
  public async Task TimeoutStopsWithSigtermWithoutWaitingForGrace()
  {
    // DoD: "sleep 60" with a 5 s timeout → TimedOut in ~5 s. bash execs sleep, SIGTERM kills it at once.
    var runner = CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(10));
    var stopwatch = Stopwatch.StartNew();

    var result = await runner.RunAsync(NewRequest("sleep 60", TimeSpan.FromSeconds(5)), new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.TimedOut, result.Result);
    Assert.Null(result.ExitCode);
    Assert.NotNull(result.Error);
    Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(7));
  }

  [Fact]
  public async Task SigtermReachesChildrenOfShell()
  {
    // "; true" stops bash from exec-ing sleep: sleep is a child, and bash does not forward SIGTERM.
    // Only signalling every process of the cgroup avoids waiting for the grace here.
    var runner = CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(10));
    var stopwatch = Stopwatch.StartNew();

    var result = await runner.RunAsync(NewRequest("sleep 60; true", TimeSpan.FromSeconds(1)), new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.TimedOut, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), $"Took {stopwatch.Elapsed}.");
  }

  [Fact]
  public async Task IgnoredSigtermIsKilledAfterGrace()
  {
    // trap '' TERM is inherited across exec: sleep ignores SIGTERM too.
    var runner = CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(2));
    var stopwatch = Stopwatch.StartNew();

    var result = await runner.RunAsync(
      NewRequest("trap '' TERM; sleep 60", TimeSpan.FromSeconds(1)), new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.TimedOut, result.Result);
    Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6));
  }

  [Fact]
  public async Task JobCanHandleSigtermGracefully()
  {
    var sink = new CollectingOutputSink();

    var result = await RunAsync(
      "trap 'echo cleaning up; exit 0' TERM; sleep 60 & wait",
      sink,
      TimeSpan.FromSeconds(1));

    // Still TimedOut: the job exited because we asked it to, not on its own.
    Assert.Equal(JobResult.TimedOut, result.Result);
    Assert.Equal(["cleaning up"], sink.Stdout);
  }

  [Fact]
  public async Task TimeoutKillsOrphans()
  {
    var sink = new CollectingOutputSink();

    var result = await RunAsync("trap '' TERM; sleep 999 & echo $!; sleep 60", sink, TimeSpan.FromSeconds(1));

    Assert.Equal(JobResult.TimedOut, result.Result);
    int orphan = int.Parse(Assert.Single(sink.Stdout), CultureInfo.InvariantCulture);
    Assert.False(Directory.Exists($"/proc/{orphan}"), $"Orphan {orphan} is still alive.");
    Assert.Empty(Directory.EnumerateDirectories(Path.Combine(CgroupRoot.Path, "jobs")));
  }

  [Fact]
  public async Task ExternalCancellationIsCanceledNotThrown()
  {
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    cts.CancelAfter(TimeSpan.FromSeconds(1));
    var stopwatch = Stopwatch.StartNew();

    var result = await CreateRunner().RunAsync(NewRequest("sleep 60"), new CollectingOutputSink(), cts.Token);

    Assert.Equal(JobResult.Canceled, result.Result);
    Assert.Null(result.ExitCode);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), $"Took {stopwatch.Elapsed}.");
  }

  [Fact]
  public async Task KillStopsImmediatelyWithoutSigtermOrGrace()
  {
    string marker = Path.Combine(Path.GetTempPath(), $"taskflow-sigterm-{Guid.CreateVersion7():N}");
    var runner = CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(10));
    var sink = new CollectingOutputSink();
    using var kill = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    kill.CancelAfter(TimeSpan.FromSeconds(1));
    var stopwatch = Stopwatch.StartNew();

    var result = await runner.RunAsync(
      NewRequest($"trap 'echo term >> {marker}' TERM; sleep 999 & echo $!; wait"),
      sink,
      Ct,
      kill.Token);

    Assert.Equal(JobResult.Canceled, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), $"Took {stopwatch.Elapsed}.");
    Assert.False(File.Exists(marker), "The job received SIGTERM.");
    int orphan = int.Parse(Assert.Single(sink.Stdout), CultureInfo.InvariantCulture);
    Assert.False(Directory.Exists($"/proc/{orphan}"), $"Orphan {orphan} is still alive.");
    Assert.Empty(Directory.EnumerateDirectories(Path.Combine(CgroupRoot.Path, "jobs")));
  }

  [Fact]
  public async Task KillDuringGraceDoesNotWaitForTheRestOfIt()
  {
    var runner = CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(10));
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    using var kill = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    stop.CancelAfter(TimeSpan.FromSeconds(1));
    kill.CancelAfter(TimeSpan.FromSeconds(2));
    var stopwatch = Stopwatch.StartNew();

    var result = await runner.RunAsync(
      NewRequest("trap '' TERM; sleep 60"), new CollectingOutputSink(), stop.Token, kill.Token);

    Assert.Equal(JobResult.Canceled, result.Result);
    Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5));
    Assert.Empty(Directory.EnumerateDirectories(Path.Combine(CgroupRoot.Path, "jobs")));
  }

  [Fact]
  public async Task AlreadyKilledTokenDoesNotStartTheCommand()
  {
    var sink = new CollectingOutputSink();

    var result = await CreateRunner().RunAsync(NewRequest("echo started"), sink, Ct, new CancellationToken(canceled: true));

    Assert.Equal(JobResult.Canceled, result.Result);
    Assert.Empty(sink.Stdout);
  }

  [Fact]
  public async Task AlreadyCanceledTokenDoesNotStartTheCommand()
  {
    var sink = new CollectingOutputSink();
    var request = NewRequest("echo started");

    var result = await CreateRunner().RunAsync(request, sink, new CancellationToken(canceled: true));

    Assert.Equal(JobResult.Canceled, result.Result);
    Assert.Empty(sink.Stdout);
    Assert.False(Directory.Exists(WorkdirOf(request)));
  }

  [Fact]
  public async Task CommandFinishingBeforeTimeoutIsNotAffected()
  {
    var result = await RunAsync("sleep 0.2; exit 4", timeout: TimeSpan.FromSeconds(5));

    Assert.Equal(new ProcessRunResult(JobResult.Failed, 4, null), result);
  }

  [Fact]
  public async Task HugeSingleLineIsTruncated()
  {
    var sink = new CollectingOutputSink();

    var result = await RunAsync("head -c 10M /dev/zero | tr '\\0' x; echo; echo after", sink);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal(
      [new string('x', new ProcessRunnerOptions().MaxLineBytes) + LineReader.TruncatedMarker, "after"],
      sink.Stdout);
  }

  private CgroupTestRoot CgroupRoot => _cgroupRoot ?? throw new InvalidOperationException("Not initialized.");

  /// <summary>Counts instead of storing: millions of lines would not fit comfortably in memory.</summary>
  private sealed class CountingOutputSink : IOutputSink
  {
    private int _stdout;
    private int _stderr;

    public int StdoutLines => Volatile.Read(ref _stdout);

    public int StderrLines => Volatile.Read(ref _stderr);

    public ValueTask WriteLineAsync(OutputStream stream, string line, CancellationToken ct)
    {
      Interlocked.Increment(ref stream == OutputStream.Stdout ? ref _stdout : ref _stderr);
      return ValueTask.CompletedTask;
    }
  }

  /// <summary>Runs with a short grace (1 s) so tests that ignore SIGTERM stay fast.</summary>
  private Task<ProcessRunResult> RunAsync(string command, IOutputSink? sink = null, TimeSpan? timeout = null)
  {
    return CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(1))
      .RunAsync(NewRequest(command, timeout), sink ?? new CollectingOutputSink(), Ct);
  }

  private static ProcessRunRequest NewRequest(string command, TimeSpan? timeout = null)
  {
    return new ProcessRunRequest(Guid.CreateVersion7(), Attempt: 1, command, timeout ?? DefaultTimeout);
  }

  private string WorkdirOf(ProcessRunRequest request)
  {
    return Path.Combine(_workRoot, request.JobId.ToString(), request.Attempt.ToString(CultureInfo.InvariantCulture));
  }

  private ProcessRunner CreateRunner(Action<ProcessRunnerOptions>? configure = null)
  {
    var options = new ProcessRunnerOptions { WorkRoot = _workRoot, CgroupRoot = CgroupRoot.Path };
    configure?.Invoke(options);
    var wrapped = MsOptions.Create(options);

    var cgroups = new CgroupSubtree(wrapped, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
    cgroups.EnsureLayout();

    return new ProcessRunner(wrapped, cgroups, TimeProvider.System, NullLogger<ProcessRunner>.Instance);
  }
}
