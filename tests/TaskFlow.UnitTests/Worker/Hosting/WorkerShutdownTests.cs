using MassTransit;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Hosting;

namespace TaskFlow.UnitTests.Worker.Hosting;

public sealed class WorkerShutdownTests
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public void JobDeadline_fires_ShutdownJobWait_after_the_host_starts_stopping()
  {
    var time = new FakeTimeProvider();
    using var lifetime = new FakeHostApplicationLifetime();
    var options = new WorkerShutdownOptions { ShutdownJobWait = TimeSpan.FromSeconds(25) };
    using var signal = new WorkerShutdownSignal(lifetime, Options.Create(options), time);

    time.Advance(TimeSpan.FromHours(1));
    Assert.False(signal.JobDeadline.IsCancellationRequested);

    lifetime.StopApplication();
    time.Advance(TimeSpan.FromSeconds(25) - TimeSpan.FromMilliseconds(1));
    Assert.False(signal.JobDeadline.IsCancellationRequested);

    time.Advance(TimeSpan.FromMilliseconds(1));
    Assert.True(signal.JobDeadline.IsCancellationRequested);
  }

  [Fact]
  public void Default_timeouts_form_a_consistent_chain()
  {
    using var host = BuildHost([]);

    var hostOptions = host.Services.GetRequiredService<IOptions<HostOptions>>().Value;
    var busOptions = host.Services.GetRequiredService<IOptions<MassTransitHostOptions>>().Value;

    Assert.Equal(TimeSpan.FromSeconds(50), hostOptions.ShutdownTimeout);
    Assert.Equal(TimeSpan.FromSeconds(25 + 10 + 5 + 5), busOptions.StopTimeout);
    Assert.Null(busOptions.ConsumerStopTimeout);
    Assert.True(busOptions.StopTimeout < hostOptions.ShutdownTimeout);
  }

  [Theory]
  [InlineData("WorkerShutdown:ShutdownJobWait", "00:01:00")]
  [InlineData("WorkerShutdown:HostShutdownTimeout", "00:00:30")]
  [InlineData("ProcessRunner:KillGrace", "00:00:20")]
  public async Task Inconsistent_timeouts_prevent_the_worker_from_starting(string key, string value)
  {
    var ex = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
    {
      using var host = BuildHost(new() { [key] = value });
      await host.StartAsync(Ct);
      await host.StopAsync(Ct);
    });

    Assert.Contains("must be less than HostShutdownTimeout", ex.Message);
  }

  [Fact]
  public async Task ShutdownJobWait_out_of_range_prevents_the_worker_from_starting()
  {
    var ex = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
    {
      using var host = BuildHost(new() { ["WorkerShutdown:ShutdownJobWait"] = "00:00:00" });
      await host.StartAsync(Ct);
      await host.StopAsync(Ct);
    });

    Assert.Contains("WorkerShutdownOptions.ShutdownJobWait", ex.Message);
  }

  private static IHost BuildHost(Dictionary<string, string?> settings)
  {
    var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
    builder.Configuration.AddInMemoryCollection(settings);
    builder.Services.AddOptions<ProcessRunnerOptions>().BindConfiguration(ProcessRunnerOptions.SectionName);
    builder.Services.AddWorkerShutdown();
    return builder.Build();
  }
}
