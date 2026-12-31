using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using MassTransit;

using Microsoft.Extensions.DependencyInjection;

using RabbitMQ.Client;

using TaskFlow.Contracts.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Worker.Execution;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobPriorityTests(InfraFixture infra) : IAsyncLifetime
{
  private static readonly string[] RetryOnFailed = ["failed"];

  private CoordinatorFactory? _factory;
  private HttpClient? _client;
  private IConnection? _connection;
  private IChannel? _channel;
  private uint _expected;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private HttpClient Client => _client!;

  public async ValueTask InitializeAsync()
  {
    _factory = await CoordinatorFactory.CreateAsync(infra, Ct);
    await infra.PrepareRunJobQueueAsync(_factory.VHost, Ct);
    _client = _factory.CreateClient();
    _connection = await infra.CreateRabbitConnectionAsync(_factory.VHost, Ct);
    _channel = await _connection.CreateChannelAsync(cancellationToken: Ct);
  }

  public async ValueTask DisposeAsync()
  {
    if (_channel is not null)
    {
      await _channel.DisposeAsync();
    }
    if (_connection is not null)
    {
      await _connection.DisposeAsync();
    }
    _client?.Dispose();
    if (_factory is not null)
    {
      await _factory.DisposeAsync();
    }
  }

  [Fact]
  public async Task WaitingJobs_AreTakenByPriority_AndInOrderWithinALevel()
  {
    Guid[] submitted =
    [
      await SubmitAsync("low"),
      await SubmitAsync(null),
      await SubmitAsync("normal"),
      await SubmitAsync("high"),
      await SubmitAsync("high"),
    ];

    List<(Guid JobId, int Priority)> taken = [];
    for (var i = 0; i < submitted.Length; i++)
    {
      var (message, priority) = await TakeAsync();
      taken.Add((message.GetProperty("jobId").GetGuid(), priority));
    }

    Assert.Equal([(submitted[3], 7), (submitted[4], 7), (submitted[1], 4), (submitted[2], 4), (submitted[0], 1)], taken);
    Assert.Equal("normal", (await GetAsync($"/api/jobs/{submitted[1]}")).GetProperty("priority").GetString());
  }

  [Fact]
  public async Task WhenAllSlotsAreBusy_TheHighJobCreatedLastStartsFirst()
  {
    var runner = new GatedRunner();
    using var worker = infra.BuildWorkerHost(runner, new Dictionary<string, string?>
    {
      ["RabbitMq:VHost"] = _factory!.VHost,
      ["Worker:Slots"] = "1",
    });
    await worker.StartAsync(Ct);
    try
    {
      await PostJobAsync("normal", "running");
      await runner.FirstStarted.WaitAsync(TimeSpan.FromSeconds(30), Ct);
      await SubmitAsync("low", "low");
      await SubmitAsync("normal", "normal");
      await SubmitAsync("high", "high");
      Assert.Equal(["running"], runner.Started);

      runner.Release();

      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      timeout.CancelAfter(TimeSpan.FromSeconds(30));
      while (runner.Started.Count < 4)
      {
        await Task.Delay(50, timeout.Token);
      }
      Assert.Equal(["running", "high", "normal", "low"], runner.Started);
    }
    finally
    {
      runner.Release();
      await worker.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task Retry_KeepsThePriority()
  {
    var jobId = await SubmitAsync("high");
    var (first, _) = await TakeAsync();
    Assert.Equal(1, first.GetProperty("attempt").GetInt32());

    var now = TimeProvider.System.GetUtcNow();
    await _factory!.Services.GetRequiredService<IBus>().Publish(
      new JobFinished(jobId, 1, "worker-1", JobResult.Failed, ExitCode: 1, Error: null, now), Ct);

    var (second, priority) = await TakeAsync();
    Assert.Equal((jobId, 2, 7), (second.GetProperty("jobId").GetGuid(), second.GetProperty("attempt").GetInt32(), priority));
  }

  [Fact]
  public async Task Run_GivesItsPriorityToTheTasksWithoutTheirOwn()
  {
    using var response = await Client.PostAsJsonAsync("/api/runs", new
    {
      priority = "high",
      tasks = new object[]
      {
        new { key = "cleanup", command = "true", timeoutSeconds = 60, priority = "low" },
        new { key = "build", command = "true", timeoutSeconds = 60 },
      },
    }, Ct);
    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    var run = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    Assert.Equal("high", run.GetProperty("priority").GetString());
    Assert.Equal("high", (await GetAsync($"/api/runs/{run.GetProperty("id").GetGuid()}")).GetProperty("priority").GetString());
    Assert.Equal(["high", "low"], await TaskPrioritiesAsync(run));
  }

  [Theory]
  [InlineData(null, "low")]
  [InlineData("high", "high")]
  public async Task TemplateRun_UsesThePriorityOfTheTemplate_UnlessItIsGivenAtTheStart(string? atTheStart, string expected)
  {
    using var created = await Client.PostAsJsonAsync("/api/templates", new
    {
      name = $"priority-{Guid.NewGuid():N}",
      definition = new { priority = "low", tasks = new[] { new { key = "build", command = "true", timeoutSeconds = 60 } } },
    }, Ct);
    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var template = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);

    using var started = await Client.PostAsJsonAsync($"/api/templates/{template.GetProperty("id").GetGuid()}/runs", new { priority = atTheStart }, Ct);
    Assert.Equal(HttpStatusCode.Created, started.StatusCode);
    var run = await started.Content.ReadFromJsonAsync<JsonElement>(Ct);

    Assert.Equal(expected, run.GetProperty("priority").GetString());
    Assert.Equal([expected], await TaskPrioritiesAsync(run));
  }

  [Fact]
  public async Task UnknownPriority_IsRejectedInEveryBody()
  {
    var task = new { key = "a", command = "true", timeoutSeconds = 60 };
    var urgentTask = new { key = "a", command = "true", timeoutSeconds = 60, priority = "urgent" };

    Assert.Equal(["Priority"], await ErrorsAsync("/api/jobs", new { command = "true", timeoutSeconds = 60, priority = "urgent" }));
    Assert.Equal(["Priority"], await ErrorsAsync("/api/runs", new { priority = "HIGH", tasks = new[] { task } }));
    Assert.Equal(["Tasks[0].Priority"], await ErrorsAsync("/api/runs", new { tasks = new[] { urgentTask } }));
    Assert.Equal(["Definition.Priority"], await ErrorsAsync("/api/templates", new { name = "p", definition = new { priority = "1", tasks = new[] { task } } }));
    Assert.Equal(["Job.Priority"], await ErrorsAsync("/api/triggers", new { cron = "0 0 1 1 *", job = new { command = "true", timeoutSeconds = 60, priority = "" } }));
  }

  private async Task<string[]> ErrorsAsync(string path, object body)
  {
    using var response = await Client.PostAsJsonAsync(path, body, Ct);
    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    return [.. problem.GetProperty("errors").EnumerateObject().Select(error => error.Name)];
  }

  private async Task<string[]> TaskPrioritiesAsync(JsonElement run)
  {
    List<string> priorities = [];
    foreach (var task in run.GetProperty("tasks").EnumerateArray())
    {
      priorities.Add((await GetAsync($"/api/jobs/{task.GetProperty("jobId").GetGuid()}")).GetProperty("priority").GetString()!);
    }
    return [.. priorities];
  }

  private async Task<Guid> SubmitAsync(string? priority, string command = "true")
  {
    var jobId = await PostJobAsync(priority, command);
    await WaitForMessageOfAsync(jobId);
    return jobId;
  }

  private async Task<Guid> PostJobAsync(string? priority, string command)
  {
    using var response = await Client.PostAsJsonAsync("/api/jobs", new
    {
      command,
      timeoutSeconds = 60,
      priority,
      retry = new { maxAttempts = 2, retryOn = RetryOnFailed, backoffSeconds = 0 },
    }, Ct);
    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
  }

  private async Task WaitForMessageOfAsync(Guid jobId)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(30));
    var before = _expected++;
    while ((await GetAsync($"/api/jobs/{jobId}")).GetProperty("status").GetString() != "queued"
      || await _channel!.MessageCountAsync(WorkerInfra.RunJobQueueName, timeout.Token) <= before)
    {
      await Task.Delay(50, timeout.Token);
    }
  }

  private async Task<(JsonElement Message, int Priority)> TakeAsync()
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(30));
    while (true)
    {
      if (await _channel!.BasicGetAsync(WorkerInfra.RunJobQueueName, autoAck: true, timeout.Token) is { } delivery)
      {
        using var envelope = JsonDocument.Parse(delivery.Body);
        return (envelope.RootElement.GetProperty("message").Clone(), delivery.BasicProperties.Priority);
      }
      await Task.Delay(50, timeout.Token);
    }
  }

  private Task<JsonElement> GetAsync(string path) => Client.GetFromJsonAsync<JsonElement>(path, Ct);

  private sealed class GatedRunner : IProcessRunner
  {
    private readonly TaskCompletionSource _firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConcurrentQueue<string> Started { get; } = new();

    public Task FirstStarted => _firstStarted.Task;

    public void Release() => _released.TrySetResult();

    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      Started.Enqueue(request.Command);
      _firstStarted.TrySetResult();
      await _released.Task.WaitAsync(ct);
      return new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null);
    }
  }
}
