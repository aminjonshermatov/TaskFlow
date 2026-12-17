using System.Collections.Concurrent;

using MassTransit;

using Microsoft.Extensions.Hosting;

using RabbitMQ.Client.Exceptions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Worker.Execution;

namespace TaskFlow.IntegrationTests.Worker;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RunJobConsumerRabbitMqTests(InfraFixture infra)
{
  private const int Attempt = 2;

  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task RedeliveredRunJob_IsReportedAsAttemptLost_AndNotExecuted()
  {
    var jobId = Guid.CreateVersion7();
    await infra.PrepareRunJobQueueAsync(Ct);
    await SendRunJobAsync(jobId);

    await using (var connection = await infra.CreateRabbitConnectionAsync(Ct))
    await using (var channel = await connection.CreateChannelAsync(cancellationToken: Ct))
    {
      var delivery = await channel.BasicGetAsync(WorkerInfra.RunJobQueueName, autoAck: false, Ct);
      Assert.NotNull(delivery);
      Assert.False(delivery.Redelivered);
      Assert.Equal(jobId, WorkerInfra.ReadJobId(delivery.Body));
      await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, Ct);
    }

    var runner = new CountingProcessRunner(fail: false);
    var events = new ObservedEvents();
    var observer = await StartObserverAsync(events);
    using var host = await StartWorkerAsync(runner);
    try
    {
      var lost = await events.WaitForAsync<AttemptLost>(e => e.JobId == jobId);

      Assert.Equal(new AttemptLost(jobId, Attempt, WorkerInfra.WorkerId), lost);
      Assert.Equal(0, runner.Calls);
      Assert.DoesNotContain(events.Of<JobStarted>(), e => e.JobId == jobId);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
      await observer.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task ConsumerException_MovesRunJobToErrorQueue_WithoutRunningTheCommandAgain()
  {
    var jobId = Guid.CreateVersion7();
    await infra.PrepareRunJobQueueAsync(Ct);

    var runner = new CountingProcessRunner(fail: true);
    using var host = await StartWorkerAsync(runner);
    try
    {
      await SendRunJobAsync(jobId);

      await WaitForRunJobInErrorQueueAsync(jobId);
      Assert.Equal(1, runner.Calls);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  private async Task WaitForRunJobInErrorQueueAsync(Guid jobId)
  {
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    cts.CancelAfter(WaitTimeout);

    await using var connection = await infra.CreateRabbitConnectionAsync(cts.Token);
    while (true)
    {
      await using var channel = await connection.CreateChannelAsync(cancellationToken: cts.Token);
      try
      {
        var delivery = await channel.BasicGetAsync(WorkerInfra.RunJobErrorQueueName, autoAck: true, cts.Token);
        if (delivery is not null)
        {
          if (WorkerInfra.ReadJobId(delivery.Body) == jobId)
          {
            return;
          }
          continue;
        }
      }
      catch (OperationInterruptedException ex) when (ex.ShutdownReason is { ReplyCode: 404 })
      {
      }

      await Task.Delay(TimeSpan.FromMilliseconds(100), cts.Token);
    }
  }

  private Task SendRunJobAsync(Guid jobId) =>
    infra.SendRunJobAsync(new RunJob(jobId, Attempt, "echo hello", TimeoutSeconds: 30), Ct);

  private async Task<IHost> StartWorkerAsync(CountingProcessRunner runner)
  {
    var host = infra.BuildWorkerHost(runner);
    await host.StartAsync(Ct);
    return host;
  }

  private async Task<IBusControl> StartObserverAsync(ObservedEvents events)
  {
    var observer = infra.CreateBus(cfg => cfg.ReceiveEndpoint($"run-job-consumer-tests-{Guid.CreateVersion7():N}", e =>
    {
      e.AutoDelete = true;
      e.Durable = false;
      e.Handler<AttemptLost>(ctx =>
      {
        events.Add(ctx.Message);
        return Task.CompletedTask;
      });
      e.Handler<JobStarted>(ctx =>
      {
        events.Add(ctx.Message);
        return Task.CompletedTask;
      });
    }));
    await observer.StartAsync(Ct);
    return observer;
  }

  private sealed class CountingProcessRunner(bool fail) : IProcessRunner
  {
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, IOutputSink output, CancellationToken ct, CancellationToken kill)
    {
      Interlocked.Increment(ref _calls);
      if (fail)
      {
        throw new InvalidOperationException("Simulated worker bug.");
      }
      return Task.FromResult(new ProcessRunResult(JobResult.Succeeded, ExitCode: 0, Error: null));
    }
  }

  private sealed class ObservedEvents
  {
    private readonly ConcurrentQueue<object> _messages = new();

    public void Add(object message) => _messages.Enqueue(message);

    public IEnumerable<T> Of<T>() => _messages.OfType<T>();

    public async Task<T> WaitForAsync<T>(Func<T, bool> predicate)
    {
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      cts.CancelAfter(WaitTimeout);
      while (true)
      {
        foreach (var message in Of<T>())
        {
          if (predicate(message))
          {
            return message;
          }
        }
        await Task.Delay(TimeSpan.FromMilliseconds(50), cts.Token);
      }
    }
  }
}
