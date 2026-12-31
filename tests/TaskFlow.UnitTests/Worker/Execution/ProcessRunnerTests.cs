using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Resources;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Execution;

public sealed class ProcessRunnerTests : IAsyncLifetime
{
  private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(1);
  private static readonly AttemptLimits DefaultLimits = new(MemoryMiB: 512, CpuMillis: 4000);
  private const string EatMemory = "x=$(head -c 200M /dev/zero | tr '\\0' x); echo SURVIVED";

  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-test-jobs-{Guid.CreateVersion7():N}");
  private CgroupTestRoot? _cgroupRoot;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private FakeTransfers Transfers { get; } = new();

  private static readonly Uri SomeUrl = new("http://storage/x");

  private static InputDownload Input(string directory, params string[] files) =>
    new(Guid.CreateVersion7(), directory, new string('a', 64), SomeUrl, files);

  private static OutputUpload Output(string name, string path) => new(name, path, Guid.CreateVersion7(), SomeUrl);

  [Fact]
  public async Task Inputs_are_in_place_before_the_command_and_read_only_inside_it()
  {
    var sink = new CollectingOutputSink();
    var started = 0;
    var request = NewRequest("cat inputs/data.csv; cat \"$TASKFLOW_INPUTS\" | head -c 1; echo; echo changed > inputs/data.csv || echo refused") with
    {
      Inputs = [Input("inputs", "data.csv")],
      BeforeStart = () =>
      {
        started++;
        return Task.CompletedTask;
      },
    };

    var result = await CreateRunner().RunAsync(request, sink, Ct);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal(1, started);
    Assert.Equal(["content of inputs/data.csv", "[", "refused"], sink.Stdout);
  }

  [Fact]
  public async Task Inputs_that_were_not_downloaded_do_not_run_the_command()
  {
    Transfers.DownloadProblem = new InputsProblem("network down", Conflict: false);
    var started = 0;
    var request = NewRequest("echo SHOULD-NOT-RUN") with
    {
      Inputs = [Input("inputs", "data.csv")],
      BeforeStart = () =>
      {
        started++;
        return Task.CompletedTask;
      },
    };
    var sink = new CollectingOutputSink();

    var result = await CreateRunner().RunAsync(request, sink, Ct);

    Assert.Equal("network down", result.InputsError);
    Assert.Equal(0, started);
    Assert.Empty(sink.Stdout);
  }

  [Fact]
  public async Task Outputs_are_uploaded_after_the_command_whatever_its_result()
  {
    var request = NewRequest("mkdir dist && echo built > dist/app && exit 2") with { Outputs = [Output("dist", "dist")] };

    var result = await CreateRunner().RunAsync(request, new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.Failed, result.Result);
    Assert.Equal("dist", Assert.Single(result.Outputs!).Name);
    Assert.Equal(["dist/app: built"], Transfers.SeenOutputs);
  }

  [Fact]
  public async Task Killed_attempt_uploads_nothing()
  {
    using var kill = new CancellationTokenSource();
    var request = NewRequest("mkdir dist && echo x > dist/a && sleep 60") with { Outputs = [Output("dist", "dist")] };
    var run = CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(1)).RunAsync(request, new CollectingOutputSink(), Ct, kill.Token);

    await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
    await kill.CancelAsync();
    var result = await run;

    Assert.Null(result.Outputs);
    Assert.Empty(Transfers.SeenOutputs);
  }

  public ValueTask InitializeAsync()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    SandboxEnvironment.SkipUnlessAvailable();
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
  public async Task Attempt_over_its_memory_limit_is_out_of_memory_and_its_neighbour_succeeds()
  {
    var runner = CreateRunner();
    var sink = new CollectingOutputSink();
    var neighbour = runner.RunAsync(NewRequest("sleep 2; echo fine"), new CollectingOutputSink(), Ct);

    var result = await runner.RunAsync(NewRequest(EatMemory) with { Limits = DefaultLimits with { MemoryMiB = 32 } }, sink, Ct);

    Assert.Equal(JobResult.OutOfMemory, result.Result);
    Assert.Contains("32 MiB", result.Error, StringComparison.Ordinal);
    Assert.Empty(sink.Stdout);
    Assert.Equal(JobResult.Succeeded, (await neighbour).Result);
  }

  [Fact]
  public async Task Memory_limit_kills_the_whole_attempt_even_when_only_a_child_is_over_it()
  {
    var sink = new CollectingOutputSink();
    var request = NewRequest($"bash -c '{EatMemory.Replace("'", "'\\''", StringComparison.Ordinal)}' || true; echo PARENT-SURVIVED") with
    {
      Limits = DefaultLimits with { MemoryMiB = 32 },
    };

    var result = await CreateRunner().RunAsync(request, sink, Ct);

    Assert.Equal(JobResult.OutOfMemory, result.Result);
    Assert.Empty(sink.Stdout);
  }

  [Fact]
  public async Task Files_in_the_sandbox_tmp_count_as_memory()
  {
    var request = NewRequest("head -c 200M /dev/zero > /tmp/big") with { Limits = DefaultLimits with { MemoryMiB = 32 } };

    var result = await CreateRunner().RunAsync(request, new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.OutOfMemory, result.Result);
  }

  [Fact]
  public async Task Kill_9_inside_the_job_is_a_failure_and_not_out_of_memory()
  {
    var result = await RunAsync("bash -c 'kill -9 $$'");

    Assert.Equal((JobResult.Failed, (int?)137), (result.Result, result.ExitCode));
  }

  [Fact]
  public async Task Cpu_limit_throttles_the_attempt()
  {
    var request = NewRequest("timeout 2 bash -c 'while :; do :; done'; cat /sys/fs/cgroup$(dirname $(cut -d: -f3 /proc/self/cgroup))/cpu.stat") with
    {
      Limits = DefaultLimits with { CpuMillis = 200 },
    };
    var sink = new CollectingOutputSink();

    await CreateRunner().RunAsync(request, sink, Ct);

    long Stat(string name) => long.Parse(
      Assert.Single(sink.Stdout, line => line.StartsWith(name + " ", StringComparison.Ordinal))[(name.Length + 1)..], CultureInfo.InvariantCulture);
    Assert.True(Stat("nr_throttled") > 0);
    Assert.InRange(Stat("usage_usec"), 1, 1_000_000);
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
  public async Task TemplateParametersReachTheCommandAsEnvironmentVariables()
  {
    var sink = new CollectingOutputSink();
    var request = NewRequest("printf '%s|' \"$TASKFLOW_PARAM_branch\" \"$TASKFLOW_PARAM_note\"; env | grep -c '^TASKFLOW_PARAM_'") with
    {
      Params = new Dictionary<string, string>
      {
        ["branch"] = "main; rm -rf /",
        ["note"] = "it's \"quoted\" $HOME",
        ["Bad-Name"] = "ignored",
      },
    };

    await CreateRunner().RunAsync(request, sink, Ct);

    Assert.Equal(["main; rm -rf /|it's \"quoted\" $HOME|2"], sink.Stdout);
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
  public async Task AttemptKilledFromOutsideEndsWithoutWaitingForItsTimeout()
  {
    var options = MsOptions.Create(new ProcessRunnerOptions { WorkRoot = _workRoot, CgroupRoot = CgroupRoot.Path });
    var cgroups = new CgroupSubtree(options, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
    cgroups.EnsureLayout();
    cgroups.EnableControllers();
    var terminals = new AttemptTerminals(options, TimeProvider.System, NullLogger<AttemptTerminals>.Instance);
    var runner = new ProcessRunner(options, cgroups, Transfers, terminals, TestHolds.Create(terminals), TestPauses.Create(), TimeProvider.System, NullLogger<ProcessRunner>.Instance);
    var request = NewRequest("sleep 60");
    var attemptCgroup = Path.Combine(CgroupRoot.Path, "jobs", $"{request.JobId}-{request.Attempt}");

    var run = runner.RunAsync(request, new CollectingOutputSink(), Ct);
    while (!File.Exists(Path.Combine(attemptCgroup, "command", "cgroup.procs")) || (await File.ReadAllTextAsync(Path.Combine(attemptCgroup, "command", "cgroup.procs"), Ct)).Trim() == "")
    {
      await Task.Delay(20, Ct);
    }

    Assert.True(await cgroups.KillAttemptAsync(request.JobId, request.Attempt, Ct));
    var result = await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);

    Assert.NotEqual(JobResult.Succeeded, result.Result);
    Assert.False(Directory.Exists(attemptCgroup));
    Assert.False(await cgroups.KillAttemptAsync(request.JobId, request.Attempt, Ct));
  }

  [Fact]
  public async Task CommandRunsInsideAttemptCgroup()
  {
    var sink = new CollectingOutputSink();
    var request = NewRequest("cat /proc/self/cgroup");

    await CreateRunner().RunAsync(request, sink, Ct);

    string expected = $"/jobs/{request.JobId}-{request.Attempt}/command";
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

    string orphan = UniqueSleep();

    var result = await RunAsync($"{orphan} & echo started", sink);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Took {stopwatch.Elapsed}.");
    Assert.Equal(["started"], sink.Stdout);
    Assert.False(IsRunning(orphan), $"Orphan '{orphan}' is still alive.");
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

    var result = await RunAsync("yes 2>/dev/null | head -c 10M; yes e 2>/dev/null | head -c 1M >&2", sink);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal(5 * 1024 * 1024, sink.StdoutLines);
    Assert.Equal(512 * 1024, sink.StderrLines);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), $"Took {stopwatch.Elapsed}.");
  }

  [Fact]
  public async Task TimeoutStopsWithSigtermWithoutWaitingForGrace()
  {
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
    var runner = CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(10));
    var stopwatch = Stopwatch.StartNew();

    var result = await runner.RunAsync(NewRequest("sleep 60; true", TimeSpan.FromSeconds(1)), new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.TimedOut, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), $"Took {stopwatch.Elapsed}.");
  }

  [Fact]
  public async Task IgnoredSigtermIsKilledAfterGrace()
  {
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

    Assert.Equal(JobResult.TimedOut, result.Result);
    Assert.Equal(["cleaning up"], sink.Stdout);
  }

  [Fact]
  public async Task TimeoutKillsOrphans()
  {
    var sink = new CollectingOutputSink();

    string orphan = UniqueSleep();

    var result = await RunAsync($"trap '' TERM; {orphan} & echo started; sleep 60", sink, TimeSpan.FromSeconds(1));

    Assert.Equal(JobResult.TimedOut, result.Result);
    Assert.Equal(["started"], sink.Stdout);
    Assert.False(IsRunning(orphan), $"Orphan '{orphan}' is still alive.");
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
  public async Task SandboxShowsOnlyTheJobsProcesses()
  {
    var sink = new CollectingOutputSink();

    var result = await RunAsync("ps -e -o comm=", sink);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.All(sink.Stdout, comm => Assert.Contains(comm, (string[])["bwrap", "bash", "ps"]));
  }

  [Fact]
  public async Task SandboxRootIsReadOnly()
  {
    var sink = new CollectingOutputSink();

    var result = await RunAsync("touch /taskflow-sandbox-probe", sink);

    Assert.Equal(JobResult.Failed, result.Result);
    Assert.Contains(sink.Stderr, line => line.Contains("Read-only file system", StringComparison.Ordinal));
  }

  [Fact]
  public async Task OtherWorkdirsAreHiddenAndCannotBeWritten()
  {
    string other = Path.Combine(_workRoot, "other-job");
    Directory.CreateDirectory(other);
    await File.WriteAllTextAsync(Path.Combine(other, "secret"), "secret", Ct);
    var sink = new CollectingOutputSink();

    var result = await RunAsync(
      $"test ! -e {other}/secret && ! touch {_workRoot}/planted 2>/dev/null && ! mkdir -p {other} 2>/dev/null && echo ok",
      sink);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal(["ok"], sink.Stdout);
    Assert.False(File.Exists(Path.Combine(_workRoot, "planted")));
  }

  [Fact]
  public async Task WorkdirAndTmpAreWritable()
  {
    var sink = new CollectingOutputSink();

    var result = await RunAsync("touch ./file /tmp/file && echo ok", sink);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal(["ok"], sink.Stdout);
  }

  [Fact]
  public async Task JobCannotMoveItselfToAnotherCgroup()
  {
    var sink = new CollectingOutputSink();

    var result = await RunAsync($"echo $$ > {CgroupRoot.Path}/cgroup.procs", sink);

    Assert.Equal(JobResult.Failed, result.Result);
    Assert.Contains(sink.Stderr, line => line.Contains("Read-only file system", StringComparison.Ordinal));
  }

  [Fact]
  public async Task WorkerEnvironmentIsNotVisibleInTheSandbox()
  {
    string secret = $"secret-{Guid.CreateVersion7():N}";
    var neighbourInfo = new ProcessStartInfo("sleep", "60") { UseShellExecute = false };
    neighbourInfo.Environment["RabbitMq__Password"] = secret;
    using var neighbour = Process.Start(neighbourInfo)!;
    try
    {
      await WaitForEnvironAsync(neighbour.Id, secret);
      var sink = new CollectingOutputSink();

      var result = await RunAsync("cat /proc/[0-9]*/environ | tr '\\0' '\\n'", sink);

      Assert.Equal(JobResult.Succeeded, result.Result);
      Assert.Contains(sink.Stdout, line => line.StartsWith("TASKFLOW_JOB_ID=", StringComparison.Ordinal));
      Assert.DoesNotContain(sink.Stdout, line => line.Contains(secret, StringComparison.Ordinal));
    }
    finally
    {
      neighbour.Kill();
      await neighbour.WaitForExitAsync(CancellationToken.None);
    }
  }

  private static async Task WaitForEnvironAsync(int pid, string value)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(5));
    var environ = string.Empty;
    try
    {
      while (!(environ = await File.ReadAllTextAsync($"/proc/{pid}/environ", timeout.Token)).Contains(value, StringComparison.Ordinal))
      {
        await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
      }
    }
    catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
    {
      Assert.Fail($"/proc/{pid}/environ has no '{value}' after 5 s: '{environ.Replace('\0', ' ')}'");
    }
  }

  [Fact]
  public async Task NetworkIsShared()
  {
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    Task<TcpClient> accepted = listener.AcceptTcpClientAsync(Ct).AsTask();

    var result = await RunAsync($"exec 3<>/dev/tcp/127.0.0.1/{port}");

    Assert.Equal(JobResult.Succeeded, result.Result);
    using var client = await accepted.WaitAsync(TimeSpan.FromSeconds(5), Ct);
  }

  [Fact]
  public async Task CommandKilledBySignalReportsShellStyleExitCode()
  {
    var result = await RunAsync("kill -TERM $$");

    Assert.Equal(JobResult.Failed, result.Result);
    Assert.Equal(128 + 15, result.ExitCode);
  }

  [Fact]
  public async Task HiddenPathsAreEmptyAndMissingOnesAreSkipped()
  {
    string hidden = Path.Combine(_workRoot, "..", $"taskflow-test-secrets-{Guid.CreateVersion7():N}");
    Directory.CreateDirectory(hidden);
    try
    {
      await File.WriteAllTextAsync(Path.Combine(hidden, "token"), "token", Ct);
      var sink = new CollectingOutputSink();
      var runner = CreateRunner(o => o.SandboxHiddenPaths = [Path.GetFullPath(hidden), "/nonexistent/secrets"]);

      var result = await runner.RunAsync(NewRequest($"ls -A {Path.GetFullPath(hidden)} | wc -l"), sink, Ct);

      Assert.Equal(JobResult.Succeeded, result.Result);
      Assert.Equal(["0"], sink.Stdout);
    }
    finally
    {
      Directory.Delete(hidden, recursive: true);
    }
  }

  [Fact]
  public async Task KillStopsImmediatelyWithoutSigtermOrGrace()
  {
    string orphan = UniqueSleep();
    var runner = CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(10));
    var sink = new CollectingOutputSink();
    using var kill = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    kill.CancelAfter(TimeSpan.FromSeconds(1));
    var stopwatch = Stopwatch.StartNew();

    var result = await runner.RunAsync(
      NewRequest($"trap 'echo term' TERM; {orphan} & echo started; wait"),
      sink,
      Ct,
      kill.Token);

    Assert.Equal(JobResult.Canceled, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), $"Took {stopwatch.Elapsed}.");
    Assert.Equal(["started"], sink.Stdout);
    Assert.False(IsRunning(orphan), $"Orphan '{orphan}' is still alive.");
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

  private Task<ProcessRunResult> RunAsync(string command, IOutputSink? sink = null, TimeSpan? timeout = null)
  {
    return CreateRunner(o => o.KillGrace = TimeSpan.FromSeconds(1))
      .RunAsync(NewRequest(command, timeout), sink ?? new CollectingOutputSink(), Ct);
  }

  private static string UniqueSleep() => $"sleep 999.{Random.Shared.Next(100_000, 1_000_000)}";

  private static bool IsRunning(string commandLine)
  {
    foreach (string dir in Directory.EnumerateDirectories("/proc"))
    {
      try
      {
        if (File.ReadAllText(Path.Combine(dir, "cmdline")).Replace('\0', ' ').Trim() == commandLine)
        {
          return true;
        }
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
      }
    }
    return false;
  }

  private static ProcessRunRequest NewRequest(string command, TimeSpan? timeout = null)
  {
    return new ProcessRunRequest(Guid.CreateVersion7(), Attempt: 1, command, timeout ?? DefaultTimeout, DefaultLimits);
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
    cgroups.EnableControllers();

    var terminals = new AttemptTerminals(wrapped, TimeProvider.System, NullLogger<AttemptTerminals>.Instance);
    return new ProcessRunner(wrapped, cgroups, Transfers, terminals, TestHolds.Create(terminals), TestPauses.Create(), TimeProvider.System, NullLogger<ProcessRunner>.Instance);
  }

  private sealed class FakeTransfers : IResourceTransfers
  {
    public InputsProblem? DownloadProblem { get; set; }

    public List<string> SeenOutputs { get; } = [];

    public async Task<InputsProblem?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct)
    {
      if (DownloadProblem is not null)
      {
        return DownloadProblem;
      }
      foreach (var input in inputs)
      {
        foreach (var file in input.Files)
        {
          var path = Path.Combine(workdir, input.Path, file);
          Directory.CreateDirectory(Path.GetDirectoryName(path)!);
          await File.WriteAllTextAsync(path, $"content of {input.Path}/{file}\n", ct);
        }
      }
      var manifest = Path.Combine(workdir, ResourceTransfers.InputsManifest);
      Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
      await File.WriteAllTextAsync(manifest, "[]", ct);
      return null;
    }

    public async Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct)
    {
      List<UploadedOutput> uploaded = [];
      foreach (var output in outputs)
      {
        var root = Path.Combine(workdir, output.Path);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
          SeenOutputs.Add($"{Path.GetRelativePath(workdir, file)}: {(await File.ReadAllTextAsync(file, ct)).Trim()}");
        }
        uploaded.Add(new UploadedOutput(output.Name, output.ResourceId, 1, new string('b', 64), ["x"], null));
      }
      return uploaded;
    }
  }
}
