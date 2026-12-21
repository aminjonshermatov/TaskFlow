using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Coordinator.Logs;
using TaskFlow.ServiceDefaults.Options;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Coordinator.Logs;

public sealed class LogArchiveRegistrationTests
{
  [Fact]
  public void AddLogArchive_CalledTwice_RegistersTheBackgroundServicesOnce()
  {
    var services = new ServiceCollection();

    services.AddLogArchive();
    services.AddLogArchive();

    Assert.Equal(2, services.Count(d => d.ServiceType == typeof(IHostedService)));
    Assert.Single(services, d => d.ServiceType == typeof(LogArchiveStore));
  }

  [Fact]
  public void AddLogArchive_AfterLogStreaming_StillRegistersTheArchiver()
  {
    var services = new ServiceCollection();

    services.AddJobLogStreaming();
    services.AddLogArchive();

    Assert.Equal(2, services.Count(d => d.ServiceType == typeof(IHostedService)));
  }

  [Fact]
  public async Task StreamConnection_AfterDispose_ThrowsObjectDisposed()
  {
    var connection = new LogStreamConnection(
      MsOptions.Create(new RabbitMqOptions { Host = "localhost", Username = "u", Password = "p" }),
      TimeProvider.System,
      NullLoggerFactory.Instance,
      NullLogger<LogStreamConnection>.Instance);

    await connection.DisposeAsync();
    await connection.DisposeAsync();

    await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.GetSystemAsync(CancellationToken.None));
  }
}
