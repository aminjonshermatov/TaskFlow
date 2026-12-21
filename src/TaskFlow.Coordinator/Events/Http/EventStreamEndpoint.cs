using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

using TaskFlow.Coordinator.Sse;

namespace TaskFlow.Coordinator.Events.Http;

public sealed record JobUpdatedHttpResponse(Guid JobId, string Status, int Attempt);

internal static partial class EventStreamEndpoint
{
  public const string OperationId = "StreamEvents";
  public const string JobUpdatedEvent = "job-updated";

  public static IEndpointRouteBuilder MapEventEndpoints(this IEndpointRouteBuilder endpoints)
  {
    endpoints.MapGet("/api/events/stream", Handle)
      .WithTags("Events")
      .WithName(OperationId);
    return endpoints;
  }

  private static ServerSentEventsResult<object> Handle(
    JobStatusHub hub,
    IOptions<EventStreamOptions> options,
    TimeProvider timeProvider,
    ILoggerFactory loggerFactory,
    HttpContext httpContext,
    CancellationToken ct)
  {
    var subscription = hub.SubscribeAll(options.Value.ConnectionBuffer);
    httpContext.Response.RegisterForDispose(subscription);
    var logger = loggerFactory.CreateLogger(typeof(EventStreamEndpoint));
    return TypedResults.ServerSentEvents(
      EventsAsync(httpContext.Response, subscription, options.Value.KeepAliveInterval, timeProvider, logger, ct));
  }

  private static async IAsyncEnumerable<SseItem<object>> EventsAsync(
    HttpResponse response,
    JobStatusSubscription subscription,
    TimeSpan keepAliveInterval,
    TimeProvider timeProvider,
    ILogger logger,
    [EnumeratorCancellation] CancellationToken ct)
  {
    try
    {
      await SseStream.StartAsync(response, ct);
      var lastSent = timeProvider.GetTimestamp();
      while (true)
      {
        var wait = keepAliveInterval - timeProvider.GetElapsedTime(lastSent);
        var ready = await SseStream.WaitAsync(subscription.Reader, wait, timeProvider, ct);
        if (subscription.End == SubscriptionEnd.TooSlow)
        {
          LogTooSlow(logger, response.HttpContext.TraceIdentifier);
          yield break;
        }
        if (subscription.End != SubscriptionEnd.None)
        {
          yield break;
        }

        switch (ready)
        {
          case SseWait.Ready:
            while (subscription.End == SubscriptionEnd.None && subscription.Reader.TryRead(out var change))
            {
              yield return new SseItem<object>(new JobUpdatedHttpResponse(change.JobId, change.Status, change.Attempt), JobUpdatedEvent);
              lastSent = timeProvider.GetTimestamp();
            }
            break;

          case SseWait.Timeout:
            yield return new SseItem<object>(new SsePingHttpResponse(), SseStream.PingEvent);
            lastSent = timeProvider.GetTimestamp();
            break;

          default:
            yield break;
        }
      }
    }
    finally
    {
      subscription.Dispose();
    }
  }

  [LoggerMessage(1, LogLevel.Information, "Closing event stream {RequestId}: the client does not keep up and its buffer is full; it reconnects and reloads the job list.")]
  private static partial void LogTooSlow(ILogger logger, string requestId);
}
