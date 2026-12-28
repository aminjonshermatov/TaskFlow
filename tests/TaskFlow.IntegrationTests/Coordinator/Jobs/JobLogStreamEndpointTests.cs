using System.Net;
using System.Text.Json;

using MassTransit;

using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Logs;
using TaskFlow.Coordinator.Events;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Logs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobLogStreamEndpointTests(CoordinatorFixture coordinator, InfraFixture infra) : IClassFixture<CoordinatorFixture>
{
  private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(15);

  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;
  private JobLogStreamReader Reader => Factory.Services.GetRequiredService<JobLogStreamReader>();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task UnknownJob_Is404()
  {
    await using var stream = await OpenAsync(Guid.CreateVersion7());

    Assert.Equal(HttpStatusCode.NotFound, stream.StatusCode);
  }

  [Fact]
  public async Task FinishedJob_WithItsMarkerArchived_EndsAtOnce_WithoutReadingTheStream()
  {
    var jobId = await SeedJobAsync(JobStatus.Succeeded, attempt: 1);
    await ArchiveAsync(Row(jobId, 1, 0, ["a", "b"], offset: 1), Row(jobId, 1, 2, [], offset: 2, isLast: true));
    var opened = Reader.OpenedConsumers;

    await using var stream = await OpenAsync(jobId);
    var events = await stream.ReadUntilEndAsync(EventTimeout, Ct);

    Assert.Equal("text/event-stream", stream.ContentType);
    var end = Assert.Single(events);
    Assert.Equal(new JobLogEndHttpResponse(JobStatus.Succeeded, "completed"), end.Json<JobLogEndHttpResponse>());
    Assert.Equal(opened, Reader.OpenedConsumers);
  }

  [Fact]
  public async Task OnlyTheTailNotYetArchived_IsStreamed()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    var jobId = await SeedJobAsync(JobStatus.Running, attempt: 1);
    var stranger = Guid.CreateVersion7();
    await LogStreamTestProducer.PublishAsync(infra, Factory.VHost,
      [Batch(jobId, 1, 0, "archived"), Batch(stranger, 1, 0, "not mine"), Batch(jobId, 1, 1, "tail 1"), Batch(jobId, 1, 2, "tail 2")], Ct);
    var published = await LogStreamTestProducer.ReadAsync(infra, Factory.VHost, jobId, 3, Ct);
    await ArchiveAsync(Row(jobId, 1, 0, ["archived"], offset: (long)published[0].Offset));

    await using var stream = await OpenAsync(jobId);
    var first = await ReadLogAsync(stream);
    var second = await ReadLogAsync(stream);

    Assert.Equal((1L, "tail 1"), (first.FirstSeq, first.Lines[0].Text));
    Assert.Equal((2L, "tail 2"), (second.FirstSeq, second.Lines[0].Text));

    await LogStreamTestProducer.PublishAsync(infra, Factory.VHost, [Marker(jobId, 1, 3)], Ct);
    await PublishStatusAsync(jobId, JobStatus.Succeeded, 1);
    var rest = await stream.ReadUntilEndAsync(EventTimeout, Ct);
    Assert.Equal(new JobLogEndHttpResponse(JobStatus.Succeeded, "completed"), Assert.Single(rest).Json<JobLogEndHttpResponse>());
  }

  [Fact]
  public async Task ConnectedBeforeTheStart_GetsLiveLines_ThenEndsAfterTheTerminalStatus()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    var jobId = await SeedJobAsync(JobStatus.Scheduled, attempt: 0);

    await using var stream = await OpenAsync(jobId);
    await WaitForSubscriptionAsync(jobId);
    await PublishStatusAsync(jobId, JobStatus.Queued, 1);
    await LogStreamTestProducer.PublishAsync(infra, Factory.VHost, [Batch(jobId, 1, 0, "hello", "world")], Ct);

    var log = await ReadLogAsync(stream);
    Assert.Equal(["hello", "world"], log.Lines.Select(l => l.Text));
    Assert.Equal("stdout", log.Lines[0].Stream);

    await LogStreamTestProducer.PublishAsync(infra, Factory.VHost, [Marker(jobId, 1, 2)], Ct);
    await PublishStatusAsync(jobId, JobStatus.Succeeded, 1);
    var end = Assert.Single(await stream.ReadUntilEndAsync(EventTimeout, Ct));
    Assert.Equal("completed", end.Json<JobLogEndHttpResponse>().Reason);
  }

  [Fact]
  public async Task JobStartingLater_StillGetsItsLines_WhenTheOffsetTimeIsAheadOfTheStream()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    var jobId = await SeedJobAsync(JobStatus.Scheduled, attempt: 0, startAt: TimeProvider.System.GetUtcNow().AddMinutes(10));

    await using var stream = await OpenAsync(jobId);
    await WaitUntilAsync(() => Reader.ActiveConsumers > 0);
    await LogStreamTestProducer.PublishAsync(infra, Factory.VHost, [Batch(jobId, 1, 0, "early start")], Ct);

    var log = await ReadLogAsync(stream);
    Assert.Equal("early start", log.Lines[0].Text);
  }

  [Fact]
  public async Task RetriedJob_StreamsBothAttempts_AndTheFirstMarkerDoesNotCloseIt()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    var jobId = await SeedJobAsync(JobStatus.Running, attempt: 1);

    await using var stream = await OpenAsync(jobId);
    await WaitForSubscriptionAsync(jobId);
    await LogStreamTestProducer.PublishAsync(infra, Factory.VHost, [Batch(jobId, 1, 0, "first try"), Marker(jobId, 1, 1)], Ct);
    await PublishStatusAsync(jobId, JobStatus.Retrying, 1);
    var first = await ReadLogAsync(stream);

    await PublishStatusAsync(jobId, JobStatus.Queued, 2);
    await LogStreamTestProducer.PublishAsync(infra, Factory.VHost, [Batch(jobId, 2, 0, "second try")], Ct);
    var second = await ReadLogAsync(stream);

    await LogStreamTestProducer.PublishAsync(infra, Factory.VHost, [Marker(jobId, 2, 1)], Ct);
    await PublishStatusAsync(jobId, JobStatus.Failed, 2);
    var end = Assert.Single(await stream.ReadUntilEndAsync(EventTimeout, Ct));

    Assert.Equal((1, "first try"), (first.Attempt, first.Lines[0].Text));
    Assert.Equal((2, "second try"), (second.Attempt, second.Lines[0].Text));
    Assert.Equal(new JobLogEndHttpResponse(JobStatus.Failed, "completed"), end.Json<JobLogEndHttpResponse>());
  }

  [Fact]
  public async Task JobCanceledBeforeItsFirstAttempt_EndsAtOnce()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    var jobId = await SeedJobAsync(JobStatus.Scheduled, attempt: 0);

    await using var stream = await OpenAsync(jobId);
    await WaitForSubscriptionAsync(jobId);
    await PublishStatusAsync(jobId, JobStatus.Canceled, 0);

    var end = Assert.Single(await stream.ReadUntilEndAsync(EventTimeout, Ct));
    Assert.Equal(new JobLogEndHttpResponse(JobStatus.Canceled, "completed"), end.Json<JobLogEndHttpResponse>());
  }

  [Fact]
  public async Task FinishedJobWithoutAMarker_EndsByTheTimeout()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    var jobId = await SeedJobAsync(JobStatus.Lost, attempt: 1);

    await using var stream = await OpenAsync(jobId);
    var end = Assert.Single(await stream.ReadUntilEndAsync(EventTimeout, Ct));

    Assert.Equal(new JobLogEndHttpResponse(JobStatus.Lost, "timeout"), end.Json<JobLogEndHttpResponse>());
  }

  [Fact]
  public async Task ClientGoingAway_ClosesTheStreamConsumer_AndTheSubscription()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    var jobId = await SeedJobAsync(JobStatus.Running, attempt: 1);
    var active = Reader.ActiveConsumers;

    var stream = await OpenAsync(jobId);
    await WaitUntilAsync(() => Reader.ActiveConsumers == active + 1);
    await stream.DisposeAsync();

    await WaitUntilAsync(() => Reader.ActiveConsumers == active);
    await WaitUntilAsync(() => Factory.Services.GetRequiredService<JobStatusHub>().SubscriberCount(jobId) == 0);
  }

  [Fact]
  public async Task QuietStream_SendsKeepAlivePings()
  {
    await infra.EnsureMessagingTopologyAsync(Factory.VHost, Ct);
    await using var factory = Factory.WithWebHostBuilder(b => b.UseSetting("LogStream:KeepAliveInterval", "00:00:00.200"));
    using var client = factory.CreateClient();
    var jobId = await SeedJobAsync(JobStatus.Running, attempt: 1);

    await using var stream = await SseTestStream.OpenAsync(client, $"/api/jobs/{jobId}/logs/stream", Ct);
    var ping = await stream.ReadEventAsync(EventTimeout, Ct);

    Assert.Equal("ping", ping?.Type);
  }

  private Task<SseTestStream> OpenAsync(Guid jobId) =>
    SseTestStream.OpenAsync(Client, $"/api/jobs/{jobId}/logs/stream", Ct);

  private static async Task<JobLogEventHttpResponse> ReadLogAsync(SseTestStream stream)
  {
    while (true)
    {
      var sse = await stream.ReadEventAsync(EventTimeout, Ct) ?? throw new InvalidOperationException("Stream ended.");
      if (sse.Type == "log")
      {
        return sse.Json<JobLogEventHttpResponse>();
      }
      Assert.Equal("ping", sse.Type);
    }
  }

  private Task WaitForSubscriptionAsync(Guid jobId) =>
    WaitUntilAsync(() => Factory.Services.GetRequiredService<JobStatusHub>().SubscriberCount(jobId) > 0);

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(EventTimeout);
    while (!condition())
    {
      await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
    }
  }

  private Task PublishStatusAsync(Guid jobId, string status, int attempt) =>
    Factory.Services.GetRequiredService<IBus>().Publish(new JobStatusChanged(jobId, status, attempt), Ct);

  private async Task<Guid> SeedJobAsync(string state, int attempt, DateTimeOffset? startAt = null)
  {
    var jobId = Guid.CreateVersion7();
    var now = TimeProvider.System.GetUtcNow();
    await using var scope = Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.Jobs.Add(new JobState
    {
      CorrelationId = jobId,
      CurrentState = state,
      CurrentAttempt = attempt,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = startAt ?? now,
      CreatedAt = now,
      UpdatedAt = now,
    });
    await db.SaveChangesAsync(Ct);
    return jobId;
  }

  private async Task ArchiveAsync(params JobLogBatch[] rows)
  {
    await using var scope = Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.JobLogBatches.AddRange(rows);
    await db.SaveChangesAsync(Ct);
  }

  private static LogBatch Batch(Guid jobId, int attempt, long firstSeq, params string[] texts) =>
    new(jobId, attempt, firstSeq, [.. texts.Select(t => new LogLine(LogStream.Stdout, TimeProvider.System.GetUtcNow(), t))]);

  private static LogBatch Marker(Guid jobId, int attempt, long firstSeq) => new(jobId, attempt, firstSeq, [], IsLast: true);

  private static JobLogBatch Row(Guid jobId, int attempt, long firstSeq, string[] texts, long offset, bool isLast = false)
  {
    IReadOnlyList<LogLine> lines = [.. texts.Select(t => new LogLine(LogStream.Stdout, DateTimeOffset.UnixEpoch, t))];
    return new JobLogBatch
    {
      JobId = jobId,
      Attempt = attempt,
      FirstSeq = firstSeq,
      LineCount = lines.Count,
      IsLast = isLast,
      Lines = JsonSerializer.Serialize(lines, LogsJsonContext.Default.IReadOnlyListLogLine),
      StreamOffset = offset,
      ArchivedAt = TimeProvider.System.GetUtcNow(),
    };
  }
}
