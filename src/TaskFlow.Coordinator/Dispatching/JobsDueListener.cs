using Microsoft.Extensions.Options;

using Npgsql;

using TaskFlow.Coordinator.Options;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Options;

namespace TaskFlow.Coordinator.Dispatching;

internal sealed partial class JobsDueListener(
  WakeSignal wakeSignal,
  IOptions<DispatcherOptions> dispatcherOptions,
  IOptions<PostgresOptions> postgresOptions,
  TimeProvider timeProvider,
  ILogger<JobsDueListener> logger) : BackgroundService
{
  private readonly DispatcherOptions _dispatcherOptions = dispatcherOptions.Value;

  protected override async Task ExecuteAsync(CancellationToken ct)
  {
    var connectionStringBuilder = new NpgsqlConnectionStringBuilder(postgresOptions.Value.ConnectionString)
    {
      TcpKeepAliveTime = 10,
      TcpKeepAliveInterval = 10,
      TcpKeepAlive = true,
      Pooling = false,
    };
    var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionStringBuilder.ConnectionString);
    NpgsqlTracing.Configure(dataSourceBuilder);
    await using var dataSource = dataSourceBuilder.Build();

    var delay = _dispatcherOptions.JobsDueListenerInitialDelay;
    while (!ct.IsCancellationRequested)
    {
      try
      {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        connection.Notification += (_, _) => wakeSignal.Set();
        await using (var cmd = new NpgsqlCommand($"""listen {PostgresConstants.JobsDueNotificationName}""", connection))
        {
          await cmd.ExecuteNonQueryAsync(ct);
        }

        LogListeningOnJobsDue();
        delay = _dispatcherOptions.JobsDueListenerInitialDelay;
        wakeSignal.Set();

        while (true)
        {
          await connection.WaitAsync(ct);
        }
      }
      catch (Exception ex) when (!ct.IsCancellationRequested)
      {
        LogConnectionLost(ex, delay);
        await Task.Delay(delay, timeProvider, ct);
        delay = TimeSpan.FromTicks(
          Math.Min(
            delay.Ticks * _dispatcherOptions.JobsDueListenerBackoffMultiplier,
            _dispatcherOptions.JobsDueListenerMaxDelay.Ticks
          ));
      }
    }
  }

  [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Listening on jobs_due")]
  internal partial void LogListeningOnJobsDue();

  [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Connection lost, will retry in: {Delay}")]
  internal partial void LogConnectionLost(Exception ex, TimeSpan delay);
}
