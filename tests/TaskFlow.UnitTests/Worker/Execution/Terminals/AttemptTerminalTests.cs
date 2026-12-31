using System.Diagnostics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Resources;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Execution.Terminals;

public sealed class AttemptTerminalTests : IAsyncLifetime
{
  private static readonly TerminalSize Size = new(Columns: 100, Rows: 30);

  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-terminal-tests-{Guid.CreateVersion7():N}");
  private readonly CollectingOutputSink _sink = new();
  private CgroupTestRoot? _cgroupRoot;
  private AttemptTerminals? _terminals;
  private ProcessRunner? _runner;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private AttemptTerminals Terminals => _terminals!;

  public ValueTask InitializeAsync()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    SandboxEnvironment.SkipUnlessAvailable();
    _cgroupRoot = CgroupTestRoot.Create();
    var options = MsOptions.Create(new ProcessRunnerOptions { WorkRoot = _workRoot, CgroupRoot = _cgroupRoot.Path });
    var cgroups = new CgroupSubtree(options, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
    cgroups.EnsureLayout();
    cgroups.EnableControllers();
    _terminals = new AttemptTerminals(options, TimeProvider.System, NullLogger<AttemptTerminals>.Instance);
    _runner = new ProcessRunner(options, cgroups, new NoTransfers(), _terminals, TestHolds.Create(_terminals), TestPauses.Create(), TimeProvider.System, NullLogger<ProcessRunner>.Instance);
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
  public async Task Shell_IsInsideTheSandboxOfTheCommand()
  {
    var run = Start("touch here /tmp/in-tmp; exec sleep 300");
    await using var shell = await OpenAsync(run);

    await shell.RunAsync("ls /tmp; ls; ps -e -o comm=; echo job=$TASKFLOW_JOB_ID/$TASKFLOW_ATTEMPT home=$HOME path=$PATH");
    var text = await shell.UntilAsync("path=/");

    Assert.Contains("in-tmp", text);
    Assert.Contains("here", text);
    Assert.Contains("sleep", text);
    Assert.DoesNotContain("dotnet", text);
    Assert.Contains($"job={run.Request.JobId}/1 home={_workRoot}", text.ReplaceLineEndings(""));
    await run.CancelAsync();
  }

  [Fact]
  public async Task Shell_HasNoMoreRightsThanTheCommand()
  {
    var run = Start("exec sleep 300");
    await using var shell = await OpenAsync(run);

    await shell.RunAsync("grep -E 'CapEff|NoNewPrivs' /proc/self/status; touch /etc/x; mount -o remount,rw / || echo re''fused; ls /proc/2/root/tmp | wc -l; cat /proc/self/cgroup; echo e''nd");
    var text = await shell.UntilAsync("end");

    Assert.Contains("CapEff:\t0000000000000000", text);
    Assert.Contains("NoNewPrivs:\t1", text);
    Assert.Contains("Read-only file system", text);
    Assert.Contains("refused", text);
    Assert.Contains($"{run.Request.JobId}-1", text.ReplaceLineEndings(""));
    await run.CancelAsync();
  }

  [Fact]
  public async Task Shell_HasNoDescriptorsThatTheCommandDoesNotHave()
  {
    var run = Start("exec sleep 300");
    await using var shell = await OpenAsync(run);

    await shell.RunAsync("ls -l /proc/2/fd; echo com''mand; ls -l /proc/$$/fd; echo e''nd");
    var ofCommand = DescriptorTargets(await shell.UntilAsync("command\r\n"));
    var ofShell = DescriptorTargets(await shell.UntilAsync("end\r\n"));

    Assert.NotEmpty(ofCommand);
    Assert.StartsWith("/dev/pts/", Assert.Single(ofShell.Except(ofCommand)));
    await run.CancelAsync();
  }

  [Fact]
  public async Task CtrlC_StopsTheForegroundProgram_AndResizeReachesTheShell()
  {
    var run = Start("exec sleep 300");
    await using var shell = await OpenAsync(run);
    await shell.RunAsync("stty size");
    await shell.UntilAsync("30 100");

    await shell.RunAsync("PS1=pro''mpt; sh -c 'echo wait\"\"ing; exec sleep 200'");
    await shell.UntilAsync("waiting");
    await shell.Session.WriteAsync("\x03"u8.ToArray(), Ct);
    await shell.UntilAsync("prompt");
    shell.Session.Resize(new TerminalSize(Columns: 77, Rows: 22));
    await shell.RunAsync("stty size; echo стро''ка");

    Assert.Contains("22 77", await shell.UntilAsync("строка\r\n"));
    await run.CancelAsync();
  }

  [Fact]
  public async Task Exit_EndsTheSession_WithAllItsOutput_AndTheCommandGoesOn()
  {
    var run = Start("sleep 2; echo finished");
    await using var shell = await OpenAsync(run);

    await shell.RunAsync("seq 1 5000; echo last; exit 7");
    var text = await shell.ToEndAsync();

    Assert.Contains("4999\r\n5000\r\nlast\r\n", text);
    Assert.Equal(7, await shell.Session.Exited.WaitAsync(Ct));
    Assert.Equal(JobResult.Succeeded, (await run.Task).Result);
    Assert.Equal(["finished"], _sink.Stdout);
  }

  [Fact]
  public async Task Cancel_WithOpenShells_DoesNotWaitForTheGrace_AndLeavesNoProcesses()
  {
    var run = Start("exec sleep 300");
    await using var first = await OpenAsync(run);
    await using var second = await OpenAsync(run);
    await first.RunAsync("(trap '' HUP; exec sleep 301) & trap '' HUP TERM; echo r''eady");
    await first.UntilAsync("ready");
    await second.RunAsync("yes");
    await second.UntilAsync("y\r\ny");
    var stopwatch = Stopwatch.StartNew();

    var result = await run.CancelAsync();

    Assert.Equal(JobResult.Canceled, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Cancel took {stopwatch.Elapsed}.");
    Assert.False(Directory.Exists(CgroupOf(run.Request)));
    await first.Session.Exited.WaitAsync(Ct);
    await second.Session.Exited.WaitAsync(Ct);
  }

  [Fact]
  public async Task Shell_EndsWithTheCommand_AndANewOneIsNotOpened()
  {
    var run = Start("until [ -e stop ]; do sleep 0.1; done");
    await using var shell = await OpenAsync(run);

    await shell.RunAsync("touch stop; exec sleep 300");
    var result = await run.Task;

    Assert.Equal(JobResult.Succeeded, result.Result);
    await shell.Session.Exited.WaitAsync(Ct);
    await shell.ToEndAsync();
    Assert.Null(await Terminals.OpenAsync(run.Request.JobId, 1, Size, Ct));
    Assert.False(Directory.Exists(CgroupOf(run.Request)));
  }

  [Fact]
  public async Task OpeningDuringTheEnd_NeverLeavesAProcessBehind()
  {
    for (var i = 0; i < 8; i++)
    {
      var run = Start($"sleep 0.{i}");
      List<Task<TerminalSession?>> openings =
        [.. Enumerable.Range(0, 3).Select(_ => Terminals.OpenAsync(run.Request.JobId, 1, Size, Ct))];

      Assert.Equal(JobResult.Succeeded, (await run.Task).Result);

      foreach (var opening in openings)
      {
        if (await opening is { } session)
        {
          await session.Exited.WaitAsync(Ct);
        }
      }
      Assert.False(Directory.Exists(CgroupOf(run.Request)));
    }
  }

  [Fact]
  public async Task UnreadOutput_StopsOnlyTheTerminal()
  {
    var run = Start("sleep 1; echo finished");
    await using var shell = await OpenAsync(run);

    await shell.RunAsync("yes");

    Assert.Equal(JobResult.Succeeded, (await run.Task).Result);
    Assert.Equal(["finished"], _sink.Stdout);
  }

  [Fact]
  public async Task UnknownAttempt_HasNoTerminal() =>
    Assert.Null(await Terminals.OpenAsync(Guid.CreateVersion7(), 1, Size, Ct));

  private static HashSet<string> DescriptorTargets(string listing) =>
    [.. listing.Split("\r\n").Where(line => line.Contains(" -> ", StringComparison.Ordinal)).Select(line => line.Split(" -> ")[1].Trim('\''))];

  private string CgroupOf(ProcessRunRequest request) =>
    Path.Combine(_cgroupRoot!.Path, "jobs", $"{request.JobId}-{request.Attempt}");

  private RunningAttempt Start(string command)
  {
    var request = new ProcessRunRequest(
      Guid.CreateVersion7(), Attempt: 1, command, TimeSpan.FromMinutes(1), new AttemptLimits(MemoryMiB: 512, CpuMillis: 4000));
    var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    return new RunningAttempt(request, _runner!.RunAsync(request, _sink, cancel.Token), cancel);
  }

  private async Task<Shell> OpenAsync(RunningAttempt run)
  {
    while (!run.Task.IsCompleted)
    {
      if (await Terminals.OpenAsync(run.Request.JobId, 1, Size, Ct) is { } session)
      {
        return new Shell(session);
      }
      await Task.Delay(20, Ct);
    }
    throw new InvalidOperationException($"The attempt ended before the terminal opened: {await run.Task}.");
  }

  private sealed record RunningAttempt(ProcessRunRequest Request, Task<ProcessRunResult> Task, CancellationTokenSource Cancel)
  {
    public async Task<ProcessRunResult> CancelAsync()
    {
      await Cancel.CancelAsync();
      return await Task;
    }
  }

  private sealed class Shell(TerminalSession session) : IAsyncDisposable
  {
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private readonly StringBuilder _text = new();

    public TerminalSession Session => session;

    public ValueTask RunAsync(string line) => session.WriteAsync(Encoding.UTF8.GetBytes(line + "\r"), Ct);

    public async Task<string> UntilAsync(string expected)
    {
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      timeout.CancelAfter(TimeSpan.FromSeconds(10));
      try
      {
        while (!_text.ToString().Contains(expected, StringComparison.Ordinal))
        {
          Assert.True(await ReadAsync(timeout.Token), $"The terminal closed before '{expected}': {_text}");
        }
      }
      catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
      {
        Assert.Fail($"No '{expected}' in the terminal: {_text}");
      }
      var text = _text.ToString();
      var end = text.IndexOf(expected, StringComparison.Ordinal) + expected.Length;
      _text.Remove(0, end);
      return text[..end];
    }

    public async Task<string> ToEndAsync()
    {
      while (await ReadAsync(Ct))
      {
      }
      return _text.ToString();
    }

    public ValueTask DisposeAsync() => session.DisposeAsync();

    private async Task<bool> ReadAsync(CancellationToken ct)
    {
      var result = await session.Output.ReadAsync(ct);
      foreach (var segment in result.Buffer)
      {
        var chars = new char[segment.Length + 1];
        _text.Append(chars, 0, _decoder.GetChars(segment.Span, chars, flush: false));
      }
      session.Output.AdvanceTo(result.Buffer.End);
      return !result.IsCompleted;
    }
  }

  private sealed class NoTransfers : IResourceTransfers
  {
    public Task<InputsProblem?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct) =>
      Task.FromResult<InputsProblem?>(null);

    public Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct) =>
      Task.FromResult<IReadOnlyList<UploadedOutput>>([]);
  }
}
