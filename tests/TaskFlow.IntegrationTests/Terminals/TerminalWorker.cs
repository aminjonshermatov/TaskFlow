using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Execution.Terminals;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.IntegrationTests.Terminals;

internal sealed class TerminalWorker : IAsyncDisposable
{
  private readonly string _workRoot;
  private readonly CgroupTestRoot _cgroupRoot;

  private TerminalWorker(IHost host, string workRoot, CgroupTestRoot cgroupRoot)
  {
    Host = host;
    _workRoot = workRoot;
    _cgroupRoot = cgroupRoot;
  }

  public IHost Host { get; }

  public static async Task<TerminalWorker> StartAsync(
    InfraFixture infra, string vhost, IReadOnlyDictionary<string, string?> settings, CancellationToken ct)
  {
    CgroupEnvironment.SkipUnlessAvailable();
    SandboxEnvironment.SkipUnlessAvailable();
    await infra.PrepareRunJobQueueAsync(vhost, ct);
    var workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-terminals-{Guid.CreateVersion7():N}");
    var cgroupRoot = CgroupTestRoot.Create();
    var options = MsOptions.Create(new ProcessRunnerOptions { WorkRoot = workRoot, CgroupRoot = cgroupRoot.Path });
    var cgroups = new CgroupSubtree(options, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
    cgroups.EnsureLayout();
    cgroups.EnableControllers();
    var terminals = new AttemptTerminals(options, TimeProvider.System, NullLogger<AttemptTerminals>.Instance);
    var holds = TestHolds.Create(terminals);
    var pauses = TestPauses.Create();
    var runner = new ProcessRunner(
      options, cgroups, new NoResourceTransfers(), terminals, holds, pauses, TimeProvider.System, NullLogger<ProcessRunner>.Instance);
    var host = infra.BuildWorkerHost(
      runner,
      new Dictionary<string, string?>(settings) { ["RabbitMq:VHost"] = vhost },
      configureServices: services => services.AddSingleton(terminals).AddSingleton(holds).AddSingleton(pauses));
    await host.StartAsync(ct);
    return new TerminalWorker(host, workRoot, cgroupRoot);
  }

  public async ValueTask DisposeAsync()
  {
    await Host.StopAsync(CancellationToken.None);
    Host.Dispose();
    await _cgroupRoot.DisposeAsync();
    if (Directory.Exists(_workRoot))
    {
      Directory.Delete(_workRoot, recursive: true);
    }
  }
}
