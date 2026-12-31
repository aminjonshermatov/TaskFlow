using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RabbitMQ.Stream.Client;
using RabbitMQ.Stream.Client.Reliable;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Logs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Logs;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.IntegrationTests.Worker;

[Collection(InfraCollectionDefinition.Name)]
public sealed class LogPumpRabbitMqTests(InfraFixture infra) : IAsyncLifetime
{
  private const int Attempt = 1;
  private const int LineCount = 1000;

  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(60);

  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-log-jobs-{Guid.CreateVersion7():N}");
  private CgroupTestRoot? _cgroupRoot;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public ValueTask InitializeAsync()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    SandboxEnvironment.SkipUnlessAvailable();
    _cgroupRoot = CgroupTestRoot.Create();
    return ValueTask.CompletedTask;
  }

  public async ValueTask DisposeAsync()
  {
    if (_cgroupRoot is not null)
    {
      await _cgroupRoot.DisposeAsync();
    }

    if (Directory.Exists(_workRoot))
    {
      Directory.Delete(_workRoot, recursive: true);
    }
  }

  [Fact]
  public async Task CommandOutput_IsReadFromTheStreamInOrder_EndingWithTheEndMarker()
  {
    var jobId = Guid.CreateVersion7();
    await infra.PrepareRunJobQueueAsync(Ct);

    using var host = infra.BuildWorkerHost(CreateRunner());
    await host.StartAsync(Ct);
    try
    {
      await WaitForLogStreamAsync(host.Services.GetRequiredService<StreamLogBatchPublisher>());
      await infra.SendRunJobAsync(
        new RunJob(jobId, Attempt, $"for i in $(seq {LineCount}); do echo $i; done", TimeoutSeconds: 60), Ct);

      var batches = await ReadUntilEndMarkerAsync(jobId);

      Assert.All(batches, b => Assert.Equal((jobId, Attempt), (b.JobId, b.Attempt)));
      Assert.True(batches[^1].IsLast);
      Assert.Single(batches, b => b.IsLast);
      Assert.Equal(
        Enumerable.Range(1, LineCount).Select(i => i.ToString(CultureInfo.InvariantCulture)),
        batches.SelectMany(b => b.Lines).Select(l => l.Text));
      Assert.All(batches.SelectMany(b => b.Lines), l => Assert.Equal(LogStream.Stdout, l.Stream));

      long expectedSeq = 0;
      foreach (var batch in batches)
      {
        Assert.Equal(expectedSeq, batch.FirstSeq);
        expectedSeq += batch.Lines.Count;
      }
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  private static async Task WaitForLogStreamAsync(StreamLogBatchPublisher publisher)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);
    while (!publisher.IsConnected)
    {
      await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
    }
  }

  private async Task<List<LogBatch>> ReadUntilEndMarkerAsync(Guid jobId)
  {
    var rabbit = infra.CreateRabbitMqOptions();
    var endpoint = new DnsEndPoint(rabbit.Host, rabbit.StreamPort);
    await using var system = await StreamSystem.Create(new StreamSystemConfig
    {
      UserName = rabbit.Username,
      Password = rabbit.Password,
      Endpoints = [endpoint],
      AddressResolver = new AddressResolver(endpoint),
    }, NullLogger<StreamSystem>.Instance);

    var batches = new ConcurrentQueue<LogBatch>();
    var endMarker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var jobIdValue = jobId.ToString();
    var consumer = await Consumer.Create(new ConsumerConfig(system, JobLogStream.StreamName)
    {
      OffsetSpec = new OffsetTypeFirst(),
      Filter = new ConsumerFilter
      {
        Values = [jobIdValue],
        MatchUnfiltered = false,
        PostFilter = message => (string)message.ApplicationProperties[JobLogStream.JobIdProperty] == jobIdValue,
      },
      MessageHandler = (_, _, _, message) =>
      {
        var batch = JsonSerializer.Deserialize(message.Data.Contents.ToArray(), LogsJsonContext.Default.LogBatch);
        if (batch is not null && batch.JobId == jobId)
        {
          batches.Enqueue(batch);
          if (batch.IsLast)
          {
            endMarker.TrySetResult();
          }
        }
        return Task.CompletedTask;
      },
    }, NullLogger<Consumer>.Instance);
    try
    {
      await endMarker.Task.WaitAsync(WaitTimeout, Ct);
      return [.. batches];
    }
    finally
    {
      await consumer.Close();
    }
  }

  private ProcessRunner CreateRunner()
  {
    var options = MsOptions.Create(new ProcessRunnerOptions { WorkRoot = _workRoot, CgroupRoot = _cgroupRoot!.Path });
    var cgroups = new CgroupSubtree(options, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
    cgroups.EnsureLayout();
    cgroups.EnableControllers();
    var terminals = new AttemptTerminals(options, TimeProvider.System, NullLogger<AttemptTerminals>.Instance);
    return new ProcessRunner(options, cgroups, new NoResourceTransfers(), terminals, TestHolds.Create(terminals), TestPauses.Create(), TimeProvider.System, NullLogger<ProcessRunner>.Instance);
  }
}
