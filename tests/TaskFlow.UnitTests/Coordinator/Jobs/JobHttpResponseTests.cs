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
  public void EveryFieldIsMappedFromItsOwnColumn()
  {
    var job = new JobState
    {
      CorrelationId = Guid.CreateVersion7(Now),
      CurrentState = "running",
      Command = "echo hello",
      CreatedAt = Now,
      StartAt = Now.AddSeconds(1),
      DueAt = Now.AddSeconds(2),
      FinishedAt = Now.AddSeconds(3),
      UpdatedAt = Now.AddSeconds(4),
      TimeoutSeconds = 60,
      MaxAttempts = 3,
      CurrentAttempt = 2,
      BackoffSeconds = 10,
      RetryOn = RetryOn.Lost,
    };

    var response = JobHttpResponse.FromDomain(job);

    Assert.Equal(job.CorrelationId, response.Id);
    Assert.Equal("running", response.Status);
    Assert.Equal("echo hello", response.Command);
    Assert.Equal(Now, response.CreatedAt);
    Assert.Equal(Now.AddSeconds(1), response.StartAt);
    Assert.Equal(Now.AddSeconds(2), response.DueAt);
    Assert.Equal(Now.AddSeconds(3), response.FinishedAt);
    Assert.Equal(60, response.TimeoutSeconds);
    Assert.Equal(2, response.CurrentAttempt);
    Assert.Null(response.Attempts);
  }

  [Fact]
  public void WithAttemptsMapsEveryAttemptFieldInAttemptOrder()
  {
    var job = Job(maxAttempts: 2, RetryOn.Failed, backoffSeconds: 0);
    job.Attempts.Add(new JobAttempt
    {
      JobId = job.CorrelationId,
      Attempt = 2,
      WorkerId = null,
      StartedAt = null,
    });
    job.Attempts.Add(new JobAttempt
    {
      JobId = job.CorrelationId,
      Attempt = 1,
      WorkerId = "worker-1",
      Result = JobResult.TimedOut,
      MemoryMiB = 1024,
      CpuMillis = 1500,
      ExitCode = 7,
      Error = "timeout",
      StartedAt = Now.AddSeconds(1),
      FinishedAt = Now.AddSeconds(2),
      TerminalOpenedAt = Now.AddSeconds(4),
    });

    var response = JobHttpResponse.WithAttempts(job);

    Assert.NotNull(response.Attempts);
    Assert.Equal([1, 2], response.Attempts.Select(attempt => attempt.Attempt));
    Assert.Equal(
      new JobAttemptHttpResponse(1, "worker-1", "timed_out", 7, "timeout", Now.AddSeconds(1), Now.AddSeconds(2), 1024, 1500, Now.AddSeconds(4), null, null, null, null, false),
      response.Attempts[0]);
    Assert.Equal(new JobAttemptHttpResponse(2, null, null, null, null, null, null, null, null, null, null, null, null, null, false), response.Attempts[1]);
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
