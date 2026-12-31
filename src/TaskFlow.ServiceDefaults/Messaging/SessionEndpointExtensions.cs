using System.Diagnostics;

using MassTransit;

namespace TaskFlow.ServiceDefaults.Messaging;

public static class SessionEndpointExtensions
{
  extension(IReceiveEndpointConnector connector)
  {
    public async Task<HostReceiveEndpointHandle> ConnectSessionEndpointAsync(
      string queueName, Action<IReceiveEndpointConfigurator> addHandlers, CancellationToken ct)
    {
      Activity.Current = null;
      var handle = connector.ConnectReceiveEndpoint(queueName, (_, endpoint) =>
      {
        endpoint.ConfigureConsumeTopology = false;
        endpoint.PrefetchCount = 1;
        endpoint.ConcurrentMessageLimit = 1;
        endpoint.DiscardFaultedMessages();
        endpoint.DiscardSkippedMessages();
        if (endpoint is IRabbitMqReceiveEndpointConfigurator rabbit)
        {
          rabbit.Durable = false;
          rabbit.AutoDelete = true;
          rabbit.Exclusive = true;
        }
        addHandlers(endpoint);
      });
      try
      {
        await handle.Ready.WaitAsync(ct);
        return handle;
      }
      catch
      {
        await handle.StopAsync(CancellationToken.None);
        throw;
      }
    }
  }
}
