using System.Diagnostics;

using TaskFlow.Worker.Execution;

namespace TaskFlow.UnitTests.Worker.Execution;

public sealed class SignalsTests
{
  [Fact]
  public async Task TerminateStopsProcess()
  {
    Assert.SkipUnless(OperatingSystem.IsLinux(), "kill(2) via libc: Linux only.");
    using var process = Process.Start("sleep", "60");

    bool sent = Signals.Terminate(process.Id);

    Assert.True(sent);
    await process.WaitForExitAsync(TestContext.Current.CancellationToken);
    Assert.Equal(128 + 15, process.ExitCode); // .NET reports "killed by signal N" as 128 + N.
  }

  [Fact]
  public void TerminateOfMissingProcessReturnsFalse()
  {
    Assert.SkipUnless(OperatingSystem.IsLinux(), "kill(2) via libc: Linux only.");

    // Above the kernel's pid_max (at most 2^22): never a live process → ESRCH.
    bool sent = Signals.Terminate(int.MaxValue - 1);

    Assert.False(sent);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void TerminateRejectsProcessGroupPids(int pid)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Signals.Terminate(pid));
  }
}
