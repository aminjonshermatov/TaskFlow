using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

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
    string? WorkerId,
    int? ExitCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset StartAt,
    DateTimeOffset? DueAt,
    DateTimeOffset? FinishedAt)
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
      WorkerId: job.WorkerId,
      ExitCode: job.ExitCode,
      CreatedAt: job.CreatedAt,
      StartAt: job.StartAt,
      DueAt: job.DueAt,
      FinishedAt: job.FinishedAt);

  private static readonly Lazy<Func<JobState, JobHttpResponse>> Compiled = new(() => Projection.Compile());

  public static JobHttpResponse FromDomain(JobState job) => Compiled.Value(job);
}

public sealed record JobPageHttpResponse(
  IReadOnlyList<JobHttpResponse> Items,
  Guid? NextAfter);
