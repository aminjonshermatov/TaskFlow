using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Sandbox;

namespace TaskFlow.UnitTests.Fixtures;

internal static class SandboxEnvironment
{
  private const string RequireVariable = "TASKFLOW_REQUIRE_SANDBOX";

  private static readonly Lazy<string?> ProbeFailure = new(Probe);

  public static string SkipReason =>
    $"Needs a working bwrap sandbox ({ProbeFailure.Value}). " +
    "Install bubblewrap and allow it unprivileged user namespaces (README, \"Песочница bwrap\").";

  public static void SkipUnlessAvailable()
  {
    if (ProbeFailure.Value is null)
    {
      return;
    }

    if (Environment.GetEnvironmentVariable(RequireVariable) == "1")
    {
      Assert.Fail($"{RequireVariable}=1, but: {SkipReason}");
    }

    Assert.Skip(SkipReason);
  }

  private static string? Probe()
  {
    if (!OperatingSystem.IsLinux())
    {
      return "not Linux";
    }

    string workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-sandbox-probe-{Guid.CreateVersion7():N}");
    try
    {
      SandboxStartupCheck.ProbeAsync(new ProcessRunnerOptions { WorkRoot = workRoot }, CancellationToken.None)
        .GetAwaiter().GetResult();
      return null;
    }
    catch (SandboxUnavailableException e)
    {
      return e.Message;
    }
    finally
    {
      if (Directory.Exists(workRoot))
      {
        Directory.Delete(workRoot, recursive: true);
      }
    }
  }
}
