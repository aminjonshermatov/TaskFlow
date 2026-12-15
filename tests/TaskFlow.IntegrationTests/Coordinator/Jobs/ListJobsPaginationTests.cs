using System.Net;
using System.Net.Http.Json;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.IntegrationTests.Fixtures;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class ListJobsPaginationTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task PagingThroughAllJobs_ReturnsEachExactlyOnceInDescendingOrder()
  {
    var seeded = await JobSeed.InsertAsync(
      coordinator.Factory.Services, Enumerable.Repeat(JobStatus.Scheduled, 120), Ct);

    var pageSizes = new List<int>();
    var all = new List<Guid>();
    Guid? after = null;
    do
    {
      var url = after is null ? "/api/jobs?limit=50" : $"/api/jobs?limit=50&after={after}";
      using var response = await coordinator.Client.GetAsync(url, Ct);
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
      var page = await response.Content.ReadFromJsonAsync<JobPageHttpResponse>(Ct);
      Assert.NotNull(page);

      pageSizes.Add(page.Items.Count);
      all.AddRange(page.Items.Select(job => job.Id));
      after = page.NextAfter;
    }
    while (after is not null);

    Assert.Equal([50, 50, 20], pageSizes);
    Assert.Equal(seeded.OrderDescending(), all);
  }
}
