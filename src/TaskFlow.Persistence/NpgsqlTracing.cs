using System.Diagnostics;

using Npgsql;

namespace TaskFlow.Persistence;

public static class NpgsqlTracing
{
  public static void Configure(NpgsqlDataSourceBuilder dataSource) =>
    dataSource.ConfigureTracing(tracing => tracing
      .EnablePhysicalOpenTracing(false)
      .ConfigureCommandFilter(_ => Activity.Current is not null)
      .ConfigureBatchFilter(_ => Activity.Current is not null));
}
