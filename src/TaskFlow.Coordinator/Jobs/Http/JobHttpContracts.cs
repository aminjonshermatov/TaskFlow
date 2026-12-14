using System.Diagnostics.CodeAnalysis;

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
  public static bool TryParse(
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
      errors["TimeoutSeconds"] = ["Max duration must be positive."];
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
        retryOn = RetryOn.None;
        foreach (var retryString in request.Retry.RetryOn)
        {
          var retry = ParseRetryOn(retryString);
          if (retry is not null)
          {
            if ((retryOn & retry).Value == retry)
            {
              errors["Retry.RetryOn"] = [$"Duplicate: {retryString}"];
              break;
            }
            retryOn |= retry.Value;
          }
          else
          {
            errors["Retry.RetryOn"] = [$"Invalid: {retryString}"];
            break;
          }
        }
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


  private static RetryOn? ParseRetryOn(string s) => s switch
  {
    "lost" => RetryOn.Lost,
    "failed" => RetryOn.Failed,
    "timed_out" => RetryOn.TimedOut,
    _ => null
  };
}

public sealed record JobHttpResponse(
    Guid Id,
    string Command,
    int TimeoutSeconds,
    string Status,
    string? WorkerId,
    int? ExitCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartAt,
    DateTimeOffset? FinishedAt)
{
  public static JobHttpResponse FromDomain(JobState job) =>
      new(
          job.CorrelationId,
          job.Command,
          job.TimeoutSeconds,
          job.CurrentState,
          job.WorkerId,
          job.ExitCode,
          job.CreatedAt,
          job.StartAt,
          job.FinishedAt);
}
