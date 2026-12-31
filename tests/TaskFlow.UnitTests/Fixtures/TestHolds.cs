using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution.Holds;
using TaskFlow.Worker.Execution.Terminals;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Fixtures;

internal static class TestHolds
{
  private static readonly IMeterFactory Meters =
    new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();

  public static SandboxHolds Create(AttemptTerminals terminals, int maxHeld = 2, TimeProvider? time = null) =>
    new(
      terminals,
      MsOptions.Create(new SandboxHoldOptions { MaxHeld = maxHeld }),
      new WorkerMetrics(Meters),
      time ?? TimeProvider.System,
      NullLogger<SandboxHolds>.Instance);
}
