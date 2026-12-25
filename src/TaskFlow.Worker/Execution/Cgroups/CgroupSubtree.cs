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

  private readonly ProcessRunnerOptions _options = processRunnerOptions.Value;
  private readonly Lazy<string> _root = new(() => ResolveRoot(processRunnerOptions.Value));

  public string Root => _root.Value;

  private string WorkerLeafPath => Path.Combine(Root, WorkerLeaf);

  private string JobsPath => Path.Combine(Root, JobsDir);

  public async Task InitializeAsync(CancellationToken ct)
  {
    EnsureLayout();
    await MoveSelfToWorkerLeafAsync(ct);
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

    Directory.CreateDirectory(path);
    return new JobCgroup(path, timeProvider);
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
        return Path.TrimEndingDirectorySeparator(CgroupMount + line["0::".Length..]);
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
