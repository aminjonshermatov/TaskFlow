using System.Globalization;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

using Npgsql;

namespace TaskFlow.Coordinator.Bootstrap;

public sealed partial class DatabaseUnavailableExceptionHandler(
  IProblemDetailsService problemDetailsService,
  ILogger<DatabaseUnavailableExceptionHandler> logger) : IExceptionHandler
{
  public const int RetryAfterSeconds = 1;

  public async ValueTask<bool> TryHandleAsync(
    HttpContext httpContext,
    Exception exception,
    CancellationToken cancellationToken)
  {
    if (!IsDatabaseUnavailable(exception))
    {
      return false;
    }

    LogDatabaseUnavailable(logger, exception, httpContext.Request.Method, httpContext.Request.Path.Value);

    httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    httpContext.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);

    return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
    {
      HttpContext = httpContext,
      Exception = exception,
      ProblemDetails = new ProblemDetails
      {
        Status = StatusCodes.Status503ServiceUnavailable,
        Title = "Database is unavailable.",
        Detail = "The database is temporarily unavailable. Retry later; for POST /api/jobs reuse the same Idempotency-Key.",
      },
    });
  }

  private static bool IsDatabaseUnavailable(Exception exception) => exception switch
  {
    NpgsqlException { IsTransient: true } => true,
    InvalidOperationException { InnerException: NpgsqlException { IsTransient: true } } => true,
    _ => false,
  };

  [LoggerMessage(Level = LogLevel.Warning, Message = "Database unavailable while handling {Method} {Path}")]
  private static partial void LogDatabaseUnavailable(ILogger logger, Exception exception, string method, string? path);
}
