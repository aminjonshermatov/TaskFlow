using System.Runtime.Versioning;

using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Sandbox;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Execution;

public sealed class SandboxStartupCheckTests : IDisposable
{
  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-test-sandbox-{Guid.CreateVersion7():N}");

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose()
  {
    if (Directory.Exists(_workRoot))
    {
      Directory.Delete(_workRoot, recursive: true);
    }
  }

  [Fact]
  public async Task WorkingSandboxLetsTheWorkerStart()
  {
    SandboxEnvironment.SkipUnlessAvailable();

    await CreateCheck(o => { }).StartingAsync(Ct);

    Assert.Empty(Directory.EnumerateFileSystemEntries(_workRoot));
  }

  [Fact]
  public async Task MissingBwrapStopsTheWorker()
  {
    var e = await Assert.ThrowsAsync<SandboxUnavailableException>(
      () => CreateCheck(o => o.Bwrap = "/nonexistent/bwrap").StartingAsync(Ct));

    Assert.Contains("/nonexistent/bwrap", e.Message);
  }

  [Fact]
  public async Task FailingBwrapStopsTheWorkerWithItsExitCode()
  {
    var e = await Assert.ThrowsAsync<SandboxUnavailableException>(
      () => CreateCheck(o => o.Bwrap = "/bin/false").StartingAsync(Ct));

    Assert.Contains("exit code 1", e.Message);
  }

  [Fact]
  [SupportedOSPlatform("linux")]
  public async Task CanceledStartKillsTheProbe()
  {
    string marker = $"sleep 30.{Random.Shared.Next(100_000, 1_000_000)}";
    string fakeBwrap = Path.Combine(Path.GetTempPath(), $"taskflow-fake-bwrap-{Guid.CreateVersion7():N}");
    await File.WriteAllTextAsync(fakeBwrap, $"#!/bin/sh\nexec {marker}\n", Ct);
    File.SetUnixFileMode(fakeBwrap, UnixFileMode.UserRead | UnixFileMode.UserExecute);
    try
    {
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      cts.CancelAfter(TimeSpan.FromMilliseconds(500));

      await Assert.ThrowsAnyAsync<OperationCanceledException>(
        () => CreateCheck(o => o.Bwrap = fakeBwrap).StartingAsync(cts.Token));

      Assert.False(IsRunning(marker), $"The probe '{marker}' is still running.");
    }
    finally
    {
      File.Delete(fakeBwrap);
    }
  }

  private static bool IsRunning(string commandLine)
  {
    foreach (string dir in Directory.EnumerateDirectories("/proc"))
    {
      try
      {
        if (File.ReadAllText(Path.Combine(dir, "cmdline")).Replace('\0', ' ').Trim() == commandLine)
        {
          return true;
        }
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
      }
    }
    return false;
  }

  private SandboxStartupCheck CreateCheck(Action<ProcessRunnerOptions> configure)
  {
    var options = new ProcessRunnerOptions { WorkRoot = _workRoot };
    configure(options);
    return new SandboxStartupCheck(MsOptions.Create(options), NullLogger<SandboxStartupCheck>.Instance);
  }
}
