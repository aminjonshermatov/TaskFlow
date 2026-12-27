using System.Diagnostics.CodeAnalysis;

using Microsoft.AspNetCore.Http.HttpResults;

namespace TaskFlow.Coordinator.Jobs.Http;

internal static class IdempotencyRequest
{
  public static bool TryRead(
    string? rawKey,
    HttpContext httpContext,
    out IdempotencyKey? key,
    [NotNullWhen(false)] out ValidationProblem? problem)
  {
    key = null;
    problem = null;
    if (rawKey is null)
    {
      return true;
    }
    if (httpContext.Request.Headers[IdempotencyHeaders.Key].Count > 1)
    {
      problem = Problem("Idempotency-Key must be sent exactly once.");
      return false;
    }
    if (!IdempotencyKey.TryParse(rawKey, out var parsed, out var error))
    {
      problem = Problem(error);
      return false;
    }
    key = parsed;
    return true;
  }

  private static ValidationProblem Problem(string error) =>
    TypedResults.ValidationProblem(new Dictionary<string, string[]>
    {
      [IdempotencyHeaders.Key] = [error],
    });
}
