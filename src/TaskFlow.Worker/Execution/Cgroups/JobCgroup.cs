using System.Globalization;

namespace TaskFlow.Worker.Execution.Cgroups;

internal sealed class JobCgroup(string path, TimeProvider timeProvider)
{
  private const long CpuPeriodMicroseconds = 100_000;

  private const string CommandLeaf = "command";
  private const string TerminalLeaf = "terminal";

  private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

  public string Path { get; } = path;

  public string ProcsFile => FileOf(CommandLeaf, "cgroup.procs");
  public string TerminalProcsFile => FileOf(TerminalLeaf, "cgroup.procs");
  private string KillFile => System.IO.Path.Combine(Path, "cgroup.kill");
  private string EventsFile => System.IO.Path.Combine(Path, "cgroup.events");

  public void Create()
  {
    Directory.CreateDirectory(FileOf(CommandLeaf));
    Directory.CreateDirectory(FileOf(TerminalLeaf));
  }

  public Task FreezeCommandAsync(CancellationToken ct) => WriteAsync(FileOf(CommandLeaf, "cgroup.freeze"), "1", ct);

  public Task ThawCommandAsync(CancellationToken ct) => WriteAsync(FileOf(CommandLeaf, "cgroup.freeze"), "0", ct);

  public async Task ApplyAsync(AttemptLimits limits, CancellationToken ct)
  {
    long memoryBytes = limits.MemoryMiB * 1024L * 1024L;
    long cpuQuota = limits.CpuMillis * CpuPeriodMicroseconds / 1000;
    await WriteAsync("memory.max", memoryBytes.ToString(CultureInfo.InvariantCulture), ct);
    if (File.Exists(FileOf("memory.swap.max")))
    {
      await WriteAsync("memory.swap.max", "0", ct);
    }
    await WriteAsync("memory.oom.group", "1", ct);
    await WriteAsync("cpu.max", string.Create(CultureInfo.InvariantCulture, $"{cpuQuota} {CpuPeriodMicroseconds}"), ct);
  }

  public Task KillSingleProcessOnOomAsync(CancellationToken ct) => WriteAsync("memory.oom.group", "0", ct);

  public async Task<bool> WasKilledByMemoryLimitAsync(CancellationToken ct)
  {
    foreach (string line in await File.ReadAllLinesAsync(FileOf("memory.events"), ct))
    {
      if (line.StartsWith("oom_kill ", StringComparison.Ordinal))
      {
        return line.AsSpan("oom_kill ".Length).Trim() is not "0";
      }
    }

    return false;
  }

  public async Task<IReadOnlyList<int>> ReadProcessIdsAsync(CancellationToken ct)
  {
    var pids = new List<int>();
    foreach (string line in (string[])[.. await File.ReadAllLinesAsync(ProcsFile, ct), .. await File.ReadAllLinesAsync(TerminalProcsFile, ct)])
    {
      if (int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 0)
      {
        pids.Add(pid);
      }
    }

    return pids;
  }

  public Task KillAsync(CancellationToken ct)
  {
    return File.WriteAllTextAsync(KillFile, "1", ct);
  }

  public async Task<bool> WaitUntilEmptyAsync(TimeSpan timeout, CancellationToken ct)
  {
    long started = timeProvider.GetTimestamp();

    while (true)
    {
      if (!await IsPopulatedAsync(ct))
      {
        return true;
      }

      if (timeProvider.GetElapsedTime(started) >= timeout)
      {
        return false;
      }

      await Task.Delay(PollInterval, timeProvider, ct);
    }
  }

  public void Delete()
  {
    foreach (string path in (string[])[FileOf(CommandLeaf), FileOf(TerminalLeaf), Path])
    {
      if (Directory.Exists(path))
      {
        Directory.Delete(path, recursive: false);
      }
    }
  }

  private string FileOf(params ReadOnlySpan<string> names) => System.IO.Path.Combine([Path, .. names]);

  private Task WriteAsync(string name, string value, CancellationToken ct) => File.WriteAllTextAsync(System.IO.Path.Combine(Path, name), value, ct);

  private async Task<bool> IsPopulatedAsync(CancellationToken ct)
  {
    string[] lines;
    try
    {
      lines = await File.ReadAllLinesAsync(EventsFile, ct);
    }
    catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
    {
      return false; // Already removed.
    }

    foreach (string line in lines)
    {
      if (line.StartsWith("populated ", StringComparison.Ordinal))
      {
        return line.AsSpan("populated ".Length).Trim() is not "0";
      }
    }

    throw new IOException($"No 'populated' key in {EventsFile}.");
  }
}
