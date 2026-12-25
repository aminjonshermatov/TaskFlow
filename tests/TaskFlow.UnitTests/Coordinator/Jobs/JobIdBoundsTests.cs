using TaskFlow.Coordinator.Jobs;

namespace TaskFlow.UnitTests.Coordinator.Jobs;

public sealed class JobIdBoundsTests
{
  private static readonly DateTimeOffset At = new(2026, 12, 25, 10, 26, 46, 123, TimeSpan.Zero);

  // Postgres compares uuid values byte by byte in RFC 9562 order, which is what bigEndian gives.
  private static int CompareAsPostgres(Guid a, Guid b) =>
    a.ToByteArray(bigEndian: true).AsSpan().SequenceCompareTo(b.ToByteArray(bigEndian: true));

  [Fact]
  public void IdsCreatedInTheSameMillisecondAreWithinBounds()
  {
    var lower = JobIdBounds.SmallestAt(At);
    var upper = JobIdBounds.SmallestAfter(At);

    for (var i = 0; i < 1000; i++)
    {
      var id = Guid.CreateVersion7(At.AddTicks(i % TimeSpan.TicksPerMillisecond));
      Assert.True(CompareAsPostgres(lower, id) <= 0, $"{id} is below {lower}");
      Assert.True(CompareAsPostgres(id, upper) < 0, $"{id} is not below {upper}");
    }
  }

  [Fact]
  public void IdsOfNeighbouringMillisecondsAreOutside()
  {
    var lower = JobIdBounds.SmallestAt(At);
    var upper = JobIdBounds.SmallestAfter(At);

    for (var i = 0; i < 100; i++)
    {
      Assert.True(CompareAsPostgres(Guid.CreateVersion7(At.AddMilliseconds(-1)), lower) < 0);
      Assert.True(CompareAsPostgres(Guid.CreateVersion7(At.AddMilliseconds(1)), upper) >= 0);
    }
  }

  [Fact]
  public void BoundIsAVersion7Uuid()
  {
    var bound = JobIdBounds.SmallestAt(At);

    Assert.Equal(7, bound.Version);
    Assert.Equal(Guid.CreateVersion7(At).ToString()[..13], bound.ToString()[..13]);
  }

  [Fact]
  public void OffsetDoesNotChangeTheBound()
  {
    Assert.Equal(JobIdBounds.SmallestAt(At), JobIdBounds.SmallestAt(At.ToOffset(TimeSpan.FromHours(3))));
  }
}
