using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class RetryJobEndpointTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private Task<HttpResponseMessage> RetryAsync(Guid jobId, object body) =>
    Client.PostAsJsonAsync($"/api/jobs/{jobId}/retry", body, Ct);

  private async Task<Guid> SeedAsync(string state, int attempt = 1, Func<TaskFlowDbContext, Task<Guid?>>? run = null)
  {
    var now = TimeProvider.System.GetUtcNow();
    var jobId = Guid.CreateVersion7();
    await using var scope = Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    var job = new JobState
    {
      CorrelationId = jobId,
      CurrentState = state,
      Command = "exit 1",
      TimeoutSeconds = 10,
      MaxAttempts = 1,
      AttemptLimit = 1,
      CurrentAttempt = attempt,
      StartAt = now,
      CreatedAt = now,
      UpdatedAt = now,
      FinishedAt = JobStatus.Terminal.Contains(state) ? now : null,
      RunId = run is null ? null : await run(db),
      TaskKey = run is null ? null : "test",
    };
    for (var n = 1; n <= attempt; n++)
    {
      job.Attempts.Add(new JobAttempt { JobId = jobId, Attempt = n, Result = JobResult.Failed });
    }
    db.Jobs.Add(job);
    await db.SaveChangesAsync(Ct);
    return jobId;
  }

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
    using var response = await RetryAsync(Guid.CreateVersion7(), new { attempt = 1 });

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Fact]
  public async Task MissingAttemptOrUnknownDownstream_Is400()
  {
    var jobId = await SeedAsync(JobStatus.Failed);

    using var noAttempt = await RetryAsync(jobId, new { });
    using var badDownstream = await RetryAsync(jobId, new { attempt = 1, downstream = "everything" });

    Assert.Equal(HttpStatusCode.BadRequest, noAttempt.StatusCode);
    Assert.Equal(HttpStatusCode.BadRequest, badDownstream.StatusCode);
    Assert.Equal(JobStatus.Failed, (await ReadJobAsync(jobId)).CurrentState);
  }

  [Theory]
  [InlineData(JobStatus.Succeeded)]
  [InlineData(JobStatus.Canceled)]
  [InlineData(JobStatus.Running)]
  public async Task NotRetryableJob_Is409AndKeepsStatus(string state)
  {
    var jobId = await SeedAsync(state);

    using var response = await RetryAsync(jobId, new { attempt = 1 });

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    Assert.Contains(state, (await ReadProblemAsync(response)).Detail);
    Assert.Equal(state, (await ReadJobAsync(jobId)).CurrentState);
  }

  [Fact]
  public async Task StaleAttempt_Is409()
  {
    var jobId = await SeedAsync(JobStatus.Failed, attempt: 2);

    using var response = await RetryAsync(jobId, new { attempt = 1 });

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    Assert.Equal(StatusCodes.Status409Conflict, (await ReadProblemAsync(response)).Status);
  }

  [Fact]
  public async Task TaskOfCanceledRun_Is409()
  {
    var jobId = await SeedAsync(JobStatus.Failed, run: async db =>
    {
      var now = TimeProvider.System.GetUtcNow();
      var run = new RunState
      {
        CorrelationId = Guid.CreateVersion7(),
        CurrentState = "canceled",
        CancelRequestedAt = now,
        CreatedAt = now,
        FinishedAt = now,
        UpdatedAt = now,
      };
      db.Set<RunState>().Add(run);
      await db.SaveChangesAsync(Ct);
      return run.CorrelationId;
    });

    using var response = await RetryAsync(jobId, new { attempt = 1 });

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    Assert.Equal(JobStatus.Failed, (await ReadJobAsync(jobId)).CurrentState);
  }

  [Fact]
  public async Task TaskWhoseResultTheRunHasNotRecordedYet_Is409()
  {
    var jobId = await SeedAsync(JobStatus.Failed, run: async db =>
    {
      var now = TimeProvider.System.GetUtcNow();
      var run = new RunState { CorrelationId = Guid.CreateVersion7(), CurrentState = "running", CreatedAt = now, UpdatedAt = now };
      db.Set<RunState>().Add(run);
      await db.SaveChangesAsync(Ct);
      return run.CorrelationId;
    });
    await using (var scope = Factory.Services.CreateAsyncScope())
    {
      var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
      var runId = (await db.Jobs.AsNoTracking().SingleAsync(job => job.CorrelationId == jobId, Ct)).RunId!.Value;
      db.Set<RunTask>().Add(new RunTask { RunId = runId, JobId = jobId, TaskKey = "test", Status = null, Released = true });
      await db.SaveChangesAsync(Ct);
    }

    using var response = await RetryAsync(jobId, new { attempt = 1 });

    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    Assert.Equal(JobStatus.Failed, (await ReadJobAsync(jobId)).CurrentState);
  }

  [Fact]
  public async Task BothFieldsInvalid_ReportsBoth()
  {
    var jobId = await SeedAsync(JobStatus.Failed);

    using var response = await RetryAsync(jobId, new { attempt = 0, downstream = "everything" });

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.Equal(["Attempt", "Downstream"], problem!.Errors.Keys.Order(StringComparer.Ordinal));
  }

  [Theory]
  [InlineData(JobStatus.Failed)]
  [InlineData(JobStatus.TimedOut)]
  [InlineData(JobStatus.OutOfMemory)]
  [InlineData(JobStatus.Lost)]
  public async Task FailedJob_Is202AndGetsExactlyOneMoreAttempt_SecondRequestIs409(string state)
  {
    var jobId = await SeedAsync(state);

    using var first = await RetryAsync(jobId, new { attempt = 1 });

    Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
    Assert.Equal($"/api/jobs/{jobId}", first.Headers.Location?.AbsolutePath);
    var job = await WaitForJobAsync(jobId, j => j.Attempts.Count == 2);
    Assert.Equal((2, 1, 2), (job.CurrentAttempt, job.Reopens, job.AttemptLimit));
    Assert.Null(job.FinishedAt);

    using var second = await RetryAsync(jobId, new { attempt = 1 });
    Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
  }
}
