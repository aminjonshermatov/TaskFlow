using System.Threading.Channels;

namespace TaskFlow.Coordinator.Sse;

public sealed record SsePingHttpResponse;

internal enum SseWait
{
  Ready,
  Timeout,
  Completed,
}

internal static class SseStream
{
  public const string PingEvent = "ping";

  public static async Task StartAsync(HttpResponse response, CancellationToken ct)
  {
    await response.StartAsync(ct);
    await response.Body.FlushAsync(ct);
  }

  public static async ValueTask<SseWait> WaitAsync<T>(
    ChannelReader<T> reader, TimeSpan wait, TimeProvider timeProvider, CancellationToken ct)
  {
    if (reader.TryPeek(out _))
    {
      return SseWait.Ready;
    }
    if (wait <= TimeSpan.Zero)
    {
      return reader.Completion.IsCompleted ? SseWait.Completed : SseWait.Timeout;
    }

    using var timeout = new CancellationTokenSource(wait, timeProvider);
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
    try
    {
      return await reader.WaitToReadAsync(linked.Token) ? SseWait.Ready : SseWait.Completed;
    }
    catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
    {
      return SseWait.Timeout;
    }
  }
}
