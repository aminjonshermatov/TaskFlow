using System.Globalization;

namespace TaskFlow.Worker.Execution.Cgroups;

internal sealed class JobCgroup(string path, TimeProvider timeProvider)
{
  private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

  public string Path { get; } = path;

  public string ProcsFile => System.IO.Path.Combine(Path, "cgroup.procs");
  private string KillFile => System.IO.Path.Combine(Path, "cgroup.kill");
  private string EventsFile => System.IO.Path.Combine(Path, "cgroup.events");

  public async Task<IReadOnlyList<int>> ReadProcessIdsAsync(CancellationToken ct)
  {
    string[] lines = await File.ReadAllLinesAsync(ProcsFile, ct);

    var pids = new List<int>(lines.Length);
    foreach (string line in lines)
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
    if (Directory.Exists(Path))
    {
      Directory.Delete(Path, recursive: false);
    }
  }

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
