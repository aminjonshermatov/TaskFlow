using System.Net.Sockets;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using TaskFlow.Coordinator.Bootstrap;

namespace TaskFlow.UnitTests.Coordinator.Bootstrap;

public sealed class DatabaseUnavailableExceptionHandlerTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static (DatabaseUnavailableExceptionHandler Handler, DefaultHttpContext Context) Create()
  {
    var services = new ServiceCollection()
      .AddLogging()
      .AddProblemDetails()
      .BuildServiceProvider();

    var handler = new DatabaseUnavailableExceptionHandler(
      services.GetRequiredService<IProblemDetailsService>(),
      NullLogger<DatabaseUnavailableExceptionHandler>.Instance);

    var context = new DefaultHttpContext { RequestServices = services };
    context.Request.Method = HttpMethods.Post;
    context.Request.Path = "/api/jobs";
    context.Request.Headers.Accept = "application/json";
    context.Response.Body = new MemoryStream();
    return (handler, context);
  }

  [Fact]
  public async Task TransientNpgsqlException_Is503ProblemDetails()
  {
    var (handler, context) = Create();
    var exception = new NpgsqlException("Failed to connect", new SocketException((int)SocketError.ConnectionRefused));

    Assert.True(await handler.TryHandleAsync(context, exception, Ct));

    Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
    Assert.Equal("1", context.Response.Headers.RetryAfter);
    Assert.StartsWith("application/problem+json", context.Response.ContentType);

    context.Response.Body.Position = 0;
    var problem = await JsonSerializer.DeserializeAsync<ProblemDetails>(
      context.Response.Body, JsonSerializerOptions.Web, Ct);
    Assert.NotNull(problem);
    Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.Status);
  }

  [Fact]
  public async Task TransientNpgsqlExceptionWrappedByExecutionStrategy_Is503()
  {
    var (handler, context) = Create();
    var exception = new InvalidOperationException(
      "An exception has been raised that is likely due to a transient failure.",
      new NpgsqlException("Failed to connect", new SocketException((int)SocketError.ConnectionRefused)));

    Assert.True(await handler.TryHandleAsync(context, exception, Ct));
    Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
  }

  [Fact]
  public async Task InvalidOperationWithNonTransientInner_IsNotHandled()
  {
    var (handler, context) = Create();
    var exception = new InvalidOperationException("boom", new NpgsqlException("Protocol error"));

    Assert.False(await handler.TryHandleAsync(context, exception, Ct));
  }

  [Fact]
  public async Task TimeoutNpgsqlException_Is503()
  {
    var (handler, context) = Create();
    var exception = new NpgsqlException("Timeout", new TimeoutException());

    Assert.True(await handler.TryHandleAsync(context, exception, Ct));
    Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
  }

  [Fact]
  public async Task ConstraintViolation_IsNotHandled()
  {
    var (handler, context) = Create();
    var exception = new PostgresException(
      messageText: "new row violates check constraint",
      severity: "ERROR",
      invariantSeverity: "ERROR",
      sqlState: PostgresErrorCodes.CheckViolation);

    Assert.False(await handler.TryHandleAsync(context, exception, Ct));
    Assert.Equal(0, context.Response.Body.Length);
  }

  [Fact]
  public async Task NonTransientNpgsqlException_IsNotHandled()
  {
    var (handler, context) = Create();

    Assert.False(await handler.TryHandleAsync(context, new NpgsqlException("Protocol error"), Ct));
  }

  [Fact]
  public async Task OtherException_IsNotHandled()
  {
    var (handler, context) = Create();

    Assert.False(await handler.TryHandleAsync(context, new InvalidOperationException(), Ct));
    Assert.False(await handler.TryHandleAsync(context, new OperationCanceledException(), Ct));
  }
}
