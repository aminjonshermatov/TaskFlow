using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc;

using TaskFlow.Coordinator.Events.Http;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;

namespace TaskFlow.IntegrationTests.Coordinator.Runs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RunEndpointTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private HttpClient Client => coordinator.Client;

  private static string[] On(params string[] keys) => keys;

  private static string Later => TimeProvider.System.GetUtcNow().AddHours(1).ToString("O", CultureInfo.InvariantCulture);

  private static object SpecRun(string? startAt = null) => new
  {
    name = "nightly",
    tasks = new object[]
    {
      new { key = "fetch", command = "./fetch.sh", timeoutSeconds = 600, startAt },
      new { key = "build", command = "make", timeoutSeconds = 60, dependsOn = On("fetch") },
      new { key = "test", command = "make test", timeoutSeconds = 60, dependsOn = On("build") },
      new { key = "lint", command = "make lint", timeoutSeconds = 60, dependsOn = On("fetch") },
      new { key = "report", command = "./report.sh", timeoutSeconds = 60, dependsOn = On("test", "lint"), triggerRule = "all_done" },
    },
  };

  [Fact]
  public async Task Limits_of_a_task_are_stored_and_returned_with_its_job()
  {
    var run = await CreateAsync(new
    {
      tasks = new object[]
      {
        new { key = "heavy", command = "make", timeoutSeconds = 60, startAt = Later, memoryMiB = 2048, cpuMillis = 2500 },
        new { key = "plain", command = "make", timeoutSeconds = 60, startAt = Later },
      },
    });

    async Task<JobHttpResponse> JobOfAsync(string key) =>
      (await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{run.Tasks.Single(task => task.Key == key).JobId}", Ct))!;
    var heavy = await JobOfAsync("heavy");
    var plain = await JobOfAsync("plain");
    Assert.Equal((2048, 2500), (heavy.MemoryMiB, heavy.CpuMillis));
    Assert.Equal((null, null), (plain.MemoryMiB, plain.CpuMillis));
  }

  private async Task<HttpResponseMessage> PostAsync(object body, string? idempotencyKey = null)
  {
    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/runs") { Content = JsonContent.Create(body) };
    if (idempotencyKey is not null)
    {
      request.Headers.Add(IdempotencyHeaders.Key, idempotencyKey);
    }
    return await Client.SendAsync(request, Ct);
  }

  private async Task<RunHttpResponse> CreateAsync(object body)
  {
    using var response = await PostAsync(body);
    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    return (await response.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!;
  }

  private async Task<ValidationProblemDetails> ValidationErrorsAsync(object body)
  {
    using var response = await PostAsync(body);
    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct))!;
  }

  private async Task<RunHttpResponse> WaitForRunAsync(Guid runId, Func<RunHttpResponse, bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);
    while (true)
    {
      var run = (await Client.GetFromJsonAsync<RunHttpResponse>($"/api/runs/{runId}", timeout.Token))!;
      if (condition(run))
      {
        return run;
      }
      await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
    }
  }

  [Fact]
  public async Task Spec_run_is_created_with_roots_scheduled_children_blocked_and_its_edges()
  {
    using var response = await PostAsync(SpecRun(startAt: Later));

    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    var run = (await response.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!;
    Assert.Equal($"/api/runs/{run.Id}", response.Headers.Location?.AbsolutePath);
    Assert.Equal(("nightly", "running"), (run.Name, run.Status));
    Assert.Equal(["build", "fetch", "lint", "report", "test"], run.Tasks.Select(t => t.Key));
    Assert.Equal("scheduled", run.Tasks.Single(t => t.Key == "fetch").Status);
    Assert.All(run.Tasks.Where(t => t.Key != "fetch"), t => Assert.Equal("blocked", t.Status));
    Assert.Equal("all_done", run.Tasks.Single(t => t.Key == "report").TriggerRule);
    Assert.Equal("all_success", run.Tasks.Single(t => t.Key == "build").TriggerRule);
    Assert.All(run.Tasks, t => Assert.Equal(t.Key, t.Name));
    Assert.Equal(
      [["build", "test"], ["fetch", "build"], ["fetch", "lint"], ["lint", "report"], ["test", "report"]],
      run.Edges.Select(e => e.ToArray()));
  }

  [Fact]
  public async Task Same_key_and_body_replays_the_run_and_another_body_is_rejected()
  {
    var key = Guid.CreateVersion7().ToString();
    var startAt = Later;
    using var created = await PostAsync(SpecRun(startAt), key);
    var run = (await created.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!;

    using var replayed = await PostAsync(SpecRun(startAt), key);
    using var mismatch = await PostAsync(new { tasks = new[] { new { key = "only", command = "echo", timeoutSeconds = 10 } } }, key);

    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
    Assert.Equal("true", replayed.Headers.GetValues(IdempotencyHeaders.Replayed).Single());
    Assert.Equal(run.Id, (await replayed.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!.Id);
    Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
  }

  [Fact]
  public async Task Invalid_graph_is_rejected_with_the_path_of_each_field()
  {
    var problem = await ValidationErrorsAsync(new
    {
      tasks = new object[]
      {
        new { key = "a", command = "echo", timeoutSeconds = 10, dependsOn = On("missing", "a") },
        new { key = "a", command = "echo", timeoutSeconds = 0 },
        new { key = "Bad Key", command = " ", timeoutSeconds = 10, triggerRule = "sometimes" },
      },
    });

    Assert.Contains("Tasks[0].DependsOn[0]", problem.Errors.Keys);
    Assert.Contains("Tasks[0].DependsOn[1]", problem.Errors.Keys);
    Assert.Contains("Tasks[1].Key", problem.Errors.Keys);
    Assert.Contains("Tasks[1].TimeoutSeconds", problem.Errors.Keys);
    Assert.Contains("Tasks[2].Key", problem.Errors.Keys);
    Assert.Contains("Tasks[2].Command", problem.Errors.Keys);
    Assert.Contains("Tasks[2].TriggerRule", problem.Errors.Keys);
  }

  [Fact]
  public async Task Cycle_is_rejected_and_names_the_tasks_in_it()
  {
    var problem = await ValidationErrorsAsync(new
    {
      tasks = new object[]
      {
        new { key = "root", command = "echo", timeoutSeconds = 10 },
        new { key = "a", command = "echo", timeoutSeconds = 10, dependsOn = On("root", "c") },
        new { key = "b", command = "echo", timeoutSeconds = 10, dependsOn = On("a") },
        new { key = "c", command = "echo", timeoutSeconds = 10, dependsOn = On("b") },
      },
    });

    var message = Assert.Single(problem.Errors["Tasks"]);
    Assert.Contains("a, b, c", message, StringComparison.Ordinal);
    Assert.DoesNotContain("root", message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task Run_without_tasks_is_rejected()
  {
    var problem = await ValidationErrorsAsync(new { tasks = Array.Empty<object>() });

    Assert.Contains("Tasks", problem.Errors.Keys);
  }

  public static TheoryData<string, string> BadParentOutputs => new()
  {
    { "\"some\"", "Tasks[1].ParentOutputs" },
    { "[]", "Tasks[1].ParentOutputs" },
    { "[\"lint\"]", "Tasks[1].ParentOutputs[0]" },
    { "[\"build.docs\"]", "Tasks[1].ParentOutputs[0]" },
    { "[\"build\", \"build\"]", "Tasks[1].ParentOutputs[1]" },
  };

  [Theory]
  [MemberData(nameof(BadParentOutputs))]
  public async Task Parent_outputs_must_name_parents_and_their_declared_outputs(string parentOutputs, string field)
  {
    var problem = await ValidationErrorsAsync(new
    {
      tasks = new object[]
      {
        new { key = "build", command = "make", timeoutSeconds = 60, outputs = new[] { new { name = "dist", path = "dist" } } },
        new { key = "test", command = "make test", timeoutSeconds = 60, dependsOn = On("build"), parentOutputs = JsonDocument.Parse(parentOutputs).RootElement },
        new { key = "lint", command = "make lint", timeoutSeconds = 60 },
      },
    });

    Assert.Equal([field], problem.Errors.Keys);
  }

  [Fact]
  public async Task Own_paths_must_not_overlap_where_parent_outputs_go()
  {
    var problem = await ValidationErrorsAsync(new
    {
      tasks = new object[]
      {
        new { key = "build", command = "make", timeoutSeconds = 60, outputs = new[] { new { name = "dist", path = "dist" } } },
        new { key = "test", command = "make test", timeoutSeconds = 60, dependsOn = On("build"), outputs = new[] { new { name = "log", path = "inputs/build" } } },
      },
    });

    Assert.Equal(["Tasks[1].Outputs"], problem.Errors.Keys);
  }

  [Fact]
  public async Task Missing_own_input_is_unprocessable()
  {
    using var response = await PostAsync(new
    {
      tasks = new object[]
      {
        new { key = "build", command = "make", timeoutSeconds = 60, inputs = new[] { new { resourceId = Guid.CreateVersion7() } } },
      },
    });

    Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
  }

  [Fact]
  public async Task Created_run_lists_the_declared_outputs_of_its_tasks()
  {
    var run = await CreateAsync(new
    {
      tasks = new object[]
      {
        new
        {
          key = "build", command = "make", timeoutSeconds = 60, startAt = Later,
          outputs = new[] { new { name = "dist", path = "dist" }, new { name = "docs", path = "docs" } },
        },
        new { key = "test", command = "make test", timeoutSeconds = 60, dependsOn = On("build"), parentOutputs = "none" },
      },
    });

    var loaded = (await Client.GetFromJsonAsync<RunHttpResponse>($"/api/runs/{run.Id}", Ct))!;
    foreach (var response in new[] { run, loaded })
    {
      Assert.Equal(
        [new RunTaskOutputHttpResponse("dist", null), new RunTaskOutputHttpResponse("docs", null)],
        response.Tasks.Single(task => task.Key == "build").Outputs);
      Assert.Empty(response.Tasks.Single(task => task.Key == "test").Outputs);
    }
  }

  [Fact]
  public async Task Unknown_run_is_not_found()
  {
    using var get = await Client.GetAsync($"/api/runs/{Guid.CreateVersion7()}", Ct);
    using var cancel = await Client.PostAsync($"/api/runs/{Guid.CreateVersion7()}/cancel", null, Ct);

    Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
    Assert.Equal(HttpStatusCode.NotFound, cancel.StatusCode);
  }

  [Fact]
  public async Task Cancel_cancels_every_task_and_then_the_run_is_canceled()
  {
    var run = await CreateAsync(SpecRun(startAt: Later));

    using var cancel = await Client.PostAsync($"/api/runs/{run.Id}/cancel", null, Ct);
    Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);

    var canceled = await WaitForRunAsync(run.Id, r => r.Status == "canceled");
    Assert.All(canceled.Tasks, t => Assert.Equal("canceled", t.Status));
    using var again = await Client.PostAsync($"/api/runs/{run.Id}/cancel", null, Ct);
    Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
  }

  [Fact]
  public async Task Run_list_is_newest_first_with_task_counts_by_status_and_pages()
  {
    var older = await CreateAsync(SpecRun(startAt: Later));
    var newer = await CreateAsync(SpecRun(startAt: Later));

    var page = (await Client.GetFromJsonAsync<RunPageHttpResponse>("/api/runs?status=running&limit=1", Ct))!;
    Assert.Equal(newer.Id, Assert.Single(page.Items).Id);
    Assert.Equal(5, page.Items[0].TaskCount);
    Assert.Equal(new Dictionary<string, int> { ["scheduled"] = 1, ["blocked"] = 4 }, page.Items[0].TaskStatusCounts);
    Assert.Equal(newer.Id, page.NextAfter);

    var next = (await Client.GetFromJsonAsync<RunPageHttpResponse>($"/api/runs?status=running&limit=1&after={page.NextAfter}", Ct))!;
    Assert.Equal(older.Id, Assert.Single(next.Items).Id);

    using var bad = await Client.GetAsync("/api/runs?status=sleeping", Ct);
    Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
  }

  [Fact]
  public async Task Job_list_filters_tasks_of_a_run_and_jobs_without_a_run()
  {
    var run = await CreateAsync(SpecRun(startAt: Later));
    using var standaloneJob = await Client.PostAsJsonAsync("/api/jobs", new { command = "echo alone", timeoutSeconds = 10, startAt = Later }, Ct);
    var alone = (await standaloneJob.Content.ReadFromJsonAsync<JobHttpResponse>(Ct))!;

    var tasks = (await Client.GetFromJsonAsync<JobPageHttpResponse>($"/api/jobs?runId={run.Id}", Ct))!;
    var standalone = (await Client.GetFromJsonAsync<JobPageHttpResponse>("/api/jobs?standalone=true&limit=200", Ct))!;
    using var both = await Client.GetAsync($"/api/jobs?runId={run.Id}&standalone=true", Ct);

    Assert.Equal(5, tasks.Items.Count);
    Assert.All(tasks.Items, job => Assert.Equal(run.Id, job.RunId));
    Assert.Equal(["build", "fetch", "lint", "report", "test"], tasks.Items.Select(job => job.TaskKey).Order(StringComparer.Ordinal));
    Assert.Contains(standalone.Items, job => job.Id == alone.Id);
    Assert.All(standalone.Items, job => Assert.Null(job.RunId));
    Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
  }

  [Fact]
  public async Task Creating_a_run_announces_it_on_the_event_stream()
  {
    await using var stream = await SseTestStream.OpenAsync(Client, "/api/events/stream", Ct);

    var run = await CreateAsync(SpecRun(startAt: Later));

    while (true)
    {
      var sse = await stream.ReadEventAsync(TimeSpan.FromSeconds(15), Ct) ?? throw new InvalidOperationException("Stream ended.");
      if (sse.Type != EventStreamEndpoint.RunUpdatedEvent)
      {
        continue;
      }
      var update = sse.Json<RunUpdatedHttpResponse>();
      if (update.RunId == run.Id)
      {
        Assert.Equal("running", update.Status);
        return;
      }
    }
  }
}
