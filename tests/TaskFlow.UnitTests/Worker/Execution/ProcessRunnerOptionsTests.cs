using TaskFlow.Worker.Execution;

namespace TaskFlow.UnitTests.Worker.Execution;

public sealed class ProcessRunnerOptionsTests
{
  private readonly ValidateProcessRunnerOptions _validator = new();

  [Fact]
  public void DefaultsAreValid()
  {
    var result = _validator.Validate(name: null, new ProcessRunnerOptions());

    Assert.True(result.Succeeded, result.FailureMessage);
  }

  [Fact]
  public void DefaultsMatchSpec()
  {
    var options = new ProcessRunnerOptions();

    Assert.Equal(TimeSpan.FromSeconds(10), options.KillGrace);
    Assert.Equal(TimeSpan.FromSeconds(5), options.CgroupDrainTimeout);
    Assert.Equal(8 * 1024, options.MaxLineBytes);
    Assert.Equal("/usr/bin/bwrap", options.Bwrap);
    Assert.Equal(["/var/run/secrets"], options.SandboxHiddenPaths);
  }

  [Fact]
  public void NegativeKillGraceIsRejected()
  {
    var options = new ProcessRunnerOptions { KillGrace = TimeSpan.FromSeconds(-1) };

    var result = _validator.Validate(name: null, options);

    Assert.True(result.Failed);
  }
}
