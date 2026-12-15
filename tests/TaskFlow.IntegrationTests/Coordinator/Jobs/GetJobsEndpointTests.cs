using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.IntegrationTests.Fixtures;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class GetJobsEndpointTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task StatusFilter_ReturnsOnlyJobsInThatStatus()
  {
    var succeeded = await JobSeed.InsertAsync(
      coordinator.Factory.Services, [JobStatus.Succeeded, JobStatus.Succeeded], Ct);
    await JobSeed.InsertAsync(
      coordinator.Factory.Services, [JobStatus.Failed, JobStatus.Running], Ct);

    using var response = await Client.GetAsync($"/api/jobs?status={JobStatus.Succeeded}", Ct);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var page = await response.Content.ReadFromJsonAsync<JobPageHttpResponse>(Ct);
    Assert.NotNull(page);
    Assert.All(page.Items, job => Assert.Equal(JobStatus.Succeeded, job.Status));
    Assert.Equal(succeeded.OrderDescending(), page.Items.Select(job => job.Id));
    Assert.Null(page.NextAfter);
  }

  [Fact]
  public async Task JobCountDivisibleByLimit_LastFullPageHasNoNextCursor()
  {
    await JobSeed.InsertAsync(coordinator.Factory.Services, Enumerable.Repeat(JobStatus.Lost, 100), Ct);

    var first = await GetPageAsync($"/api/jobs?status={JobStatus.Lost}&limit=50");
    Assert.Equal(50, first.Items.Count);
    Assert.NotNull(first.NextAfter);

    var second = await GetPageAsync($"/api/jobs?status={JobStatus.Lost}&limit=50&after={first.NextAfter}");
    Assert.Equal(50, second.Items.Count);
    Assert.Null(second.NextAfter);
  }

  private async Task<JobPageHttpResponse> GetPageAsync(string url)
  {
    using var response = await Client.GetAsync(url, Ct);
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var page = await response.Content.ReadFromJsonAsync<JobPageHttpResponse>(Ct);
    Assert.NotNull(page);
    return page;
  }

  [Theory]
  [InlineData("status=bogus", "status")]
  [InlineData("limit=0", "limit")]
  [InlineData("limit=201", "limit")]
  public async Task InvalidQuery_Is400(string query, string errorKey)
  {
    using var response = await Client.GetAsync($"/api/jobs?{query}", Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.NotNull(problem);
    Assert.Contains(errorKey, problem.Errors.Keys);
  }

  [Fact]
  public async Task GetUnknownId_Is404()
  {
    using var response = await Client.GetAsync($"/api/jobs/{Guid.CreateVersion7()}", Ct);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }
}
