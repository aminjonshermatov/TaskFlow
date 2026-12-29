using System.Globalization;

using MassTransit;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence;

namespace TaskFlow.IntegrationTests.Fixtures;

public sealed class CoordinatorFactory(string postgresConnectionString, InfraFixture infra)
  : WebApplicationFactory<JobService>
{
  public string PostgresConnectionString { get; } = postgresConnectionString;

  public static async Task<CoordinatorFactory> CreateAsync(InfraFixture infra, CancellationToken ct)
  {
    var connectionString = await infra.CreateDatabaseAsync(ct);

    var options = new DbContextOptionsBuilder<TaskFlowDbContext>();
    TaskFlowDbContext.ConfigureOptions(options, connectionString);
    await using (var db = new TaskFlowDbContext(options.Options))
    {
      await db.Database.MigrateAsync(ct);
    }

    return new CoordinatorFactory(connectionString, infra);
  }

  public string VHost => InfraFixture.VHostOf(PostgresConnectionString);

  protected override void ConfigureWebHost(IWebHostBuilder builder)
  {
    var rabbit = infra.CreateRabbitMqOptions(VHost);
    builder.UseSetting("Postgres:ConnectionString", PostgresConnectionString);
    builder.UseSetting("RabbitMq:Host", rabbit.Host);
    builder.UseSetting("RabbitMq:VHost", rabbit.VHost);
    builder.UseSetting("RabbitMq:Port", rabbit.Port.ToString(CultureInfo.InvariantCulture));
    builder.UseSetting("RabbitMq:Username", rabbit.Username);
    builder.UseSetting("RabbitMq:Password", rabbit.Password);
    builder.UseSetting("RabbitMq:StreamPort", rabbit.StreamPort.ToString(CultureInfo.InvariantCulture));
    builder.UseSetting("RabbitMq:StreamAddressResolver", rabbit.StreamAddressResolver.ToString());
    builder.UseSetting("LogArchive:Enabled", "false");
    builder.UseSetting("Resources:CleanupEnabled", "false");
    builder.UseSetting("Triggers:Enabled", "false");
    foreach (var (key, value) in infra.StorageSettings())
    {
      builder.UseSetting(key, value);
    }
    builder.ConfigureTestServices(services =>
      services.AddOptions<MassTransitHostOptions>().Configure(options => options.WaitUntilStarted = true));
  }
}
