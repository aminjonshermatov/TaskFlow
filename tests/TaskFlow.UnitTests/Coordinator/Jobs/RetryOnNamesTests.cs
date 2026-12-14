using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs.Http;

namespace TaskFlow.UnitTests.Coordinator.Jobs;

public sealed class RetryOnNamesTests
{
  [Theory]
  [InlineData("lost", RetryOn.Lost)]
  [InlineData("failed", RetryOn.Failed)]
  [InlineData("timed_out", RetryOn.TimedOut)]
  public void KnownNameIsParsed(string name, RetryOn expected)
  {
    Assert.Equal(expected, RetryOnNames.Parse(name));
  }

  [Theory]
  [InlineData("")]
  [InlineData("none")]
  [InlineData("Lost")]
  [InlineData("timedOut")]
  [InlineData("TimedOut")]
  [InlineData(" lost")]
  public void UnknownNameIsNull(string name)
  {
    Assert.Null(RetryOnNames.Parse(name));
  }

  [Fact]
  public void NoneMapsToEmptyArray()
  {
    Assert.Empty(RetryOnNames.ToNames(RetryOn.None));
  }

  [Fact]
  public void NamesAreOrderedByFlagValue()
  {
    string[] expected = ["lost", "failed"];

    Assert.Equal(expected, RetryOnNames.ToNames(RetryOn.Failed | RetryOn.Lost));
  }

  [Fact]
  public void AllFlagsMapToAllNames()
  {
    string[] expected = ["lost", "failed", "timed_out"];

    Assert.Equal(expected, RetryOnNames.ToNames(RetryOn.Lost | RetryOn.Failed | RetryOn.TimedOut));
  }

  [Theory]
  [InlineData(RetryOn.None)]
  [InlineData(RetryOn.Lost)]
  [InlineData(RetryOn.Failed)]
  [InlineData(RetryOn.TimedOut)]
  [InlineData(RetryOn.Lost | RetryOn.Failed)]
  [InlineData(RetryOn.Failed | RetryOn.TimedOut)]
  [InlineData(RetryOn.Lost | RetryOn.Failed | RetryOn.TimedOut)]
  public void FlagsRoundTripThroughNames(RetryOn flags)
  {
    var parsed = RetryOn.None;
    foreach (var name in RetryOnNames.ToNames(flags))
    {
      var flag = RetryOnNames.Parse(name);
      Assert.NotNull(flag);
      parsed |= flag.Value;
    }

    Assert.Equal(flags, parsed);
  }

  [Fact]
  public void EveryDefinedFlagHasAName()
  {
    foreach (var flag in Enum.GetValues<RetryOn>().Where(flag => flag != RetryOn.None))
    {
      Assert.Single(RetryOnNames.ToNames(flag));
    }
  }
}
