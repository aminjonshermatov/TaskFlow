using Microsoft.Extensions.Options;

namespace TaskFlow.Worker.Execution.Cgroups;

internal sealed partial class CgroupSubtree(
  IOptions<ProcessRunnerOptions> processRunnerOptions,
  TimeProvider timeProvider,
  ILogger<CgroupSubtree> logger)
{
  private const string CgroupMount = "/sys/fs/cgroup";
  private const string WorkerLeaf = "worker";
  private const string JobsDir = "jobs";
  private const int MaxMovePasses = 20;

  private static readonly string[] RequiredControllers = ["memory", "cpu"];

  private readonly ProcessRunnerOptions _options = processRunnerOptions.Value;
  private readonly Lazy<string> _root = new(() => ResolveRoot(processRunnerOptions.Value));

  public string Root => _root.Value;

  private string WorkerLeafPath => Path.Combine(Root, WorkerLeaf);

  private string JobsPath => Path.Combine(Root, JobsDir);

  public async Task InitializeAsync(CancellationToken ct)
  {
    EnsureLayout();
    await MoveSelfToWorkerLeafAsync(ct);
    await MoveRootProcessesToWorkerLeafAsync(ct);
    EnableControllers();
    await CleanupStaleAsync(ct);
    LogInitialized(Root);
  }

  public void EnsureLayout()
  {
    if (!OperatingSystem.IsLinux())
    {
      throw new CgroupUnavailableException("cgroup v2 requires Linux.");
    }

    string root;
    try
    {
      root = Root;
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
    {
      throw new CgroupUnavailableException($"Cannot determine the worker cgroup: {e.Message}", e);
    }

    if (!File.Exists(Path.Combine(root, "cgroup.procs")))
    {
      throw new CgroupUnavailableException($"'{root}' is not a cgroup v2 directory.");
    }

    try
    {
      Directory.CreateDirectory(WorkerLeafPath);
      Directory.CreateDirectory(JobsPath);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
      throw new CgroupUnavailableException(
        $"Cgroup '{root}' is not delegated to this user (cannot create children): {e.Message}. " +
        "Locally run under: systemd-run --user --scope -p Delegate=yes …", e);
    }

    if (!File.Exists(Path.Combine(JobsPath, "cgroup.kill")))
    {
      throw new CgroupUnavailableException("No cgroup.kill: Linux 5.14+ is required.");
    }
  }

  public async Task MoveSelfToWorkerLeafAsync(CancellationToken ct)
  {
    string procs = Path.Combine(WorkerLeafPath, "cgroup.procs");
    try
    {
      await File.WriteAllTextAsync(procs, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
      throw new CgroupUnavailableException($"Cannot move the worker into '{WorkerLeafPath}': {e.Message}", e);
    }
  }

  public async Task MoveRootProcessesToWorkerLeafAsync(CancellationToken ct)
  {
    string rootProcs = Path.Combine(Root, "cgroup.procs");
    string leafProcs = Path.Combine(WorkerLeafPath, "cgroup.procs");
    string[] left = [];
    string? error = null;
    for (var pass = 0; pass < MaxMovePasses; pass++)
    {
      left = await File.ReadAllLinesAsync(rootProcs, ct);
      if (left.Length == 0)
      {
        return;
      }

      foreach (string pid in left)
      {
        try
        {
          await File.WriteAllTextAsync(leafProcs, pid, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
          error = e.Message;
        }
      }
    }

    throw new CgroupUnavailableException(
      $"Cannot move processes {string.Join(", ", left)} out of '{Root}': {error}. " +
      "Resource limits need a cgroup without processes of its own.");
  }

  public void EnableControllers()
  {
    EnableControllers(Root);
    EnableControllers(JobsPath);
  }

  public async Task<int> CleanupStaleAsync(CancellationToken ct)
  {
    if (!Directory.Exists(JobsPath))
    {
      return 0;
    }

    int removed = 0;
    foreach (string path in Directory.EnumerateDirectories(JobsPath))
    {
      var cgroup = new JobCgroup(path, timeProvider);
      try
      {
        await cgroup.KillAsync(ct);
        if (!await cgroup.WaitUntilEmptyAsync(_options.CgroupDrainTimeout, ct))
        {
          LogStaleNotDrained(path, _options.CgroupDrainTimeout);
          continue;
        }

        cgroup.Delete();
        removed++;
        LogStaleRemoved(path);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        LogStaleCleanupFailed(e, path);
      }
    }

    return removed;
  }

  public async Task<bool> KillAttemptAsync(Guid jobId, int attempt, CancellationToken ct)
  {
    var cgroup = new JobCgroup(Path.Combine(JobsPath, $"{jobId}-{attempt}"), timeProvider);
    try
    {
      await cgroup.KillAsync(ct);
      return true;
    }
    catch (Exception e) when (e is DirectoryNotFoundException or FileNotFoundException)
    {
      return false;
    }
  }

  public JobCgroup CreateAttempt(Guid jobId, int attempt)
  {
    string path = Path.Combine(JobsPath, $"{jobId}-{attempt}");
    if (Directory.Exists(path))
    {
      throw new IOException($"Cgroup '{path}' already exists.");
    }

    var cgroup = new JobCgroup(path, timeProvider);
    cgroup.Create();
    return cgroup;
  }

  private static void EnableControllers(string path)
  {
    try
    {
      string[] available = File.ReadAllText(Path.Combine(path, "cgroup.controllers")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
      string[] missing = [.. RequiredControllers.Except(available)];
      if (missing.Length > 0)
      {
        throw new CgroupUnavailableException(
          $"Cgroup '{path}' has no {string.Join(" and ", missing)} controller, so attempts cannot be limited.");
      }

      File.WriteAllText(
        Path.Combine(path, "cgroup.subtree_control"),
        string.Join(' ', RequiredControllers.Select(controller => $"+{controller}")));
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
      throw new CgroupUnavailableException($"Cannot enable the memory and cpu controllers in '{path}': {e.Message}", e);
    }
  }

  private static string ResolveRoot(ProcessRunnerOptions options)
  {
    if (!string.IsNullOrEmpty(options.CgroupRoot))
    {
      return options.CgroupRoot;
    }

    foreach (string line in File.ReadLines("/proc/self/cgroup"))
    {
      if (line.StartsWith("0::", StringComparison.Ordinal))
      {
        string own = Path.TrimEndingDirectorySeparator(CgroupMount + line["0::".Length..]);
        return Path.GetFileName(own) == WorkerLeaf
            && Path.GetDirectoryName(own) is { } parent
            && Directory.Exists(Path.Combine(parent, JobsDir))
          ? parent
          : own;
      }
    }

    throw new InvalidOperationException("No cgroup v2 entry in /proc/self/cgroup (cgroup v1 or hybrid mode?).");
  }

  [LoggerMessage(1, LogLevel.Information, "Cgroup subtree ready at {Root}.")]
  private partial void LogInitialized(string root);

  [LoggerMessage(2, LogLevel.Information, "Removed leftover attempt cgroup {Path}.")]
  private partial void LogStaleRemoved(string path);

  [LoggerMessage(3, LogLevel.Warning, "Leftover attempt cgroup {Path} still has processes after {Timeout}; left in place.")]
  private partial void LogStaleNotDrained(string path, TimeSpan timeout);

  [LoggerMessage(4, LogLevel.Warning, "Cannot clean up leftover attempt cgroup {Path}.")]
  private partial void LogStaleCleanupFailed(Exception exception, string path);
}
