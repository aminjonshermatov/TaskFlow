using TaskFlow.Worker.Cancellation;

namespace TaskFlow.UnitTests.Worker.Cancellation;

public sealed class JobCancellationOptionsTests
{
  private static readonly ValidateJobCancellationOptions Validator = new();

  [Fact]
  public void Defaults_are_valid_and_cover_a_day_of_queueing()
  {
    var options = new JobCancellationOptions();

    Assert.True(Validator.Validate(name: null, options).Succeeded);
    Assert.Equal(TimeSpan.FromHours(24), options.CanceledJobTtl);
    Assert.Equal(100_000, options.CanceledJobCapacity);
  }

  [Theory]
  [InlineData(0, 100)]
  [InlineData(8 * 24 * 3600, 100)]
  [InlineData(60, 0)]
  public void Out_of_range_values_are_rejected(int ttlSeconds, int capacity)
  {
    var options = new JobCancellationOptions
    {
      CanceledJobTtl = TimeSpan.FromSeconds(ttlSeconds),
      CanceledJobCapacity = capacity,
    };

    Assert.True(Validator.Validate(name: null, options).Failed);
  }
}
