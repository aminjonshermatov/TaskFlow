using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using OpenTelemetry.Trace;

using TaskFlow.Coordinator.Dispatching;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.ServiceDefaults;
using TaskFlow.UnitTests.Fixtures;

namespace TaskFlow.IntegrationTests.Coordinator.Runs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RunObservabilityTests(InfraFixture infra)
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static object TwoTaskRun(string? startAt) => new
  {
    name = "observed",
    tasks = new object[]
    {
      new { key = "fetch", command = "./fetch.sh", timeoutSeconds = 60, startAt },
      new { key = "build", command = "make", timeoutSeconds = 60, dependsOn = On("fetch") },
    },
  };

  private static string[] On(params string[] keys) => keys;

  [Fact]
  public async Task Created_runs_are_counted_but_replays_are_not()
  {
    await using var factory = await CoordinatorFactory.CreateAsync(infra, Ct);
    using var client = factory.CreateClient();
    using var submitted = new MetricCollector<long>(
      factory.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, RunMetrics.SubmittedName);
    var later = TimeProvider.System.GetUtcNow().AddHours(1).ToString("O", CultureInfo.InvariantCulture);
    var key = Guid.CreateVersion7().ToString();

    using var created = await PostAsync(client, TwoTaskRun(later), key);
    using var replayed = await PostAsync(client, TwoTaskRun(later), key);

    Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (created.StatusCode, replayed.StatusCode));
    Assert.Equal(1, submitted.GetMeasurementSnapshot().Sum(m => m.Value));
  }

  [Fact]
  public async Task Every_task_keeps_the_trace_of_the_run_submit_and_its_dispatch_links_to_it()
  {
    var spans = new CollectedSpans();
    await using var baseFactory = await CoordinatorFactory.CreateAsync(infra, Ct);
    await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
      services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans.CreateProcessor()))));
    using var client = factory.CreateClient();

    using var response = await PostAsync(client, TwoTaskRun(startAt: null));
    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    var run = (await response.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!;

    var submit = await spans.WaitForAsync(
      span => span.Kind == ActivityKind.Server && Equals(span.GetTagItem(OtelConstants.RunIdTag), run.Id.ToString()), WaitTimeout, Ct);
    var expected = $"00-{submit.TraceId.ToHexString()}-{submit.SpanId.ToHexString()}-01";
    await using (var scope = factory.Services.CreateAsyncScope())
    {
      var traceParents = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
        .AsNoTracking()
        .Where(job => job.RunId == run.Id)
        .Select(job => job.TraceParent)
        .ToListAsync(Ct);
      Assert.Equal([expected, expected], traceParents);
    }

    var fetch = run.Tasks.Single(task => task.Key == "fetch").JobId.ToString();
    var dispatch = await spans.WaitForAsync(
      span => span.DisplayName == DueJobDispatcher.JobActivityName && Equals(span.GetTagItem(OtelConstants.JobIdTag), fetch),
      WaitTimeout, Ct);
    Assert.Contains(dispatch.Links, link => link.Context.TraceId == submit.TraceId && link.Context.SpanId == submit.SpanId);
  }

  private static async Task<HttpResponseMessage> PostAsync(HttpClient client, object body, string? idempotencyKey = null)
  {
    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/runs") { Content = JsonContent.Create(body) };
    if (idempotencyKey is not null)
    {
      request.Headers.Add(IdempotencyHeaders.Key, idempotencyKey);
    }
    return await client.SendAsync(request, Ct);
  }
}
