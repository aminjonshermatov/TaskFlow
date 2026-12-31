using MassTransit;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Runs;
using TaskFlow.Contracts.Terminals;

namespace TaskFlow.ServiceDefaults.Messaging;

internal static class JobCorrelation
{
  public static void UseJobIdAsCorrelationId(this IBusFactoryConfigurator configurator)
  {
    var topology = configurator.SendTopology;
    topology.UseCorrelationId<JobDue>(m => m.JobId);
    topology.UseCorrelationId<RunJob>(m => m.JobId);
    topology.UseCorrelationId<JobStarted>(m => m.JobId);
    topology.UseCorrelationId<JobFinished>(m => m.JobId);
    topology.UseCorrelationId<AttemptLost>(m => m.JobId);
    topology.UseCorrelationId<AttemptOverdue>(m => m.JobId);
    topology.UseCorrelationId<AttemptStarting>(m => m.JobId);
    topology.UseCorrelationId<AttemptStartDecision>(m => m.JobId);
    topology.UseCorrelationId<CancelJobRequested>(m => m.JobId);
    topology.UseCorrelationId<CancelJob>(m => m.JobId);
    topology.UseCorrelationId<StopAttempt>(m => m.JobId);
    topology.UseCorrelationId<JobStatusChanged>(m => m.JobId);
    topology.UseCorrelationId<UnblockJob>(m => m.JobId);
    topology.UseCorrelationId<SkipJob>(m => m.JobId);
    topology.UseCorrelationId<RetryJob>(m => m.JobId);
    topology.UseCorrelationId<ResetJob>(m => m.JobId);
    topology.UseCorrelationId<OpenTerminal>(m => m.JobId);
    topology.UseCorrelationId<AttemptTerminalOpened>(m => m.JobId);
    topology.UseCorrelationId<PauseAttempt>(m => m.JobId);
    topology.UseCorrelationId<ResumeAttempt>(m => m.JobId);
    topology.UseCorrelationId<AttemptPauseChanged>(m => m.JobId);
    topology.UseCorrelationId<ReleaseSandbox>(m => m.JobId);
    topology.UseCorrelationId<AttemptSandboxReleased>(m => m.JobId);
    topology.UseCorrelationId<JobCompleted>(m => m.RunId);
    topology.UseCorrelationId<CancelRunRequested>(m => m.RunId);
    topology.UseCorrelationId<RetryRunTask>(m => m.RunId);
    topology.UseCorrelationId<RunStatusChanged>(m => m.RunId);
  }
}
