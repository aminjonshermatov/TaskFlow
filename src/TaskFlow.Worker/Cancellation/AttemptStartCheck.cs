using MassTransit;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Protocol;

namespace TaskFlow.Worker.Cancellation;

internal interface IAttemptStartCheck
{
  Task<AttemptStartVerdict?> CheckAsync(Guid jobId, int attempt, CancellationToken ct);
}

internal sealed class SagaAttemptStartCheck(
  IRequestClient<AttemptStarting> client,
  WorkerIdentity worker,
  IOptions<JobCancellationOptions> options) : IAttemptStartCheck
{
  public async Task<AttemptStartVerdict?> CheckAsync(Guid jobId, int attempt, CancellationToken ct)
  {
    try
    {
      var response = await client.GetResponse<AttemptStartDecision>(
        new AttemptStarting(jobId, attempt, worker.Id), ct, options.Value.StartCheckTimeout);
      return response.Message.Verdict;
    }
    catch (RequestTimeoutException)
    {
      return null;
    }
  }
}
