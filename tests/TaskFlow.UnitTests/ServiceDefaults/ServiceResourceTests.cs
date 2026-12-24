using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using OpenTelemetry;
using OpenTelemetry.Trace;

using TaskFlow.ServiceDefaults;

namespace TaskFlow.UnitTests.ServiceDefaults;

[Collection(nameof(CreatesTracerProvider))]
public sealed class ServiceResourceTests
{
  [Fact]
  public void Instance_id_is_the_host_name_so_telemetry_matches_worker_ids_and_logs()
  {
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ApplicationName = "TaskFlow.Test" });
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["RabbitMq:Host"] = "localhost" });
    builder.AddServiceDefaults();
    using var host = builder.Build();

    var resource = host.Services.GetRequiredService<TracerProvider>().GetResource();
    var attributes = resource.Attributes.ToDictionary(a => a.Key, a => a.Value);

    Assert.Equal("TaskFlow.Test", attributes["service.name"]);
    Assert.Equal(Environment.MachineName, attributes["service.instance.id"]);
  }
}
