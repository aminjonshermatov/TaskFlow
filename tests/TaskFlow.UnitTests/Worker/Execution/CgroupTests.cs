using System.Diagnostics;

using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Execution;

public sealed class CgroupTests : IAsyncLifetime
{
  private CgroupTestRoot? _root;

  private CgroupTestRoot Root => _root ?? throw new InvalidOperationException("Not initialized.");
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public ValueTask InitializeAsync()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    _root = CgroupTestRoot.Create();
    return ValueTask.CompletedTask;
  }

  public async ValueTask DisposeAsync()
  {
    if (_root is not null)
    {
      await _root.DisposeAsync();
    }
  }

  [Fact]
  public void EnsureLayoutCreatesWorkerAndJobs()
  {
    var subtree = CreateSubtree(Root.Path);

    subtree.EnsureLayout();

    Assert.True(Directory.Exists(Path.Combine(Root.Path, "worker")));
    Assert.True(Directory.Exists(Path.Combine(Root.Path, "jobs")));
  }

  [Fact]
  public void EnsureLayoutRejectsNonCgroupDirectory()
  {
    string notCgroup = Path.Combine(Path.GetTempPath(), $"taskflow-not-cgroup-{Guid.CreateVersion7():N}");
    var subtree = CreateSubtree(notCgroup);

    var e = Assert.Throws<CgroupUnavailableException>(subtree.EnsureLayout);
    Assert.Contains("not a cgroup v2", e.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void CreateAndDeleteAttempt()
  {
    var subtree = CreateReadySubtree();

    var cgroup = subtree.CreateAttempt(Guid.CreateVersion7(), attempt: 1);

    Assert.True(File.Exists(cgroup.ProcsFile));

    cgroup.Delete();

    Assert.False(Directory.Exists(cgroup.Path));
  }

  [Fact]
  public void CreateAttemptTwiceFails()
  {
    var subtree = CreateReadySubtree();
    var jobId = Guid.CreateVersion7();
    subtree.CreateAttempt(jobId, attempt: 1);

    Assert.Throws<IOException>(() => subtree.CreateAttempt(jobId, attempt: 1));
  }

  [Fact]
  public async Task ProcessesOfTheRootMoveToTheWorkerLeafSoControllersCanBeEnabled()
  {
    var subtree = CreateSubtree(Root.Path);
    subtree.EnsureLayout();
    using var process = await CgroupTestRoot.StartInCgroupAsync(Path.Combine(Root.Path, "cgroup.procs"), "sleep 999", Ct);
    Assert.Throws<CgroupUnavailableException>(subtree.EnableControllers);

    await subtree.MoveRootProcessesToWorkerLeafAsync(Ct);
    subtree.EnableControllers();

    var moved = await File.ReadAllLinesAsync(Path.Combine(Root.Path, "worker", "cgroup.procs"), Ct);
    Assert.Contains(process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), moved);
    var enabled = await File.ReadAllTextAsync(Path.Combine(Root.Path, "jobs", "cgroup.subtree_control"), Ct);
    Assert.Equal(["cpu", "memory"], enabled.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));
  }

  [Fact]
  public void CgroupWithoutControllersIsRejected()
  {
    var subtree = CreateSubtree(Directory.CreateDirectory(Path.Combine(Root.Path, "bare")).FullName);
    subtree.EnsureLayout();

    var e = Assert.Throws<CgroupUnavailableException>(subtree.EnableControllers);

    Assert.Contains("memory and cpu", e.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task LimitsAreWrittenToTheAttemptCgroup()
  {
    var cgroup = CreateReadySubtree().CreateAttempt(Guid.CreateVersion7(), attempt: 1);

    await cgroup.ApplyAsync(new AttemptLimits(MemoryMiB: 64, CpuMillis: 1500), Ct);

    async Task<string> ReadAsync(string name) => (await File.ReadAllTextAsync(Path.Combine(cgroup.Path, name), Ct)).Trim();
    Assert.Equal("67108864", await ReadAsync("memory.max"));
    Assert.Equal("1", await ReadAsync("memory.oom.group"));
    Assert.Equal("150000 100000", await ReadAsync("cpu.max"));
  }

  [Fact]
  public async Task ProcessInsideIsListed()
  {
    var cgroup = CreateReadySubtree().CreateAttempt(Guid.CreateVersion7(), attempt: 1);

    using var process = await CgroupTestRoot.StartInCgroupAsync(cgroup.ProcsFile, "sleep 999", Ct);

    var pids = await cgroup.ReadProcessIdsAsync(Ct);
    Assert.Contains(process.Id, pids);
  }

  [Fact]
  public async Task KillTakesOrphansToo()
  {
    var cgroup = CreateReadySubtree().CreateAttempt(Guid.CreateVersion7(), attempt: 1);
    using var process = await CgroupTestRoot.StartInCgroupAsync(cgroup.ProcsFile, "sleep 999 & sleep 998", Ct);
    await WaitForAsync(async () => (await cgroup.ReadProcessIdsAsync(Ct)).Count >= 2);

    var stopwatch = Stopwatch.StartNew();
    await cgroup.KillAsync(Ct);
    bool empty = await cgroup.WaitUntilEmptyAsync(TimeSpan.FromSeconds(5), Ct);

    Assert.True(empty);
    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"Took {stopwatch.Elapsed}.");
    Assert.Empty(await cgroup.ReadProcessIdsAsync(Ct));

    cgroup.Delete();
    Assert.False(Directory.Exists(cgroup.Path));
  }

  [Fact]
  public async Task WaitUntilEmptyReturnsFalseOnTimeout()
  {
    var cgroup = CreateReadySubtree().CreateAttempt(Guid.CreateVersion7(), attempt: 1);
    using var process = await CgroupTestRoot.StartInCgroupAsync(cgroup.ProcsFile, "sleep 999", Ct);

    bool empty = await cgroup.WaitUntilEmptyAsync(TimeSpan.FromMilliseconds(200), Ct);

    Assert.False(empty);
  }

  [Fact]
  public async Task WaitUntilEmptyOnEmptyCgroupReturnsImmediately()
  {
    var cgroup = CreateReadySubtree().CreateAttempt(Guid.CreateVersion7(), attempt: 1);

    bool empty = await cgroup.WaitUntilEmptyAsync(TimeSpan.Zero, Ct);

    Assert.True(empty);
  }

  [Fact]
  public async Task DeletePopulatedCgroupFails()
  {
    var cgroup = CreateReadySubtree().CreateAttempt(Guid.CreateVersion7(), attempt: 1);
    using var process = await CgroupTestRoot.StartInCgroupAsync(cgroup.ProcsFile, "sleep 999", Ct);

    Assert.Throws<IOException>(cgroup.Delete);
  }

  [Fact]
  public async Task CleanupStaleKillsAndRemovesLeftovers()
  {
    var subtree = CreateReadySubtree();
    var leftover = subtree.CreateAttempt(Guid.CreateVersion7(), attempt: 3);
    using var process = await CgroupTestRoot.StartInCgroupAsync(leftover.ProcsFile, "sleep 999 & sleep 998", Ct);

    int removed = await subtree.CleanupStaleAsync(Ct);

    Assert.Equal(1, removed);
    Assert.False(Directory.Exists(leftover.Path));
  }

  private CgroupSubtree CreateReadySubtree()
  {
    var subtree = CreateSubtree(Root.Path);
    subtree.EnsureLayout();
    subtree.EnableControllers();
    return subtree;
  }

  internal static CgroupSubtree CreateSubtree(string root)
  {
    var options = MsOptions.Create(new ProcessRunnerOptions { CgroupRoot = root });
    return new CgroupSubtree(options, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
  }

  private static async Task WaitForAsync(Func<Task<bool>> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(5));
    while (!await condition())
    {
      await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
    }
  }
}

[CollectionDefinition(nameof(MovesTestProcess), DisableParallelization = true)]
public sealed class MovesTestProcess;

[Collection(nameof(MovesTestProcess))]
public sealed class CgroupMoveSelfTests
{
  [Fact]
  public async Task MoveSelfToWorkerLeaf()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    var ct = TestContext.Current.CancellationToken;
    string original = CgroupEnvironment.RunnerCgroupPath;
    await using var root = CgroupTestRoot.Create();
    var subtree = CgroupTests.CreateSubtree(root.Path);
    subtree.EnsureLayout();

    try
    {
      await subtree.MoveSelfToWorkerLeafAsync(ct);

      var pids = await File.ReadAllLinesAsync(Path.Combine(root.Path, "worker", "cgroup.procs"), ct);
      Assert.Contains(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), pids);
    }
    finally
    {
      await File.WriteAllTextAsync(
        Path.Combine(original, "cgroup.procs"),
        Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ct);
    }
  }
}
