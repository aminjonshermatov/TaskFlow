using System.Net;
using System.Net.Http.Json;
using System.Text;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class CancelJobEndpointTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private Task<HttpResponseMessage> CancelAsync(Guid jobId) =>
    Client.PostAsync($"/api/jobs/{jobId}/cancel", content: null, Ct);

  private async Task<Guid> SeedAsync(string state) =>
    Assert.Single(await JobSeed.InsertAsync(Factory.Services, [state], Ct));

  private static async Task<ProblemDetails> ReadProblemAsync(HttpResponseMessage response)
  {
    Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
    Assert.NotNull(problem);
    return problem;
  }

  private async Task<JobState> ReadJobAsync(Guid jobId)
  {
    await using var scope = Factory.Services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Jobs
      .AsNoTracking()
      .Include(job => job.Attempts)
      .SingleAsync(job => job.CorrelationId == jobId, Ct);
  }

  private async Task<JobState> WaitForJobAsync(Guid jobId, Func<JobState, bool> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);

    while (true)
    {
      var job = await ReadJobAsync(jobId);
      if (condition(job))
      {
        return job;
      }
      await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
    }
  }

  [Fact]
  public async Task UnknownJob_Is404Problem()
  {
    using var response = await CancelAsync(Guid.CreateVersion7());

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    var problem = await ReadProblemAsync(response);
    Assert.Equal(StatusCodes.Status404NotFound, problem.Status);
  }

  [Theory]
  [InlineData(JobStatus.Succeeded)]
  [InlineData(JobStatus.Failed)]
  [InlineData(JobStatus.TimedOut)]
  [InlineData(JobStatus.Lost)]
  [InlineData(JobStatus.Canceled)]
  public async Task TerminalJob_Is409ProblemAndKeepsStatus(string state)
  {
    var jobId = await SeedAsync(state);

    using var response = await CancelAsync(jobId);

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    var problem = await ReadProblemAsync(response);
    Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
    Assert.Contains(state, problem.Detail);

    var job = await ReadJobAsync(jobId);
    Assert.Equal(state, job.CurrentState);
    Assert.Null(job.CancelRequestedAt);
  }

  [Theory]
  [InlineData(JobStatus.Scheduled)]
  [InlineData(JobStatus.Retrying)]
  public async Task PendingJob_Is202AndSagaCancelsIt(string state)
  {
    var jobId = await SeedAsync(state);

    using var response = await CancelAsync(jobId);

    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    Assert.Equal($"/api/jobs/{jobId}", response.Headers.Location?.AbsolutePath);
    Assert.Equal(0, response.Content.Headers.ContentLength);

    var job = await WaitForJobAsync(jobId, j => j.CurrentState == JobStatus.Canceled);
    Assert.Null(job.DueAt);
    Assert.NotNull(job.FinishedAt);
    Assert.Empty(job.Attempts);
  }

  [Theory]
  [InlineData(JobStatus.Queued)]
  [InlineData(JobStatus.Running)]
  public async Task ActiveJob_Is202AndSagaRecordsCancelRequest(string state)
  {
    var jobId = await SeedAsync(state);

    using var response = await CancelAsync(jobId);

    Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    Assert.Equal($"/api/jobs/{jobId}", response.Headers.Location?.AbsolutePath);

    var job = await WaitForJobAsync(jobId, j => j.CancelRequestedAt is not null);
    Assert.Equal(state, job.CurrentState);
    Assert.Null(job.FinishedAt);
  }

  [Fact]
  public async Task RepeatedCancelOfActiveJob_Is202Again()
  {
    var jobId = await SeedAsync(JobStatus.Running);

    using var first = await CancelAsync(jobId);
    await WaitForJobAsync(jobId, j => j.CancelRequestedAt is not null);
    using var second = await CancelAsync(jobId);

    Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
    Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
  }

  [Fact]
  public async Task SubmittedJobWaitingForStart_IsCanceledThroughSaga()
  {
    var startAt = DateTimeOffset.UtcNow.AddHours(1).ToString("O");
    using var submitted = await Client.PostAsync(
      "/api/jobs",
      new StringContent($$"""{"command":"echo hi","timeoutSeconds":10,"startAt":"{{startAt}}"}""", Encoding.UTF8, "application/json"),
      Ct);
    Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
    var jobId = (await submitted.Content.ReadFromJsonAsync<JobHttpResponse>(Ct))!.Id;

    using var canceled = await CancelAsync(jobId);
    Assert.Equal(HttpStatusCode.Accepted, canceled.StatusCode);

    await WaitForJobAsync(jobId, j => j.CurrentState == JobStatus.Canceled);
    var job = await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{jobId}", Ct);
    Assert.NotNull(job);
    Assert.Equal(JobStatus.Canceled, job.Status);
    Assert.Equal(0, job.CurrentAttempt);
    Assert.Null(job.DueAt);
    Assert.NotNull(job.FinishedAt);
    Assert.Empty(job.Attempts ?? []);

    using var again = await CancelAsync(jobId);
    Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
  }
}
