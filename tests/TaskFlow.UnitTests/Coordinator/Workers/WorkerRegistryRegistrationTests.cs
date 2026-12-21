using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using TaskFlow.Coordinator.Workers;

namespace TaskFlow.UnitTests.Coordinator.Workers;

public sealed class WorkerRegistryRegistrationTests
{
  [Fact]
  public void AddWorkerRegistry_CalledTwice_RegistersTheCleanupOnce()
  {
    var services = new ServiceCollection();

    services.AddWorkerRegistry();
    services.AddWorkerRegistry();

    Assert.Single(services, d => d.ServiceType == typeof(IHostedService));
    Assert.Single(services, d => d.ServiceType == typeof(WorkerStore));
  }

  [Fact]
  public void Defaults_AreValid()
  {
    var options = Resolve([]);

    Assert.Equal((TimeSpan.FromSeconds(15), TimeSpan.FromHours(1)), (options.AliveWindow, options.Retention));
  }

  [Fact]
  public void AliveWindow_ShorterThanThreeSeconds_IsRejected()
  {
    var error = Assert.Throws<OptionsValidationException>(() => Resolve(new() { ["Workers:AliveWindow"] = "00:00:02" }));

    Assert.Contains(error.Failures, f => f.StartsWith("AliveWindow:", StringComparison.Ordinal));
  }

  private static WorkersOptions Resolve(Dictionary<string, string?> settings)
  {
    var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    using var provider = new ServiceCollection()
      .AddSingleton<IConfiguration>(configuration)
      .AddWorkerRegistry()
      .BuildServiceProvider();
    return provider.GetRequiredService<IOptions<WorkersOptions>>().Value;
  }
}
