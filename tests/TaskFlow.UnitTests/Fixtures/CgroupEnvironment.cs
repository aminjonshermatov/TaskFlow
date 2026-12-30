namespace TaskFlow.UnitTests.Fixtures;

internal static class CgroupEnvironment
{
  private const string CgroupMount = "/sys/fs/cgroup";
  private const string RunnerLeaf = "test-runner";

  private static readonly Lazy<string?> ProbeFailure = new(Probe);

  public static bool IsAvailable => ProbeFailure.Value is null;

  public static string SkipReason =>
    $"Needs a delegated cgroup v2 ({ProbeFailure.Value}). " +
    "Run: systemd-run --user --scope -p Delegate=yes dotnet test";

  private const string RequireVariable = "TASKFLOW_REQUIRE_CGROUP";

  public static void SkipUnlessAvailable()
  {
    if (IsAvailable)
    {
      return;
    }

    if (Environment.GetEnvironmentVariable(RequireVariable) == "1")
    {
      Assert.Fail($"{RequireVariable}=1, but: {SkipReason}");
    }

    Assert.Skip(SkipReason);
  }

  private static readonly Lazy<string?> OwnPath = new(ReadOwnCgroupPath);

  public static string OwnCgroupPath => IsAvailable ? OwnPath.Value! : throw new InvalidOperationException(SkipReason);

  public static string RunnerCgroupPath => Path.Combine(OwnCgroupPath, RunnerLeaf);

  private static string? Probe()
  {
    if (!OperatingSystem.IsLinux())
    {
      return "not Linux";
    }

    if (!File.Exists(Path.Combine(CgroupMount, "cgroup.controllers")))
    {
      return "cgroup v2 is not mounted at /sys/fs/cgroup";
    }

    string? own = ReadOwnCgroupPath();
    if (own is null)
    {
      return "no cgroup v2 entry in /proc/self/cgroup";
    }

    string probe = Path.Combine(own, $"taskflow-probe-{Guid.CreateVersion7():N}");
    try
    {
      Directory.CreateDirectory(probe);
      bool hasKill = File.Exists(Path.Combine(probe, "cgroup.kill"));
      return hasKill ? EnableControllers(own) : "no cgroup.kill (kernel < 5.14)";
    }
    catch (Exception e) when (e is UnauthorizedAccessException or IOException)
    {
      return $"cannot create a child cgroup in {own}: {e.Message}";
    }
    finally
    {
      try
      {
        Directory.Delete(probe);
      }
      catch (Exception e) when (e is DirectoryNotFoundException or UnauthorizedAccessException or IOException)
      {
      }
    }
  }

  private static string? EnableControllers(string own)
  {
    string leafProcs = Path.Combine(Directory.CreateDirectory(Path.Combine(own, RunnerLeaf)).FullName, "cgroup.procs");
    string error = "";
    for (int pass = 0; pass < 20; pass++)
    {
      foreach (string pid in File.ReadAllLines(Path.Combine(own, "cgroup.procs")))
      {
        try
        {
          File.WriteAllText(leafProcs, pid);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
          error = e.Message;
        }
      }

      try
      {
        File.WriteAllText(Path.Combine(own, "cgroup.subtree_control"), "+memory +cpu");
        return null;
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        error = e.Message;
      }
    }

    return $"cannot enable the memory and cpu controllers in {own}: {error}";
  }

  private static string? ReadOwnCgroupPath()
  {
    foreach (string line in File.ReadLines("/proc/self/cgroup"))
    {
      if (line.StartsWith("0::", StringComparison.Ordinal))
      {
        string own = CgroupMount + line["0::".Length..];
        return Path.GetFileName(own) == RunnerLeaf ? Path.GetDirectoryName(own) : own;
      }
    }

    return null;
  }
}
