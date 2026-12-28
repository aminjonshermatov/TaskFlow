using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Events;
using TaskFlow.Coordinator.Events.Http;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.IntegrationTests.Coordinator.Events;

[Collection(InfraCollectionDefinition.Name)]
public sealed class EventStreamEndpointTests(CoordinatorFixture coordinator, InfraFixture infra) : IClassFixture<CoordinatorFixture>
{
  private const string Url = "/api/events/stream";
  private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(15);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task SagaEvents_ReachSubscribersOfBothCoordinators()
  {
    await infra.EnsureMessagingTopologyAsync(coordinator.Factory.VHost, Ct);
    await using var second = new CoordinatorFactory(coordinator.Factory.PostgresConnectionString, infra);
    using var secondClient = second.CreateClient();
    await WaitUntilReadyAsync(coordinator.Client);
    await WaitUntilReadyAsync(secondClient);

    await using var first = await SseTestStream.OpenAsync(coordinator.Client, Url, Ct);
    await using var other = await SseTestStream.OpenAsync(secondClient, Url, Ct);
    Assert.Equal("text/event-stream", first.ContentType);

    var startAt = TimeProvider.System.GetUtcNow().AddHours(1).ToString("O", CultureInfo.InvariantCulture);
    using var submitted = await coordinator.Client.PostAsJsonAsync("/api/jobs", new { command = "echo hi", timeoutSeconds = 10, startAt }, Ct);
    var job = await submitted.Content.ReadFromJsonAsync<JobHttpResponse>(Ct);
    Assert.NotNull(job);

    var scheduled = new JobUpdatedHttpResponse(job.Id, JobStatus.Scheduled, 0, null, 0);
    Assert.Equal(scheduled, await ReadJobUpdateAsync(first, job.Id));
    Assert.Equal(scheduled, await ReadJobUpdateAsync(other, job.Id));

    using var canceled = await secondClient.PostAsync($"/api/jobs/{job.Id}/cancel", null, Ct);
    canceled.EnsureSuccessStatusCode();

    var cancel = new JobUpdatedHttpResponse(job.Id, JobStatus.Canceled, 0, null, 0);
    Assert.Equal(cancel, await ReadJobUpdateAsync(first, job.Id));
    Assert.Equal(cancel, await ReadJobUpdateAsync(other, job.Id));
  }

  [Fact]
  public async Task ClientDisconnect_Unsubscribes()
  {
    var hub = coordinator.Factory.Services.GetRequiredService<JobStatusHub>();
    var before = hub.AllSubscriberCount;

    var stream = await SseTestStream.OpenAsync(coordinator.Client, Url, Ct);
    await WaitUntilAsync(() => hub.AllSubscriberCount == before + 1);
    await stream.DisposeAsync();

    await WaitUntilAsync(() => hub.AllSubscriberCount == before);
  }

  [Fact]
  public async Task QuietStream_SendsKeepAlivePings()
  {
    await using var factory = coordinator.Factory.WithWebHostBuilder(b => b.UseSetting("EventStream:KeepAliveInterval", "00:00:00.200"));
    using var client = factory.CreateClient();

    await using var stream = await SseTestStream.OpenAsync(client, Url, Ct);
    var ping = await stream.ReadEventAsync(EventTimeout, Ct);

    Assert.Equal("ping", ping?.Type);
    Assert.Equal("{}", ping?.Data);
  }

  [Fact]
  public async Task ClientThatDoesNotRead_IsDisconnected_OthersKeepGettingEvents()
  {
    const int Published = 20_000;
    await using var factory = coordinator.Factory.WithWebHostBuilder(b => b.UseSetting("EventStream:ConnectionBuffer", "4"));
    using var client = factory.CreateClient();
    var hub = factory.Services.GetRequiredService<JobStatusHub>();
    using var slowDisconnects = new MetricCollector<long>(
      factory.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, EventStreamMetrics.SlowDisconnectsName);
    using var reader = hub.SubscribeAll(Published);

    await using var stream = await SseTestStream.OpenAsync(client, Url, Ct);
    await WaitUntilAsync(() => hub.AllSubscriberCount == 2);
    for (var i = 0; i < Published; i++)
    {
      hub.Publish(new JobStatusChanged(Guid.CreateVersion7(), JobStatus.Running, 1));
    }

    await WaitUntilAsync(() => hub.AllSubscriberCount == 1);
    var received = 0;
    while (await stream.ReadEventAsync(EventTimeout, Ct) is { } sse)
    {
      Assert.Equal(EventStreamEndpoint.JobUpdatedEvent, sse.Type);
      received++;
    }

    Assert.InRange(received, 0, Published - 1);
    Assert.Equal(1, Assert.Single(slowDisconnects.GetMeasurementSnapshot()).Value);
    Assert.False(reader.End == SubscriptionEnd.TooSlow);
    Assert.Equal(Published, reader.Reader.Count);
  }

  [Fact]
  public async Task BrokerOutage_ClosesStreams_SoClientsReconnectAndReload()
  {
    await infra.EnsureMessagingTopologyAsync(coordinator.Factory.VHost, Ct);
    var client = coordinator.Client;
    var hub = coordinator.Factory.Services.GetRequiredService<JobStatusHub>();
    await WaitUntilReadyAsync(client);
    var startAt = TimeProvider.System.GetUtcNow().AddHours(1).ToString("O", CultureInfo.InvariantCulture);
    using var submitted = await client.PostAsJsonAsync("/api/jobs", new { command = "echo hi", timeoutSeconds = 10, startAt }, Ct);
    var job = await submitted.Content.ReadFromJsonAsync<JobHttpResponse>(Ct);
    Assert.NotNull(job);

    await using var events = await SseTestStream.OpenAsync(client, Url, Ct);
    await using var logs = await SseTestStream.OpenAsync(client, $"/api/jobs/{job.Id}/logs/stream", Ct);
    await WaitUntilAsync(() => hub.AllSubscriberCount == 1 && hub.SubscriberCount(job.Id) == 1);

    var closed = await infra.RabbitMq.ExecAsync(["rabbitmqctl", "close_all_connections", "--vhost", coordinator.Factory.VHost, "test outage"], Ct);
    Assert.Equal(0, closed.ExitCode);

    await ReadUntilClosedAsync(events);
    await ReadUntilClosedAsync(logs);
    Assert.Equal((0, 0), (hub.AllSubscriberCount, hub.SubscriberCount(job.Id)));

    await WaitUntilReadyAsync(client);
    await using var reconnected = await SseTestStream.OpenAsync(client, Url, Ct);
    await WaitUntilAsync(() => hub.AllSubscriberCount == 1);
    using var canceled = await client.PostAsync($"/api/jobs/{job.Id}/cancel", null, Ct);
    canceled.EnsureSuccessStatusCode();
    Assert.Equal(new JobUpdatedHttpResponse(job.Id, JobStatus.Canceled, 0, null, 0), await ReadJobUpdateAsync(reconnected, job.Id));
  }

  private static async Task ReadUntilClosedAsync(SseTestStream stream)
  {
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    deadline.CancelAfter(TimeSpan.FromSeconds(45));
    try
    {
      while (await stream.ReadEventAsync(TimeSpan.FromSeconds(45), deadline.Token) is not null)
      {
      }
    }
    catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
    {
      Assert.Fail("The stream was not closed after the broker outage.");
    }
  }

  private static async Task<JobUpdatedHttpResponse> ReadJobUpdateAsync(SseTestStream stream, Guid jobId)
  {
    while (true)
    {
      var sse = await stream.ReadEventAsync(EventTimeout, Ct) ?? throw new InvalidOperationException("Stream ended.");
      if (sse.Type == "ping")
      {
        continue;
      }
      Assert.Equal(EventStreamEndpoint.JobUpdatedEvent, sse.Type);
      var update = sse.Json<JobUpdatedHttpResponse>();
      if (update.JobId == jobId)
      {
        return update;
      }
    }
  }

  private static async Task WaitUntilReadyAsync(HttpClient client)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(EventTimeout * 2);
    while (true)
    {
      using var response = await client.GetAsync("/healthz/ready", timeout.Token);
      if (response.IsSuccessStatusCode)
      {
        return;
      }
      await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
    }
  }

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(EventTimeout);
    while (!condition())
    {
      await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
    }
  }
}
