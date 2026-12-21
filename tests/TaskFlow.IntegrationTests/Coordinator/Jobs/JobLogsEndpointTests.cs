using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Logs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobLogsEndpointTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private async Task<Guid> SeedJobWithLogsAsync()
  {
    var jobId = Assert.Single(await JobSeed.InsertAsync(Factory.Services, [JobStatus.Succeeded], Ct));
    await using var scope = Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.JobLogBatches.AddRange(
      Row(jobId, 1, 0, Enumerable.Range(0, 64).Select(i => Line($"a{i}"))),
      Row(jobId, 1, 64, Enumerable.Range(64, 6).Select(i => Line($"a{i}", LogStream.Stderr))),
      Row(jobId, 1, 70, [], isLast: true),
      Row(jobId, 2, 0, Enumerable.Range(0, 3).Select(i => Line($"b{i}"))));
    await db.SaveChangesAsync(Ct);
    return jobId;
  }

  private async Task<JobLogPageHttpResponse> GetPageAsync(Guid jobId, string query)
  {
    using var response = await Client.GetAsync($"/api/jobs/{jobId}/logs{query}", Ct);
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var page = await response.Content.ReadFromJsonAsync<JobLogPageHttpResponse>(Ct);
    Assert.NotNull(page);
    return page;
  }

  [Fact]
  public async Task WithoutCursor_ReturnsTheNewestLinesInOrder_AcrossAttempts()
  {
    var jobId = await SeedJobWithLogsAsync();

    var page = await GetPageAsync(jobId, "?limit=5");

    Assert.Equal(
      [(1, 68L, "a68"), (1, 69L, "a69"), (2, 0L, "b0"), (2, 1L, "b1"), (2, 2L, "b2")],
      page.Lines.Select(l => (l.Attempt, l.Seq, l.Text)));
    Assert.Equal(["stderr", "stderr", "stdout", "stdout", "stdout"], page.Lines.Select(l => l.Stream));
    Assert.Equal(new JobLogCursorHttpResponse(1, 68), page.NextBefore);
  }

  [Fact]
  public async Task CursorInTheMiddleOfABatch_ReturnsTheLinesJustBeforeIt()
  {
    var jobId = await SeedJobWithLogsAsync();

    var page = await GetPageAsync(jobId, "?beforeAttempt=1&beforeSeq=66&limit=3");

    Assert.Equal(["a63", "a64", "a65"], page.Lines.Select(l => l.Text));
    Assert.Equal(new JobLogCursorHttpResponse(1, 63), page.NextBefore);
  }

  [Fact]
  public async Task FollowingNextBefore_WalksTheWholeHistoryOnce_AndEndsWithNull()
  {
    var jobId = await SeedJobWithLogsAsync();
    var lines = new List<JobLogLineHttpResponse>();

    var page = await GetPageAsync(jobId, "?limit=7");
    lines.InsertRange(0, page.Lines);
    while (page.NextBefore is { } next)
    {
      page = await GetPageAsync(jobId, $"?beforeAttempt={next.Attempt}&beforeSeq={next.Seq}&limit=7");
      lines.InsertRange(0, page.Lines);
    }

    Assert.Equal(73, lines.Count);
    Assert.Equal(
      [.. Enumerable.Range(0, 70).Select(i => $"a{i}"), "b0", "b1", "b2"],
      lines.Select(l => l.Text));
  }

  [Fact]
  public async Task JobWithoutArchivedLogs_ReturnsAnEmptyPage()
  {
    var jobId = Assert.Single(await JobSeed.InsertAsync(Factory.Services, [JobStatus.Running], Ct));

    var page = await GetPageAsync(jobId, "");

    Assert.Empty(page.Lines);
    Assert.Null(page.NextBefore);
  }

  [Fact]
  public async Task UnknownJob_Is404Problem()
  {
    using var response = await Client.GetAsync($"/api/jobs/{Guid.CreateVersion7()}/logs", Ct);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
  }

  [Theory]
  [InlineData("?limit=0", "limit")]
  [InlineData("?limit=1001", "limit")]
  [InlineData("?beforeAttempt=1", "beforeSeq")]
  [InlineData("?beforeSeq=5", "beforeAttempt")]
  [InlineData("?beforeAttempt=0&beforeSeq=5", "beforeAttempt")]
  [InlineData("?beforeAttempt=1&beforeSeq=-1", "beforeSeq")]
  public async Task InvalidQuery_Is400ValidationProblem(string query, string field)
  {
    var jobId = Assert.Single(await JobSeed.InsertAsync(Factory.Services, [JobStatus.Running], Ct));

    using var response = await Client.GetAsync($"/api/jobs/{jobId}/logs{query}", Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.NotNull(problem);
    Assert.Contains(field, problem.Errors.Keys);
  }

  private static LogLine Line(string text, LogStream stream = LogStream.Stdout) =>
    new(stream, DateTimeOffset.UnixEpoch, text);

  private static JobLogBatch Row(Guid jobId, int attempt, long firstSeq, IEnumerable<LogLine> lines, bool isLast = false)
  {
    IReadOnlyList<LogLine> list = [.. lines];
    return new JobLogBatch
    {
      JobId = jobId,
      Attempt = attempt,
      FirstSeq = firstSeq,
      LineCount = list.Count,
      IsLast = isLast,
      Lines = JsonSerializer.Serialize(list, LogsJsonContext.Default.IReadOnlyListLogLine),
      StreamOffset = attempt * 1000 + firstSeq,
      ArchivedAt = TimeProvider.System.GetUtcNow(),
    };
  }
}
