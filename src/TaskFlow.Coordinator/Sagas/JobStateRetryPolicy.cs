using MassTransit;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using TaskFlow.Persistence;

namespace TaskFlow.Coordinator.Sagas;

internal static class JobStateRetryPolicy
{
  public static void Configure(IRetryConfigurator retry)
  {
    retry.Handle<NpgsqlException>(e => e.IsTransient);
    retry.Handle<DbUpdateException>(e => e.InnerException is NpgsqlException { IsTransient: true });
    retry.Handle<DbUpdateException>(e => e.InnerException is PostgresException
    {
      SqlState: PostgresErrorCodes.UniqueViolation,
      ConstraintName: PostgresConstants.InboxStateUniqueConstraint
    });

    retry.Intervals(100, 500, 1000, 2000);
  }
}
