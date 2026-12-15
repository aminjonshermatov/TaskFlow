using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Text.Json.Serialization;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Jobs.Http;

public sealed record RetryHttpRequest(
  int? MaxAttempts,
  string[]? RetryOn,
  int? BackoffSeconds);

public sealed record SubmitJobHttpRequest(
  string Command,
  DateTimeOffset? StartAt,
  int TimeoutSeconds,
  RetryHttpRequest? Retry)
{
  public static bool TryToCommand(
    SubmitJobHttpRequest request,
    [NotNullWhen(true)] out SubmitJobCommand? command,
    [NotNullWhen(false)] out Dictionary<string, string[]>? errors)
  {
    errors = [];
    if (string.IsNullOrWhiteSpace(request.Command))
    {
      errors["Command"] = ["Command must not be empty."];
    }

    if (request.TimeoutSeconds <= 0)
    {
      errors["TimeoutSeconds"] = ["Timeout must be positive."];
    }

    RetryOn? retryOn = null;
    if (request.Retry is not null)
    {
      if (request.Retry.MaxAttempts <= 0)
      {
        errors["Retry.MaxAttempts"] = ["Max attempts must be positive."];
      }
      if (request.Retry.BackoffSeconds < 0)
      {
        errors["Retry.BackoffSeconds"] = ["Backoff must be non-negative."];
      }

      if (request.Retry.RetryOn is not null)
      {
        var flags = RetryOn.None;
        foreach (var retryString in request.Retry.RetryOn)
        {
          if (RetryOnNames.Parse(retryString) is not { } flag)
          {
            errors["Retry.RetryOn"] = [$"Invalid: {retryString}"];
            break;
          }
          if (flags.HasFlag(flag))
          {
            errors["Retry.RetryOn"] = [$"Duplicate: {retryString}"];
            break;
          }
          flags |= flag;
        }
        retryOn = flags;
      }
    }

    if (errors.Count > 0)
    {
      command = null;
      return false;
    }

    errors = null;
    command = new SubmitJobCommand(
      Command: request.Command,
      StartAt: request.StartAt,
      TimeoutSeconds: request.TimeoutSeconds,
      MaxAttempts: request.Retry?.MaxAttempts ?? 1,
      RetryOn: retryOn ?? RetryOn.Lost,
      BackoffSeconds: request.Retry?.BackoffSeconds ?? 0);
    return true;
  }
}

public sealed record RetryHttpResponse(
  int MaxAttempts,
  string[] RetryOn,
  int BackoffSeconds);

public sealed record JobHttpResponse(
    Guid Id,
    string Command,
    int TimeoutSeconds,
    RetryHttpResponse Retry,
    int CurrentAttempt,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset StartAt,
    DateTimeOffset? DueAt,
    DateTimeOffset? FinishedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<JobAttemptHttpResponse>? Attempts)
{
  public static readonly Expression<Func<JobState, JobHttpResponse>> Projection =
    job => new(
      Id: job.CorrelationId,
      Command: job.Command,
      TimeoutSeconds: job.TimeoutSeconds,
      Retry: new RetryHttpResponse(
        MaxAttempts: job.MaxAttempts,
        RetryOn: RetryOnNames.ToNames(job.RetryOn),
        BackoffSeconds: job.BackoffSeconds),
      CurrentAttempt: job.CurrentAttempt,
      Status: job.CurrentState,
      CreatedAt: job.CreatedAt,
      StartAt: job.StartAt,
      DueAt: job.DueAt,
      FinishedAt: job.FinishedAt,
      Attempts: null);

  private static readonly Lazy<Func<JobState, JobHttpResponse>> Compiled = new(() => Projection.Compile());

  public static JobHttpResponse FromDomain(JobState job) => Compiled.Value(job);

  public static JobHttpResponse WithAttempts(JobState job) => FromDomain(job) with
  {
    Attempts = [.. job.Attempts.OrderBy(attempt => attempt.Attempt).Select(JobAttemptHttpResponse.FromDomain)],
  };
}

public sealed record JobAttemptHttpResponse(
  int Attempt,
  string? WorkerId,
  string? Result,
  int? ExitCode,
  string? Error,
  DateTimeOffset? StartedAt,
  DateTimeOffset? FinishedAt)
{
  public static JobAttemptHttpResponse FromDomain(JobAttempt attempt) => new(
    Attempt: attempt.Attempt,
    WorkerId: attempt.WorkerId,
    Result: attempt.Result is { } result ? ResultName(result) : null,
    ExitCode: attempt.ExitCode,
    Error: attempt.Error,
    StartedAt: attempt.StartedAt,
    FinishedAt: attempt.FinishedAt);

  private static string ResultName(JobResult result) => result switch
  {
    JobResult.Succeeded => JobStatus.Succeeded,
    JobResult.Failed => JobStatus.Failed,
    JobResult.TimedOut => JobStatus.TimedOut,
    JobResult.Canceled => JobStatus.Canceled,
    JobResult.Lost => JobStatus.Lost,
    _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
  };
}

public sealed record JobPageHttpResponse(
  IReadOnlyList<JobHttpResponse> Items,
  Guid? NextAfter);
