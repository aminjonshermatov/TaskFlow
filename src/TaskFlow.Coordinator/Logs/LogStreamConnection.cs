using System.Net;

using Microsoft.Extensions.Options;

using RabbitMQ.Stream.Client;

using TaskFlow.ServiceDefaults.Options;

namespace TaskFlow.Coordinator.Logs;

internal sealed partial class LogStreamConnection(
  IOptions<RabbitMqOptions> rabbitMqOptions,
  TimeProvider timeProvider,
  ILoggerFactory loggerFactory,
  ILogger<LogStreamConnection> logger) : IAsyncDisposable
{
  private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

  private readonly CancellationTokenSource _disposing = new();
  private readonly Lock _lock = new();
  private Task<StreamSystem>? _connecting;
  private bool _disposed;

  public Task<StreamSystem> GetSystemAsync(CancellationToken ct)
  {
    Task<StreamSystem> connecting;
    lock (_lock)
    {
      ObjectDisposedException.ThrowIf(_disposed, this);
      connecting = _connecting ??= ConnectWithRetryAsync(_disposing.Token);
    }
    return connecting.WaitAsync(ct);
  }

  public async ValueTask DisposeAsync()
  {
    Task<StreamSystem>? connecting;
    lock (_lock)
    {
      if (_disposed)
      {
        return;
      }
      _disposed = true;
      connecting = _connecting;
    }

    await _disposing.CancelAsync();

    if (connecting is { IsCompletedSuccessfully: true })
    {
      await connecting.Result.Close();
    }
    _disposing.Dispose();
  }

  private async Task<StreamSystem> ConnectWithRetryAsync(CancellationToken ct)
  {
    var options = rabbitMqOptions.Value;
    var endpoint = new DnsEndPoint(options.Host, options.StreamPort);
    while (true)
    {
      try
      {
        var config = new StreamSystemConfig
        {
          UserName = options.Username,
          Password = options.Password,
          VirtualHost = options.VHost,
          Endpoints = [endpoint],
          ClientProvidedName = $"taskflow-coordinator@{Environment.MachineName}",
        };
        if (options.StreamAddressResolver)
        {
          config.AddressResolver = new AddressResolver(endpoint);
        }

        var system = await StreamSystem.Create(config, loggerFactory.CreateLogger<StreamSystem>());
        LogConnected(endpoint.ToString());
        return system;
      }
      catch (Exception e) when (e is not OperationCanceledException)
      {
        LogConnectFailed(e, endpoint.ToString(), RetryDelay);
      }

      await Task.Delay(RetryDelay, timeProvider, ct);
    }
  }

  [LoggerMessage(1, LogLevel.Information, "Connected to RabbitMQ Stream at {Endpoint}.")]
  private partial void LogConnected(string endpoint);

  [LoggerMessage(2, LogLevel.Warning, "Cannot connect to RabbitMQ Stream at {Endpoint}; next try in {Delay}.")]
  private partial void LogConnectFailed(Exception exception, string endpoint, TimeSpan delay);
}
