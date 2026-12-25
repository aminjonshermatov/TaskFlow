using TaskFlow.Worker.Cancellation;

namespace TaskFlow.UnitTests.Worker.Cancellation;

public sealed class JobCancellationOptionsTests
{
  private static readonly ValidateJobCancellationOptions Validator = new();

  [Fact]
  public void Default_start_check_timeout_is_valid()
  {
    var options = new JobCancellationOptions();

    Assert.True(Validator.Validate(name: null, options).Succeeded);
    Assert.Equal(TimeSpan.FromSeconds(30), options.StartCheckTimeout);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(301)]
  public void Out_of_range_start_check_timeout_is_rejected(int seconds)
  {
    var options = new JobCancellationOptions { StartCheckTimeout = TimeSpan.FromSeconds(seconds) };

    Assert.True(Validator.Validate(name: null, options).Failed);
  }
}
