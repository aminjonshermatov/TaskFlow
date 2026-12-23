using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;

using MassTransit;

using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Npgsql;

using OpenTelemetry.Trace;

using TaskFlow.Contracts.Workers;
using TaskFlow.Coordinator.Bootstrap;
using TaskFlow.Coordinator.Dispatching;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Options;
using TaskFlow.ServiceDefaults;
using TaskFlow.ServiceDefaults.Tracing;
using TaskFlow.UnitTests.Fixtures;

namespace TaskFlow.IntegrationTests.Coordinator.Tracing;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobTracingTests(InfraFixture infra)
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task SubmittedJob_AttemptTraceStartsAtDispatcherAndLinksToSubmit()
  {
    var spans = new CollectedSpans();
    await using var baseFactory = await CoordinatorFactory.CreateAsync(infra, Ct);
    await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
      services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans.CreateProcessor()))));
    using var client = factory.CreateClient();

    using var response = await client.PostAsJsonAsync(
      "/api/jobs", new { command = "echo hi", timeoutSeconds = 10 }, Ct);
    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    var job = await response.Content.ReadFromJsonAsync<JobHttpResponse>(Ct);
    Assert.NotNull(job);
    var jobId = job.Id.ToString();

    var submit = await spans.WaitForAsync(
      span => span.Kind == ActivityKind.Server && HasJobTag(span, jobId), WaitTimeout, Ct);
    var storedTraceParent = await ReadTraceParentAsync(factory.Services, job.Id);
    Assert.Equal($"00-{submit.TraceId.ToHexString()}-{submit.SpanId.ToHexString()}-01", storedTraceParent);

    var dispatch = await spans.WaitForAsync(IsDispatchOf(jobId), WaitTimeout, Ct);
    Assert.Equal(default, dispatch.ParentSpanId);
    Assert.NotEqual(submit.TraceId, dispatch.TraceId);
    Assert.Contains(dispatch.Links, link => link.Context.TraceId == submit.TraceId && link.Context.SpanId == submit.SpanId);
    Assert.Contains(dispatch.Links, link => link.Context.TraceId != submit.TraceId);

    await spans.WaitForAsync(
      span => span.TraceId == dispatch.TraceId && span.Kind == ActivityKind.Consumer && HasJobTag(span, jobId),
      WaitTimeout, Ct);
    await spans.WaitForAsync(
      span => span.TraceId == dispatch.TraceId && span.Kind == ActivityKind.Producer
        && span.DisplayName.Contains("run-job", StringComparison.Ordinal),
      WaitTimeout, Ct);
  }

  [Fact]
  public async Task SecondDispatch_StartsNewTraceLinkedToTheSameSubmit()
  {
    var spans = new CollectedSpans();
    using var host = await StartDispatcherHostAsync(spans);
    var submit = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
    var jobId = await SeedDueJobAsync(host.Services, $"00-{submit.TraceId.ToHexString()}-{submit.SpanId.ToHexString()}-01");

    var first = await spans.WaitForAsync(IsDispatchOf(jobId.ToString()), WaitTimeout, Ct);
    await SetDueNowAsync(host.Services, jobId);
    var second = await spans.WaitForAsync(
      span => IsDispatchOf(jobId.ToString())(span) && span.TraceId != first.TraceId, WaitTimeout, Ct);

    Assert.Contains(first.Links, link => link.Context.TraceId == submit.TraceId && link.Context.SpanId == submit.SpanId);
    Assert.Contains(second.Links, link => link.Context.TraceId == submit.TraceId && link.Context.SpanId == submit.SpanId);
  }

  [Fact]
  public async Task BrokenTraceParent_JobIsDispatchedWithoutSubmitLink()
  {
    var spans = new CollectedSpans();
    using var host = await StartDispatcherHostAsync(spans);
    var jobId = await SeedDueJobAsync(host.Services, "garbage");

    var dispatch = await spans.WaitForAsync(IsDispatchOf(jobId.ToString()), WaitTimeout, Ct);

    var tickLink = Assert.Single(dispatch.Links).Context;
    var tick = await spans.WaitForAsync(
      span => span.DisplayName == DueJobDispatcher.TickActivityName && span.SpanId == tickLink.SpanId,
      WaitTimeout, Ct);
    Assert.Equal(1, tick.GetTagItem(DueJobDispatcher.BatchSizeTag));
    await spans.WaitForAsync(
      span => span.TraceId == dispatch.TraceId && span.Kind == ActivityKind.Consumer && HasJobTag(span, jobId.ToString()),
      WaitTimeout, Ct);
  }

  [Fact]
  public async Task EmptyTick_RecordsNoSpans()
  {
    var spans = new CollectedSpans();
    using var host = await BuildHostAsync(spans, services => services.AddJobDispatcher());
    var database = new NpgsqlConnectionStringBuilder(
      host.Services.GetRequiredService<IOptions<PostgresOptions>>().Value.ConnectionString).Database;

    Assert.Equal(0, await DispatchOnceAsync(host.Services));
    Assert.Equal(0, await DispatchOnceAsync(host.Services));

    Assert.DoesNotContain(spans.All, span => Equals(span.GetTagItem("db.namespace"), database));
    Assert.DoesNotContain(spans.All, span => span.DisplayName == DueJobDispatcher.TickActivityName);
  }

  [Fact]
  public async Task TickWithJobs_UpdateAfterPublishingStaysInTheTick()
  {
    var spans = new CollectedSpans();
    using var host = await BuildHostAsync(spans, services => services.AddJobDispatcher());
    await SeedDueJobAsync(host.Services, traceParent: null);
    await SeedDueJobAsync(host.Services, traceParent: null);

    Assert.Equal(2, await DispatchOnceAsync(host.Services));

    var tick = Assert.Single(spans.All, span => span.DisplayName == DueJobDispatcher.TickActivityName);
    Assert.Equal(2, tick.GetTagItem(DueJobDispatcher.BatchSizeTag));
    Assert.Contains(spans.All, span => span.ParentSpanId == tick.SpanId
      && span.GetTagItem("db.query.text") is string query
      && query.Contains("UPDATE jobs", StringComparison.OrdinalIgnoreCase)
      && query.Contains("due_at", StringComparison.Ordinal));
  }

  [Fact]
  public async Task UntracedPublish_OverRabbitMq_LeavesNoSpans()
  {
    var spans = new CollectedSpans();
    using var host = await StartHostAsync(spans, services => services.AddUntracedPublish<WorkerHeartbeat>());
    var bus = host.Services.GetRequiredService<IBus>();

    await bus.Publish(new WorkerHeartbeat($"tracing-test-{Guid.CreateVersion7()}", "host", null, DateTimeOffset.UnixEpoch), Ct);
    await bus.Publish(new TracingProbe(Guid.CreateVersion7()), Ct);

    await spans.WaitForAsync(
      span => span.DisplayName.EndsWith($"{nameof(TracingProbe)} send", StringComparison.Ordinal), WaitTimeout, Ct);
    Assert.DoesNotContain(spans.All, span => span.DisplayName.Contains(nameof(WorkerHeartbeat), StringComparison.Ordinal));
  }

  private static Func<Activity, bool> IsDispatchOf(string jobId) =>
    span => span.DisplayName == DueJobDispatcher.JobActivityName && HasJobTag(span, jobId);

  private static bool HasJobTag(Activity span, string jobId) =>
    Equals(span.GetTagItem(OtelConstants.JobIdTag), jobId);

  private Task<IHost> StartDispatcherHostAsync(CollectedSpans spans) =>
    StartHostAsync(spans, services => services.AddJobDispatcher());

  private async Task<IHost> StartHostAsync(CollectedSpans spans, Action<IServiceCollection> configureServices)
  {
    var host = await BuildHostAsync(spans, configureServices);
    try
    {
      await host.StartAsync(Ct);
      return host;
    }
    catch
    {
      host.Dispose();
      throw;
    }
  }

  private async Task<IHost> BuildHostAsync(CollectedSpans spans, Action<IServiceCollection> configureServices)
  {
    var host = await infra.BuildHostAsync(services =>
    {
      configureServices(services);
      services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans.CreateProcessor()));
    }, Ct);
    try
    {
      await using (var scope = host.Services.CreateAsyncScope())
      {
        await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database.MigrateAsync(Ct);
      }
      _ = host.Services.GetRequiredService<TracerProvider>();
      return host;
    }
    catch
    {
      host.Dispose();
      throw;
    }
  }

  private static async Task<int> DispatchOnceAsync(IServiceProvider services)
  {
    await using var scope = services.CreateAsyncScope();
    return await scope.ServiceProvider
      .GetRequiredService<IDueJobDispatcher>()
      .DispatchDueAsync(TimeSpan.FromSeconds(30), 50, Ct);
  }

  private static async Task<Guid> SeedDueJobAsync(IServiceProvider services, string? traceParent)
  {
    var now = TimeProvider.System.GetUtcNow();
    var job = new JobState
    {
      CorrelationId = Guid.CreateVersion7(),
      CurrentState = JobStatus.Scheduled,
      Command = "echo hi",
      TimeoutSeconds = 10,
      StartAt = now,
      DueAt = now,
      TraceParent = traceParent,
      CreatedAt = now,
      UpdatedAt = now,
    };
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.Jobs.Add(job);
    await db.SaveChangesAsync(Ct);
    return job.CorrelationId;
  }

  private static async Task SetDueNowAsync(IServiceProvider services, Guid jobId)
  {
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    var now = TimeProvider.System.GetUtcNow();
    await db.Jobs
      .Where(job => job.CorrelationId == jobId)
      .ExecuteUpdateAsync(s => s.SetProperty(j => j.DueAt, now), Ct);
  }

  private static async Task<string?> ReadTraceParentAsync(IServiceProvider services, Guid jobId)
  {
    await using var scope = services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
      .AsNoTracking()
      .Where(job => job.CorrelationId == jobId)
      .Select(job => job.TraceParent)
      .SingleAsync(Ct);
  }
}

public sealed record TracingProbe(Guid Id);
