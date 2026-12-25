using MassTransit;

namespace TaskFlow.Worker.Consumers;

internal static class WorkerConsumerRegistration
{
  extension(IBusRegistrationConfigurator configurator)
  {
    public IBusRegistrationConfigurator AddWorkerConsumers()
    {
      configurator.AddConsumer<RunJobConsumer, RunJobConsumerDefinition>();
      configurator.AddConsumer<CancelJobConsumer, CancelJobConsumerDefinition>();
      configurator.AddConsumer<StopAttemptConsumer, StopAttemptConsumerDefinition>();

      return configurator;
    }
  }
}
