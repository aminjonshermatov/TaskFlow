using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.UnitTests.Coordinator.Jobs;

public sealed class JobHttpResponseTests
{
  private static readonly DateTimeOffset Now = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

  private static JobState Job(int maxAttempts, RetryOn retryOn, int backoffSeconds) => new()
  {
    CorrelationId = Guid.CreateVersion7(Now),
    CurrentState = "scheduled",
    Command = "echo hello",
    StartAt = Now,
    TimeoutSeconds = 60,
    MaxAttempts = maxAttempts,
    RetryOn = retryOn,
    BackoffSeconds = backoffSeconds,
    CreatedAt = Now,
    UpdatedAt = Now,
  };

  [Fact]
  public void RetrySettingsAreMappedInRequestShape()
  {
    var response = JobHttpResponse.FromDomain(Job(maxAttempts: 3, RetryOn.Failed | RetryOn.Lost, backoffSeconds: 10));

    string[] expectedRetryOn = ["lost", "failed"];
    Assert.Equal(3, response.Retry.MaxAttempts);
    Assert.Equal(expectedRetryOn, response.Retry.RetryOn);
    Assert.Equal(10, response.Retry.BackoffSeconds);
  }

  [Fact]
  public void RetryOnNoneIsEmptyArray()
  {
    var response = JobHttpResponse.FromDomain(Job(maxAttempts: 1, RetryOn.None, backoffSeconds: 0));

    Assert.NotNull(response.Retry.RetryOn);
    Assert.Empty(response.Retry.RetryOn);
  }

  [Fact]
  public void SubmitDefaultsAreReturnedAsIs()
  {
    Assert.True(SubmitJobHttpRequest.TryToCommand(
        new SubmitJobHttpRequest(Command: "echo hello", StartAt: null, TimeoutSeconds: 60, Retry: null),
        out var command,
        out _));

    var response = JobHttpResponse.FromDomain(
        Job(command.MaxAttempts, command.RetryOn, command.BackoffSeconds));

    string[] expectedRetryOn = ["lost"];
    Assert.Equal(1, response.Retry.MaxAttempts);
    Assert.Equal(expectedRetryOn, response.Retry.RetryOn);
    Assert.Equal(0, response.Retry.BackoffSeconds);
  }
}
