using MassTransit;

using TaskFlow.Contracts.Jobs;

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
      configurator.AddConsumer<OpenTerminalConsumer, OpenTerminalConsumerDefinition>();
      configurator.AddConsumer<ReleaseSandboxConsumer, ReleaseSandboxConsumerDefinition>();
      configurator.AddConsumer<PauseAttemptConsumer, PauseAttemptConsumerDefinition>();
      configurator.AddConsumer<ResumeAttemptConsumer, ResumeAttemptConsumerDefinition>();
      configurator.AddRequestClient<AttemptStarting>();

      return configurator;
    }
  }
}
