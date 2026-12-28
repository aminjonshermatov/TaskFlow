using Amazon.Runtime;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Logs;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Storage;
using TaskFlow.ServiceDefaults.Options;

namespace TaskFlow.Migrator;

internal static class DatabaseAndMessagingInitializer
{
  public static async Task MakeDatabaseMigrationsAsync(
  TaskFlowDbContext dbContext,
  BackoffOptions backoffOptions,
  TimeProvider timeProvider,
  ILogger logger,
  CancellationToken ct)
  {
    await RetryAsync(
      async cancellationToken =>
      {
        if (!await dbContext.Database.CanConnectAsync(cancellationToken))
        {
          throw new DatabaseUnavailableException();
        }
        return true;
      },
      ex => ex is DatabaseUnavailableException,
      "DbConnection",
      backoffOptions,
      logger,
      timeProvider,
      ct
    );
    await dbContext.Database.MigrateAsync(ct);
    logger.MigratedSuccessfully();
  }

  public static async Task ConfigureRabbitMqAsync(
    RabbitMqOptions rabbitMqOptions,
    BackoffOptions backoffOptions,
    TimeProvider timeProvider,
    ILogger logger,
    CancellationToken ct)
  {
    var rabbitMqFactory = new ConnectionFactory
    {
      HostName = rabbitMqOptions.Host,
      VirtualHost = rabbitMqOptions.VHost,
      Port = rabbitMqOptions.Port,
      UserName = rabbitMqOptions.Username,
      Password = rabbitMqOptions.Password
    };

    await using var connection = await RetryAsync(
      rabbitMqFactory.CreateConnectionAsync,
      ex => ex is BrokerUnreachableException,
      "RabbitMQConnection",
      backoffOptions,
      logger,
      timeProvider,
      ct
    );

    await DeclareLogStreamAsync(connection, ct);
    await DeclareRunJobQueueAsync(connection, ct);
  }

  public static async Task CreateStorageBucketAsync(
    IObjectStorage storage,
    BackoffOptions backoffOptions,
    TimeProvider timeProvider,
    ILogger logger,
    CancellationToken ct)
  {
    await RetryAsync(
      async cancellationToken =>
      {
        await storage.EnsureBucketAsync(cancellationToken);
        return true;
      },
      IsTransientStorageError,
      "Storage",
      backoffOptions,
      logger,
      timeProvider,
      ct
    );
    logger.StorageBucketReady();
  }

  private static bool IsTransientStorageError(Exception exception) =>
    exception switch
    {
      HttpRequestException => true,
      AmazonServiceException { StatusCode: var status } => (int)status is 0 or >= 500,
      _ => false,
    };

  private static async Task DeclareLogStreamAsync(IConnection connection, CancellationToken ct)
  {
    try
    {
      await using var channel = await connection.CreateChannelAsync(null, ct);

      var arguments = new Dictionary<string, object?>
      {
        { "x-queue-type", "stream" },
        { "x-max-length-bytes", JobLogStream.MaxLengthBytes },
        { "x-max-age", JobLogStream.MaxAge.ToRabbitMqDuration() }
      };

      await channel.QueueDeclareAsync(
        queue: JobLogStream.StreamName,
        durable: true,
        exclusive: false,
        autoDelete: false,
        arguments: arguments,
        cancellationToken: ct
      );
    }
    catch (OperationInterruptedException operationInterruptedException)
      when (operationInterruptedException.ShutdownReason is { ReplyCode: 406 } reason)
    {
      throw new CannotDeclareTopologyException(
        $"Stream '{JobLogStream.StreamName}' already exists with different arguments. Change retention via a RabbitMQ policy or delete the stream. Broker: {reason.ReplyText}.",
        operationInterruptedException);
    }
  }

  private static async Task DeclareRunJobQueueAsync(IConnection connection, CancellationToken ct)
  {
    var name = KebabCaseEndpointNameFormatter.Instance.Message<RunJob>();
    try
    {
      await using var channel = await connection.CreateChannelAsync(null, ct);

      var arguments = new Dictionary<string, object?>
      {
        { "x-queue-type", "quorum" },
        { "x-consumer-timeout", (long)RunJobQueue.ConsumerTimeout.TotalMilliseconds }
      };

      await channel.ExchangeDeclareAsync(
        exchange: name,
        type: ExchangeType.Fanout,
        durable: true,
        autoDelete: false,
        arguments: null,
        cancellationToken: ct);
      await channel.QueueDeclareAsync(
        queue: name,
        durable: true,
        exclusive: false,
        autoDelete: false,
        arguments: arguments,
        cancellationToken: ct);
      await channel.QueueBindAsync(
        queue: name,
        exchange: name,
        routingKey: string.Empty,
        arguments: null,
        cancellationToken: ct);
    }
    catch (OperationInterruptedException operationInterruptedException)
      when (operationInterruptedException.ShutdownReason is { ReplyCode: 406 } reason)
    {
      throw new CannotDeclareTopologyException(
        $"Queue '{name}' already exists with different arguments. Delete it (it must be empty) and rerun the migrator. Broker: {reason.ReplyText}.",
        operationInterruptedException);
    }
  }

  private static async Task<T> RetryAsync<T>(
    Func<CancellationToken, Task<T>> operation,
    Func<Exception, bool> isTransient,
    string resourceName,
    BackoffOptions backoffOptions,
    ILogger logger,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    Exception? innerException = null;
    TimeSpan delay = TimeSpan.FromSeconds(backoffOptions.InitialDelayInSeconds);
    for (int retry = 1; retry <= backoffOptions.MaxRetry; ++retry, delay = delay.Multiply(backoffOptions.DelayMultiplier))
    {
      logger.ConnectingToResource(resourceName, retry, backoffOptions.MaxRetry);
      try
      {
        return await operation(ct);
      }
      catch (Exception ex) when (isTransient(ex))
      {
        innerException = ex;
      }

      if (retry < backoffOptions.MaxRetry)
      {
        logger.ConnectionToResourceFailed(resourceName, retry, backoffOptions.MaxRetry, delay);
        await Task.Delay(delay, timeProvider, ct);
      }
    }
    throw new TimeoutException($"Could not connect to {resourceName}", innerException);
  }
}
