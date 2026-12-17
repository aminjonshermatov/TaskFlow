using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs.Http;

namespace TaskFlow.UnitTests.Coordinator.Jobs;

public sealed class SubmitJobHttpRequestTests
{
  private static readonly DateTimeOffset StartAt = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

  private static SubmitJobHttpRequest ValidRequest(RetryHttpRequest? retry = null) =>
      new(Command: "echo hello", StartAt: StartAt, TimeoutSeconds: 60, Retry: retry);

  [Fact]
  public void ValidRequestIsParsedIntoCommand()
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: 3, RetryOn: ["lost", "failed"], BackoffSeconds: 10));

    Assert.True(SubmitJobHttpRequest.TryToCommand(request, out var command, out var errors));
    Assert.Null(errors);
    Assert.Equal("echo hello", command.Command);
    Assert.Equal(StartAt, command.StartAt);
    Assert.Equal(60, command.TimeoutSeconds);
    Assert.Equal(3, command.MaxAttempts);
    Assert.Equal(RetryOn.Lost | RetryOn.Failed, command.RetryOn);
    Assert.Equal(10, command.BackoffSeconds);
  }

  [Fact]
  public void MissingRetryUsesAtMostOnceDefaults()
  {
    Assert.True(SubmitJobHttpRequest.TryToCommand(ValidRequest(retry: null), out var command, out _));
    Assert.Equal(1, command.MaxAttempts);
    Assert.Equal(RetryOn.Lost, command.RetryOn);
    Assert.Equal(0, command.BackoffSeconds);
  }

  [Fact]
  public void RetryWithoutFieldsUsesDefaults()
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: null, RetryOn: null, BackoffSeconds: null));

    Assert.True(SubmitJobHttpRequest.TryToCommand(request, out var command, out _));
    Assert.Equal(1, command.MaxAttempts);
    Assert.Equal(RetryOn.Lost, command.RetryOn);
    Assert.Equal(0, command.BackoffSeconds);
  }

  [Fact]
  public void EmptyRetryOnMeansNone()
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: 3, RetryOn: [], BackoffSeconds: 0));

    Assert.True(SubmitJobHttpRequest.TryToCommand(request, out var command, out _));
    Assert.Equal(RetryOn.None, command.RetryOn);
  }

  public static TheoryData<string[], RetryOn> ValidRetryOn => new()
  {
    { ["lost"], RetryOn.Lost },
    { ["failed"], RetryOn.Failed },
    { ["timed_out"], RetryOn.TimedOut },
    { ["lost", "failed", "timed_out"], RetryOn.Lost | RetryOn.Failed | RetryOn.TimedOut },
    { ["failed", "lost"], RetryOn.Lost | RetryOn.Failed },
  };

  [Theory]
  [MemberData(nameof(ValidRetryOn))]
  public void RetryOnStringsAreMappedToFlags(string[] retryOn, RetryOn expected)
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: 2, RetryOn: retryOn, BackoffSeconds: 0));

    Assert.True(SubmitJobHttpRequest.TryToCommand(request, out var command, out _));
    Assert.Equal(expected, command.RetryOn);
  }

  public static TheoryData<string[]> InvalidRetryOn => new()
  {
    { ["nope"] },
    { ["Lost"] },
    { ["timedOut"] },
    { [""] },
    { ["lost", "lost"] },
    { ["failed", "lost", "failed"] },
  };

  [Theory]
  [MemberData(nameof(InvalidRetryOn))]
  public void InvalidRetryOnIsRejected(string[] retryOn)
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: 2, RetryOn: retryOn, BackoffSeconds: 0));

    AssertSingleError(request, "Retry.RetryOn");
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  [InlineData("\t\n")]
  public void BlankCommandIsRejected(string command)
  {
    AssertSingleError(ValidRequest() with { Command = command }, "Command");
  }

  [Theory]
  [InlineData(-1)]
  [InlineData(JobLimits.TimeoutSecondsMin - 1)]
  [InlineData(JobLimits.TimeoutSecondsMax + 1)]
  public void TimeoutOutOfRangeIsRejected(int timeoutSeconds)
  {
    AssertSingleError(ValidRequest() with { TimeoutSeconds = timeoutSeconds }, "TimeoutSeconds");
  }

  [Theory]
  [InlineData(JobLimits.TimeoutSecondsMin)]
  [InlineData(JobLimits.TimeoutSecondsMax)]
  public void TimeoutAtBoundaryIsAccepted(int timeoutSeconds)
  {
    Assert.True(SubmitJobHttpRequest.TryToCommand(ValidRequest() with { TimeoutSeconds = timeoutSeconds }, out var command, out _));
    Assert.Equal(timeoutSeconds, command.TimeoutSeconds);
  }

  [Theory]
  [InlineData(-1)]
  [InlineData(JobLimits.MaxAttemptsMin - 1)]
  [InlineData(JobLimits.MaxAttemptsMax + 1)]
  public void MaxAttemptsOutOfRangeIsRejected(int maxAttempts)
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: maxAttempts, RetryOn: null, BackoffSeconds: null));

    AssertSingleError(request, "Retry.MaxAttempts");
  }

  [Theory]
  [InlineData(JobLimits.MaxAttemptsMin)]
  [InlineData(JobLimits.MaxAttemptsMax)]
  public void MaxAttemptsAtBoundaryIsAccepted(int maxAttempts)
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: maxAttempts, RetryOn: null, BackoffSeconds: null));

    Assert.True(SubmitJobHttpRequest.TryToCommand(request, out var command, out _));
    Assert.Equal(maxAttempts, command.MaxAttempts);
  }

  [Theory]
  [InlineData(JobLimits.BackoffSecondsMin - 1)]
  [InlineData(JobLimits.BackoffSecondsMax + 1)]
  public void BackoffOutOfRangeIsRejected(int backoffSeconds)
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: null, RetryOn: null, BackoffSeconds: backoffSeconds));

    AssertSingleError(request, "Retry.BackoffSeconds");
  }

  [Theory]
  [InlineData(JobLimits.BackoffSecondsMin)]
  [InlineData(JobLimits.BackoffSecondsMax)]
  public void BackoffAtBoundaryIsAccepted(int backoffSeconds)
  {
    var request = ValidRequest(new RetryHttpRequest(MaxAttempts: 2, RetryOn: null, BackoffSeconds: backoffSeconds));

    Assert.True(SubmitJobHttpRequest.TryToCommand(request, out var command, out _));
    Assert.Equal(backoffSeconds, command.BackoffSeconds);
  }

  [Fact]
  public void AllErrorsAreReportedAtOnce()
  {
    var request = new SubmitJobHttpRequest(
        Command: "",
        StartAt: StartAt,
        TimeoutSeconds: 0,
        Retry: new RetryHttpRequest(MaxAttempts: 0, RetryOn: ["nope"], BackoffSeconds: -1));

    Assert.False(SubmitJobHttpRequest.TryToCommand(request, out var command, out var errors));
    Assert.Null(command);
    string[] expectedKeys = ["Command", "TimeoutSeconds", "Retry.MaxAttempts", "Retry.BackoffSeconds", "Retry.RetryOn"];
    Assert.Equivalent(expectedKeys, errors.Keys);
  }

  private static void AssertSingleError(SubmitJobHttpRequest request, string expectedKey)
  {
    Assert.False(SubmitJobHttpRequest.TryToCommand(request, out var command, out var errors));
    Assert.Null(command);
    var error = Assert.Single(errors);
    Assert.Equal(expectedKey, error.Key);
    Assert.NotEmpty(error.Value);
  }
}
