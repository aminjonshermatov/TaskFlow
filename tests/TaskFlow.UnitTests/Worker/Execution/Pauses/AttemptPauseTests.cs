using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Pauses;
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Resources;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Execution.Pauses;

public sealed class AttemptPauseTests : IAsyncLifetime
{
  private const string Counter = "i=0; while [ ! -e stop ]; do i=$((i+1)); echo $i > n; sleep 0.02; done; echo done";

  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-pause-tests-{Guid.CreateVersion7():N}");
  private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
  private readonly ConcurrentQueue<AttemptPauseChanged> _changes = new();
  private readonly CollectingOutputSink _sink = new();
  private readonly CancellationTokenSource _cancel = new();
  private CgroupTestRoot? _cgroupRoot;
  private AttemptTerminals? _terminals;
  private AttemptPauses? _pauses;
  private ProcessRunner? _runner;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private AttemptPauses Pauses => _pauses!;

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
    _pauses = TestPauses.Create(_time);
    _runner = new ProcessRunner(
      options, cgroups, new NoTransfers(), _terminals, TestHolds.Create(_terminals), _pauses, TimeProvider.System, NullLogger<ProcessRunner>.Instance);
    return ValueTask.CompletedTask;
  }

  public async ValueTask DisposeAsync()
  {
    _cancel.Dispose();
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
  public async Task PausedCommand_StandsStill_WhileATerminalWorks_AndGoesOnFromTheSamePlace()
  {
    var (request, run) = await StartAsync(Counter);

    Assert.True(await Pauses.PauseAsync(request.JobId, 1));
    var stopped = await CountAsync(request);
    await using (var shell = await _terminals!.OpenAsync(request.JobId, 1, new TerminalSize(200, 50), Ct))
    {
      Assert.NotNull(shell);
      await shell.WriteAsync("sleep 0.3; echo n=$(cat n); touch stop; echo e''nd\r"u8.ToArray(), Ct);
      Assert.Contains($"n={stopped}\r\n", await UntilAsync(shell, "end\r\n"));
    }
    Assert.Equal(stopped, await CountAsync(request));
    Assert.False(run.IsCompleted);

    Assert.True(await Pauses.ResumeAsync(request.JobId, 1));
    var result = await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);

    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal(["done"], _sink.Stdout);
    Assert.Equal(2, _changes.Count);
    AssertNothingIsLeft();
  }

  [Fact]
  public async Task Pause_DoesNotUseUpTheTimeout()
  {
    var (request, run) = await StartAsync("exec sleep 300", timeout: TimeSpan.FromMinutes(2));
    _time.Advance(TimeSpan.FromMinutes(1));
    await Pauses.PauseAsync(request.JobId, 1);
    _time.Advance(TimeSpan.FromMinutes(10));
    await Pauses.ResumeAsync(request.JobId, 1);

    _time.Advance(TimeSpan.FromSeconds(59));
    await Task.Delay(200, Ct);
    Assert.False(run.IsCompleted);
    _time.Advance(TimeSpan.FromSeconds(2));

    Assert.Equal(JobResult.TimedOut, (await run.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Result);
  }

  [Fact]
  public async Task PauseLimit_IsSharedByAllPauses_AndTheCommandGoesOnByItself()
  {
    var (request, run) = await StartAsync(Counter, timeout: TimeSpan.FromHours(2));
    var start = _time.GetUtcNow();
    await Pauses.PauseAsync(request.JobId, 1);
    Assert.False(await Pauses.PauseAsync(request.JobId, 1));
    _time.Advance(TimeSpan.FromMinutes(20));
    await Pauses.ResumeAsync(request.JobId, 1);
    Assert.False(await Pauses.ResumeAsync(request.JobId, 1));
    await Pauses.PauseAsync(request.JobId, 1);
    var stopped = await CountAsync(request);

    _time.Advance(TimeSpan.FromMinutes(10));
    await WaitUntilAsync(async () => await CountAsync(request) > stopped && _changes.Count == 4);

    Assert.False(await Pauses.PauseAsync(request.JobId, 1));
    Assert.Equal(
      [
        new AttemptPauseChanged(request.JobId, 1, 1, start, start.AddMinutes(30), 0),
        new AttemptPauseChanged(request.JobId, 1, 2, null, null, 1200),
        new AttemptPauseChanged(request.JobId, 1, 3, start.AddMinutes(20), start.AddMinutes(30), 1200),
        new AttemptPauseChanged(request.JobId, 1, 4, null, null, 1800),
      ],
      _changes);
    await _cancel.CancelAsync();
    await run;
  }

  [Fact]
  public async Task CancelOfAPausedCommand_DoesNotWaitForTheGrace()
  {
    var (request, run) = await StartAsync("trap 'echo stopping; exit 0' TERM; while :; do sleep 0.05; done");
    await Pauses.PauseAsync(request.JobId, 1);
    var stopwatch = Stopwatch.StartNew();

    await _cancel.CancelAsync();
    var result = await run;

    Assert.Equal(JobResult.Canceled, result.Result);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"Cancel took {stopwatch.Elapsed}.");
    Assert.Equal(["stopping"], _sink.Stdout);
    Assert.False(await Pauses.ResumeAsync(request.JobId, 1));
    AssertNothingIsLeft();
  }

  [Fact]
  public async Task MemoryUsedByATerminal_KillsAPausedAttemptToo_AndItsSandboxCanBeHeld()
  {
    var (request, run) = await StartAsync("exec sleep 300", memoryMiB: 64, hold: new SandboxHold(5, [JobResult.OutOfMemory]));
    await Pauses.PauseAsync(request.JobId, 1);
    await using var shell = await _terminals!.OpenAsync(request.JobId, 1, new TerminalSize(80, 24), Ct);

    await shell!.WriteAsync("x=$(head -c 200M /dev/zero | tr '\\0' a)\r"u8.ToArray(), Ct);

    var result = await run.WaitAsync(TimeSpan.FromSeconds(20), Ct);
    Assert.Equal(JobResult.OutOfMemory, result.Result);
    Assert.NotNull(result.Sandbox);
    await result.Sandbox.DisposeAsync();
    AssertNothingIsLeft();
  }

  private async Task<(ProcessRunRequest Request, Task<ProcessRunResult> Run)> StartAsync(
    string command, TimeSpan? timeout = null, int memoryMiB = 512, SandboxHold? hold = null)
  {
    var request = new ProcessRunRequest(
      Guid.CreateVersion7(), Attempt: 1, "echo up > ready; " + command, timeout ?? TimeSpan.FromMinutes(5), new AttemptLimits(memoryMiB, CpuMillis: 4000))
    {
      Hold = hold,
      PauseChanged = change =>
      {
        _changes.Enqueue(change);
        return Task.CompletedTask;
      },
    };
    var run = _runner!.RunAsync(request, _sink, _cancel.Token);
    await WaitUntilAsync(() => Task.FromResult(File.Exists(FileOf(request, "ready"))));
    await Task.Delay(100, Ct);
    return (request, run);
  }

  private string FileOf(ProcessRunRequest request, string name) => Path.Combine(_workRoot, request.JobId.ToString(), "1", name);

  private async Task<int> CountAsync(ProcessRunRequest request)
  {
    while (true)
    {
      if (int.TryParse(await File.ReadAllTextAsync(FileOf(request, "n"), Ct), out var count))
      {
        return count;
      }
      await Task.Delay(5, Ct);
    }
  }

  private static async Task WaitUntilAsync(Func<Task<bool>> condition)
  {
    var stopwatch = Stopwatch.StartNew();
    while (!await condition())
    {
      Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), "The condition was not met in time.");
      await Task.Delay(10, Ct);
    }
  }

  private void AssertNothingIsLeft() =>
    Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_cgroupRoot!.Path, "jobs")));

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
