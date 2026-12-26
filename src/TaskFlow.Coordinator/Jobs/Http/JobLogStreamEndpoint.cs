using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using RabbitMQ.Stream.Client;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Logs;
using TaskFlow.Coordinator.Events;
using TaskFlow.Coordinator.Logs;
using TaskFlow.Coordinator.Sse;
using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Jobs.Http;

public sealed record JobLogStreamLineHttpResponse(string Stream, DateTimeOffset Ts, string Text);

public sealed record JobLogEventHttpResponse(int Attempt, long FirstSeq, IReadOnlyList<JobLogStreamLineHttpResponse> Lines);

public sealed record JobLogEndHttpResponse(string Status, string Reason);

internal static partial class JobLogStreamEndpoint
{
  public const string OperationId = "StreamJobLogs";
  public const string LogEvent = "log";
  public const string EndEvent = "end";
  public const string CompletedReason = "completed";
  public const string TimeoutReason = "timeout";

  public static IReadOnlyList<string> EndReasons { get; } = [CompletedReason, TimeoutReason];

  public static async Task<Results<ServerSentEventsResult<object>, NotFound>> HandleAsync(
    Guid jobId,
    JobStatusHub hub,
    TaskFlowDbContext dbContext,
    LogArchiveStore archive,
    JobLogStreamReader reader,
    IOptions<LogStreamOptions> streamOptions,
    TimeProvider timeProvider,
    ILoggerFactory loggerFactory,
    HttpContext httpContext,
    CancellationToken ct)
  {
    var subscription = hub.Subscribe(jobId);
    httpContext.Response.RegisterForDispose(subscription);

    var job = await dbContext.Jobs
      .AsNoTracking()
      .Where(j => j.CorrelationId == jobId)
      .Select(j => new { j.CurrentState, j.CurrentAttempt, j.StartAt })
      .SingleOrDefaultAsync(ct);
    if (job is null)
    {
      return TypedResults.NotFound();
    }

    var options = streamOptions.Value;
    var tail = await archive.ReadTailAsync(jobId, job.CurrentAttempt, ct);
    var closer = new LogStreamCloser(timeProvider, options.NoMarkerTimeout);
    closer.OnStatus(job.CurrentState, job.CurrentAttempt);
    if (tail.CurrentAttemptFinished)
    {
      closer.OnMarker(job.CurrentAttempt);
    }

    IOffsetType start = tail.NewestStreamOffset is { } offset
      ? new OffsetTypeOffset(checked((ulong)offset + 1))
      : new OffsetTypeTimestamp(job.StartAt - options.OffsetMargin);

    var logger = loggerFactory.CreateLogger(typeof(JobLogStreamEndpoint));
    return TypedResults.ServerSentEvents(
      EventsAsync(jobId, httpContext.Response, subscription, closer, start, reader, options, timeProvider, logger, ct));
  }

  private static async IAsyncEnumerable<SseItem<object>> EventsAsync(
    Guid jobId,
    HttpResponse response,
    JobStatusSubscription subscription,
    LogStreamCloser closer,
    IOffsetType start,
    JobLogStreamReader reader,
    LogStreamOptions options,
    TimeProvider timeProvider,
    ILogger logger,
    [EnumeratorCancellation] CancellationToken ct)
  {
    await SseStream.StartAsync(response, ct);

    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var signals = Channel.CreateBounded<object>(new BoundedChannelOptions(options.ConnectionBuffer)
    {
      FullMode = BoundedChannelFullMode.Wait,
      SingleReader = true,
    });

    List<Task> pumps = [PumpStatusesAsync(subscription, signals.Writer, stop.Token)];
    if (closer.Decide() == LogStreamEnd.None)
    {
      pumps.Add(PumpLogsAsync(jobId, start, reader, signals.Writer, logger, stop.Token));
    }

    try
    {
      var lastSent = timeProvider.GetTimestamp();
      while (true)
      {
        var end = closer.Decide();
        if (end != LogStreamEnd.None)
        {
          var reason = end == LogStreamEnd.Completed ? CompletedReason : TimeoutReason;
          yield return new SseItem<object>(new JobLogEndHttpResponse(
            closer.Status ?? throw new UnreachableException("A log stream ends only after a terminal status, so the status is known."),
            reason), EndEvent);
          yield break;
        }

        var wait = options.KeepAliveInterval - timeProvider.GetElapsedTime(lastSent);
        if (closer.UntilTimeout is { } untilTimeout && untilTimeout < wait)
        {
          wait = untilTimeout;
        }

        var signal = await SseStream.WaitAsync(signals.Reader, wait, timeProvider, ct) == SseWait.Ready
          && signals.Reader.TryRead(out var next) ? next : null;
        switch (signal)
        {
          case LogBatch batch:
            if (batch.IsLast)
            {
              closer.OnMarker(batch.Attempt);
            }
            if (batch.Lines.Count > 0)
            {
              yield return new SseItem<object>(ToEvent(batch), LogEvent);
              lastSent = timeProvider.GetTimestamp();
            }
            break;

          case JobStatusChanged change:
            closer.OnStatus(change.Status, change.Attempt);
            break;

          case StatusFeedReset:
            yield break;

          default:
            if (timeProvider.GetElapsedTime(lastSent) >= options.KeepAliveInterval)
            {
              yield return new SseItem<object>(new SsePingHttpResponse(), SseStream.PingEvent);
              lastSent = timeProvider.GetTimestamp();
            }
            break;
        }
      }
    }
    finally
    {
      await stop.CancelAsync();
      await Task.WhenAll(pumps);
      subscription.Dispose();
    }
  }

  private static async Task PumpStatusesAsync(
    JobStatusSubscription subscription, ChannelWriter<object> signals, CancellationToken ct)
  {
    try
    {
      await foreach (var update in subscription.Reader.ReadAllAsync(ct))
      {
        if (update is JobStatusUpdate job)
        {
          await signals.WriteAsync(job.Change, ct);
        }
      }
      if (subscription.End == SubscriptionEnd.Reset)
      {
        await signals.WriteAsync(StatusFeedReset.Instance, ct);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
    }
  }

  private static async Task PumpLogsAsync(
    Guid jobId, IOffsetType start, JobLogStreamReader reader, ChannelWriter<object> signals, ILogger logger, CancellationToken ct)
  {
    try
    {
      await foreach (var batch in reader.ReadAsync(jobId, start, ct))
      {
        await signals.WriteAsync(batch, ct);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
    }
    catch (Exception e)
    {
      LogStreamFailed(logger, e, jobId);
    }
  }

  private sealed class StatusFeedReset
  {
    public static readonly StatusFeedReset Instance = new();
  }

  private static JobLogEventHttpResponse ToEvent(LogBatch batch) => new(
    batch.Attempt,
    batch.FirstSeq,
    [.. batch.Lines.Select(l => new JobLogStreamLineHttpResponse(
      LogStreamNames.ToName(l.Stream), l.Ts, l.Text))]);

  [LoggerMessage(1, LogLevel.Warning, "Reading the log stream for job {JobId} failed; the connection gets no more log lines and closes by the job status.")]
  private static partial void LogStreamFailed(ILogger logger, Exception exception, Guid jobId);
}
