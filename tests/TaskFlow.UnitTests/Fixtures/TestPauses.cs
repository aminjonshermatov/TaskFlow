using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Worker.Execution.Pauses;

namespace TaskFlow.UnitTests.Fixtures;

internal static class TestPauses
{
  public static AttemptPauses Create(TimeProvider? timeProvider = null) =>
    new(timeProvider ?? TimeProvider.System, NullLogger<AttemptPauses>.Instance);
}
