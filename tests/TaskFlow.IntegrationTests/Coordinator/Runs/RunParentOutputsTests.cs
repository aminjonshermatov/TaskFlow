using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Worker.Cancellation;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Resources;

namespace TaskFlow.IntegrationTests.Coordinator.Runs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RunParentOutputsTests(CoordinatorFixture coordinator, InfraFixture infra) : IClassFixture<CoordinatorFixture>, IDisposable
{
  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-run-outputs-{Guid.CreateVersion7():N}");

  private static readonly string[] Parents = ["build", "test"];

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose()
  {
    if (Directory.Exists(_workRoot))
    {
      Directory.Delete(_workRoot, recursive: true);
    }
  }

  [Fact]
  public async Task Report_sees_the_output_of_the_built_and_the_failed_parent_and_gets_the_new_one_after_a_retry()
  {
    await infra.PrepareRunJobQueueAsync(coordinator.Factory.VHost, Ct);
    var runner = new FileRunner(_workRoot);
    using var worker = infra.BuildWorkerHost(
      runner,
      new Dictionary<string, string?> { ["RabbitMq:VHost"] = coordinator.Factory.VHost },
      configureServices: services =>
      {
        services.Replace(ServiceDescriptor.Scoped<IAttemptStartCheck, SagaAttemptStartCheck>());
        services.AddHttpClient();
        services.AddOptions<ResourceTransferOptions>();
        services.AddSingleton<ResourceCache>();
        services.AddSingleton<IResourceTransfers, ResourceTransfers>();
        services.AddSingleton<IProcessRunner>(sp => runner.Use(sp.GetRequiredService<IResourceTransfers>()));
      });
    await worker.StartAsync(Ct);
    try
    {
      using var response = await coordinator.Client.PostAsJsonAsync("/api/runs", new
      {
        name = "outputs",
        tasks = new object[]
        {
          new { key = "build", command = "build", timeoutSeconds = 60, outputs = new[] { new { name = "dist", path = "dist" } } },
          new { key = "test", command = "test", timeoutSeconds = 60, outputs = new[] { new { name = "report", path = "report.txt" } } },
          new { key = "report", command = "report", timeoutSeconds = 60, dependsOn = Parents, triggerRule = "all_done" },
        },
      }, Ct);
      Assert.Equal(HttpStatusCode.Created, response.StatusCode);
      var run = (await response.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!;
      Assert.Equal(
        [("dist", (Guid?)null)],
        run.Tasks.Single(task => task.Key == "build").Outputs.Select(output => (output.Name, output.ResourceId)));

      var failed = await WaitForRunAsync(run.Id, r => r.Status == "failed");
      Assert.Equal(
        new Dictionary<string, string> { ["build"] = "succeeded", ["report"] = "succeeded", ["test"] = "failed" },
        failed.Tasks.ToDictionary(task => task.Key, task => task.Status));
      Assert.NotNull(Assert.Single(failed.Tasks.Single(task => task.Key == "test").Outputs).ResourceId);

      var seen = Assert.Single(runner.Reports);
      Assert.Equal("app v1", seen.Files["inputs/build/dist/app"]);
      Assert.Equal("report of attempt 1", seen.Files["inputs/test/report.txt"]);
      Assert.Equal(
        [("inputs/build", "build", "dist", "succeeded"), ("inputs/test", "test", "report", "failed")],
        seen.Manifest);

      var testId = failed.Tasks.Single(task => task.Key == "test").JobId;
      using var retry = await coordinator.Client.PostAsJsonAsync($"/api/jobs/{testId}/retry", new { attempt = 1, downstream = "all" }, Ct);
      Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);

      await WaitForRunAsync(run.Id, r => r.Status == "succeeded");
      var again = runner.Reports.Last();
      Assert.Equal(2, runner.Reports.Count);
      Assert.Equal("report of attempt 2", again.Files["inputs/test/report.txt"]);
      Assert.Contains(("inputs/test", "test", "report", "succeeded"), again.Manifest);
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

  private sealed record SeenReport(Dictionary<string, string> Files, List<(string Path, string ParentKey, string Output, string ParentStatus)> Manifest);

  private sealed class FileRunner(string root) : IProcessRunner
  {
    private IResourceTransfers? _transfers;

    public ConcurrentQueue<SeenReport> Reports { get; } = new();

    public FileRunner Use(IResourceTransfers transfers)
    {
      _transfers = transfers;
      return this;
    }

    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      var transfers = _transfers ?? throw new InvalidOperationException("Transfers are not set.");
      var workdir = Path.Combine(root, request.JobId.ToString(), request.Attempt.ToString(CultureInfo.InvariantCulture));
      Directory.CreateDirectory(workdir);
      if (request.HasInputs && await transfers.DownloadInputsAsync(request.Inputs, request.Missing, workdir, ct) is { } problem)
      {
        return new ProcessRunResult(JobResult.Failed, null, problem.Message) { InputsError = problem.Message, InputsConflict = problem.Conflict };
      }
      if (request.BeforeStart is { } beforeStart)
      {
        await beforeStart();
      }

      var result = new ProcessRunResult(JobResult.Succeeded, 0, null);
      switch (request.Command)
      {
        case "build":
          Directory.CreateDirectory(Path.Combine(workdir, "dist"));
          await File.WriteAllTextAsync(Path.Combine(workdir, "dist", "app"), "app v1", ct);
          break;
        case "test":
          await File.WriteAllTextAsync(Path.Combine(workdir, "report.txt"), $"report of attempt {request.Attempt}", ct);
          if (request.Attempt == 1)
          {
            result = new ProcessRunResult(JobResult.Failed, 1, null);
          }
          break;
        case "report":
          Reports.Enqueue(await ReadAsync(workdir, ct));
          break;
      }

      return request.Outputs.Count == 0
        ? result
        : result with { Outputs = await transfers.UploadOutputsAsync(request.Outputs, workdir, ct) };
    }

    private static async Task<SeenReport> ReadAsync(string workdir, CancellationToken ct)
    {
      var inputs = Path.Combine(workdir, "inputs");
      var files = new Dictionary<string, string>(StringComparer.Ordinal);
      foreach (var file in Directory.EnumerateFiles(inputs, "*", SearchOption.AllDirectories))
      {
        files[Path.GetRelativePath(workdir, file).Replace('\\', '/')] = await File.ReadAllTextAsync(file, ct);
      }

      using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(workdir, ResourceTransfers.InputsManifest), ct));
      List<(string, string, string, string)> entries =
      [
        .. manifest.RootElement.EnumerateArray().Select(entry => (
          entry.GetProperty("path").GetString()!,
          entry.GetProperty("parentKey").GetString()!,
          entry.GetProperty("output").GetString()!,
          entry.GetProperty("parentStatus").GetString()!)),
      ];
      return new SeenReport(files, entries);
    }
  }
}
