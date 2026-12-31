using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Holds;
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Resources;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Execution.Holds;

public sealed class SandboxHoldTests : IAsyncLifetime
{
  private static readonly SandboxHold Hold = new(15, [JobResult.Failed, JobResult.TimedOut, JobResult.OutOfMemory]);

  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-hold-tests-{Guid.CreateVersion7():N}");
  private readonly FakeTimeProvider _time = new();
  private CgroupTestRoot? _cgroupRoot;
  private AttemptTerminals? _terminals;
  private SandboxHolds? _holds;
  private ProcessRunner? _runner;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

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
    _holds = TestHolds.Create(_terminals, maxHeld: 1, _time);
    _runner = new ProcessRunner(options, cgroups, new NoTransfers(), _terminals, _holds, TestPauses.Create(), TimeProvider.System, NullLogger<ProcessRunner>.Instance);
    return ValueTask.CompletedTask;
  }

  public async ValueTask DisposeAsync()
  {
    if (_holds is not null)
    {
      await _holds.StopAsync(CancellationToken.None);
    }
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
  public async Task FailedAttempt_KeepsItsFiles_AndLosesItsProcesses()
  {
    var request = Request("echo from-workdir > a; echo from-tmp > /tmp/b; sleep 1003 & exit 3");

    var result = await RunAsync(request);

    Assert.Equal((JobResult.Failed, 3, false), (result.Result, result.ExitCode, result.HoldRefused));
    Assert.NotNull(result.Sandbox);
    Assert.Equal(_time.GetUtcNow() + TimeSpan.FromMinutes(15), result.Sandbox.Until, TimeSpan.FromSeconds(5));
    await using var session = await _terminals!.OpenAsync(request.JobId, 1, new TerminalSize(200, 50), Ct);
    Assert.NotNull(session);
    await session.WriteAsync(Encoding.UTF8.GetBytes("cat a /tmp/b; echo sleeping=$(pgrep -c -f 'sleep 100[3]'); touch /etc/x; echo job=$TASKFLOW_JOB_ID; echo e''nd\r"), Ct);
    var text = await UntilAsync(session, "end\r\n");
    Assert.Contains("from-workdir", text);
    Assert.Contains("from-tmp", text);
    Assert.Contains("sleeping=0", text);
    Assert.Contains("Read-only file system", text);
    Assert.Contains($"job={request.JobId}", text);

    result.Sandbox.Release();
    await result.Sandbox.Completion;

    Assert.True(session.AttemptEnded.IsCancellationRequested);
    AssertNothingIsLeft();
  }

  [Theory]
  [InlineData("sleep 300", 1, JobResult.TimedOut)]
  [InlineData("x=$(head -c 200M /dev/zero | tr '\\0' a)", 60, JobResult.OutOfMemory)]
  public async Task TimedOutAndOutOfMemory_AreHeldToo(string command, int timeoutSeconds, JobResult expected)
  {
    var request = Request(command) with { Timeout = TimeSpan.FromSeconds(timeoutSeconds), Limits = new AttemptLimits(MemoryMiB: 64, CpuMillis: 4000) };

    var result = await RunAsync(request);

    Assert.Equal(expected, result.Result);
    Assert.NotNull(result.Sandbox);
    await using (var session = await _terminals!.OpenAsync(request.JobId, 1, new TerminalSize(80, 24), Ct))
    {
      Assert.NotNull(session);
    }
    await result.Sandbox.DisposeAsync();
    AssertNothingIsLeft();
  }

  [Fact]
  public async Task OutOfMemoryInAHeldSandbox_DoesNotRemoveIt()
  {
    var request = Request("exit 1") with { Limits = new AttemptLimits(MemoryMiB: 64, CpuMillis: 4000) };
    var result = await RunAsync(request);
    await using var session = await _terminals!.OpenAsync(request.JobId, 1, new TerminalSize(80, 24), Ct);

    await session!.WriteAsync("head -c 200M /dev/zero | sort > /dev/null; echo sur''vived\r"u8.ToArray(), Ct);
    await UntilAsync(session, "survived");

    Assert.False(result.Sandbox!.Completion.IsCompleted);
  }

  [Theory]
  [InlineData("exit 0", JobResult.Succeeded)]
  [InlineData("exit 1", JobResult.Failed)]
  public async Task ResultThatIsNotListed_IsNotHeld(string command, JobResult expected)
  {
    var result = await RunAsync(Request(command) with { Hold = new SandboxHold(15, [JobResult.TimedOut]) });

    Assert.Equal((expected, false), (result.Result, result.HoldRefused));
    Assert.Null(result.Sandbox);
    AssertNothingIsLeft();
  }

  [Fact]
  public async Task WithoutAFreePlace_TheAttemptIsRefused_UntilOneIsReleased()
  {
    var first = await RunAsync(Request("exit 1"));
    var refused = await RunAsync(Request("exit 1"));

    Assert.NotNull(first.Sandbox);
    Assert.Null(refused.Sandbox);
    Assert.True(refused.HoldRefused);

    Assert.Equal(1, _holds!.Release(first.Sandbox.JobId));
    await first.Sandbox.Completion;
    var next = await RunAsync(Request("exit 1"));

    Assert.NotNull(next.Sandbox);
  }

  [Fact]
  public async Task SandboxIsRemovedWhenItsTimeIsOver()
  {
    var result = await RunAsync(Request("exit 1"));

    _time.Advance(TimeSpan.FromMinutes(14));
    Assert.False(result.Sandbox!.Completion.IsCompleted);
    _time.Advance(TimeSpan.FromMinutes(1));

    await result.Sandbox.Completion.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    AssertNothingIsLeft();
  }

  [Fact]
  public async Task StoppingWorker_RemovesTheSandbox_AndHoldsNoMore()
  {
    await RunAsync(Request("exit 1"));

    await _holds!.StopAsync(Ct);
    var late = await RunAsync(Request("exit 1"));

    Assert.True(late.HoldRefused);
    AssertNothingIsLeft();
  }

  [Fact]
  public async Task SandboxThatWasNotKept_IsRemovedByDispose()
  {
    var result = await RunAsync(Request("exit 1"));

    await result.Sandbox!.DisposeAsync();

    AssertNothingIsLeft();
  }

  private static ProcessRunRequest Request(string command) =>
    new(Guid.CreateVersion7(), Attempt: 1, command, TimeSpan.FromMinutes(1), new AttemptLimits(MemoryMiB: 512, CpuMillis: 4000)) { Hold = Hold };

  private async Task<ProcessRunResult> RunAsync(ProcessRunRequest request)
  {
    var run = _runner!.RunAsync(request, new CollectingOutputSink(), Ct);
    while (await Task.WhenAny(run, Task.Delay(20, Ct)) != run)
    {
      _time.Advance(TimeSpan.FromMilliseconds(20));
    }
    return await run;
  }

  private void AssertNothingIsLeft()
  {
    Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_cgroupRoot!.Path, "jobs")));
    Assert.Empty(Directory.EnumerateDirectories(_workRoot).SelectMany(Directory.EnumerateFileSystemEntries));
  }

  private static async Task<string> UntilAsync(TerminalSession session, string expected)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(15));
    var text = new StringBuilder();
    while (!text.ToString().Contains(expected, StringComparison.Ordinal))
    {
      var read = await session.Output.ReadAsync(timeout.Token);
      foreach (var segment in read.Buffer)
      {
        text.Append(Encoding.UTF8.GetString(segment.Span));
      }
      session.Output.AdvanceTo(read.Buffer.End);
      Assert.False(read.IsCompleted, $"The terminal closed before '{expected}': {text}");
    }
    return text.ToString();
  }

  private sealed class NoTransfers : IResourceTransfers
  {
    public Task<InputsProblem?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct) =>
      Task.FromResult<InputsProblem?>(null);

    public Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct) =>
      Task.FromResult<IReadOnlyList<UploadedOutput>>([]);
  }
}
