using System.Globalization;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Persistence;

namespace TaskFlow.IntegrationTests.Fixtures;

public sealed class CoordinatorFactory(string postgresConnectionString, InfraFixture infra)
  : WebApplicationFactory<JobService>
{
  public static async Task<CoordinatorFactory> CreateAsync(InfraFixture infra, CancellationToken ct)
  {
    var factory = new CoordinatorFactory(await infra.CreateDatabaseAsync(ct), infra);

    await using var scope = factory.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database.MigrateAsync(ct);
    return factory;
  }

  protected override void ConfigureWebHost(IWebHostBuilder builder)
  {
    var rabbit = infra.CreateRabbitMqOptions();
    builder.UseSetting("Postgres:ConnectionString", postgresConnectionString);
    builder.UseSetting("RabbitMq:Host", rabbit.Host);
    builder.UseSetting("RabbitMq:Port", rabbit.Port.ToString(CultureInfo.InvariantCulture));
    builder.UseSetting("RabbitMq:Username", rabbit.Username);
    builder.UseSetting("RabbitMq:Password", rabbit.Password);
  }
}
