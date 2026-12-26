using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;


using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Logs;

namespace TaskFlow.IntegrationTests.Coordinator.Runs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RunEndToEndTests(CoordinatorFixture coordinator, InfraFixture infra) : IClassFixture<CoordinatorFixture>
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static string[] On(params string[] keys) => keys;

  [Fact]
  public async Task Spec_run_passes_through_dispatcher_worker_and_both_sagas_in_dependency_order()
  {
    await infra.PrepareRunJobQueueAsync(Ct);
    var runner = new RecordingRunner(failing: "make test");
    using var worker = infra.BuildWorkerHost(runner);
    await worker.StartAsync(Ct);
    try
    {
      using var response = await coordinator.Client.PostAsJsonAsync("/api/runs", new
      {
        name = "nightly",
        tasks = new object[]
        {
          new { key = "fetch", command = "./fetch.sh", timeoutSeconds = 60 },
          new { key = "build", command = "make", timeoutSeconds = 60, dependsOn = On("fetch") },
          new { key = "test", command = "make test", timeoutSeconds = 60, dependsOn = On("build") },
          new { key = "lint", command = "make lint", timeoutSeconds = 60, dependsOn = On("fetch") },
          new { key = "deploy", command = "./deploy.sh", timeoutSeconds = 60, dependsOn = On("test", "lint") },
          new { key = "report", command = "./report.sh", timeoutSeconds = 60, dependsOn = On("test", "lint"), triggerRule = "all_done" },
        },
      }, Ct);
      Assert.Equal(HttpStatusCode.Created, response.StatusCode);
      var run = (await response.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!;

      var finished = await WaitForRunAsync(run.Id, r => r.Status is "succeeded" or "failed" or "canceled");

      Assert.Equal("failed", finished.Status);
      Assert.Equal(
        new Dictionary<string, string>
        {
          ["build"] = "succeeded",
          ["deploy"] = "upstream_failed",
          ["fetch"] = "succeeded",
          ["lint"] = "succeeded",
          ["report"] = "succeeded",
          ["test"] = "failed",
        },
        finished.Tasks.ToDictionary(t => t.Key, t => t.Status));
      Assert.DoesNotContain("./deploy.sh", runner.Started.Keys);
      Assert.True(runner.Started["make"] >= runner.Finished["./fetch.sh"]);
      Assert.True(runner.Started["make lint"] >= runner.Finished["./fetch.sh"]);
      Assert.True(runner.Started["./report.sh"] >= runner.Finished["make test"]);
      Assert.True(runner.Started["./report.sh"] >= runner.Finished["make lint"]);
    }
    finally
    {
      await worker.StopAsync(CancellationToken.None);
    }
  }

  private async Task<RunHttpResponse> WaitForRunAsync(Guid runId, Func<RunHttpResponse, bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(60));
    while (true)
    {
      var run = (await coordinator.Client.GetFromJsonAsync<RunHttpResponse>($"/api/runs/{runId}", timeout.Token))!;
      if (condition(run))
      {
        return run;
      }
      await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
    }
  }

  private sealed class RecordingRunner(string failing) : IProcessRunner
  {
    public ConcurrentDictionary<string, DateTimeOffset> Started { get; } = new();

    public ConcurrentDictionary<string, DateTimeOffset> Finished { get; } = new();

    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      Started[request.Command] = TimeProvider.System.GetUtcNow();
      await Task.Delay(TimeSpan.FromMilliseconds(50), ct);
      Finished[request.Command] = TimeProvider.System.GetUtcNow();
      return request.Command == failing
        ? new ProcessRunResult(JobResult.Failed, ExitCode: 1, Error: null)
        : new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null);
    }
  }
}
