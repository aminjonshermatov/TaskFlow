using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Coordinator.Jobs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class ListJobsFilterTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static string UniqueTag() => $"t{Guid.NewGuid():N}"[..24];

  private sealed record Seed(
    string Command = "echo hi",
    string? Name = null,
    string[]? Tags = null,
    string Status = JobStatus.Succeeded,
    DateTimeOffset? CreatedAt = null);

  private async Task<List<Guid>> InsertAsync(params Seed[] seeds)
  {
    var now = TimeProvider.System.GetUtcNow();
    var jobs = seeds.Select((seed, i) =>
    {
      var createdAt = seed.CreatedAt ?? now.AddMilliseconds(i);
      return new JobState
      {
        CorrelationId = Guid.CreateVersion7(createdAt),
        CurrentState = seed.Status,
        Command = seed.Command,
        Name = seed.Name,
        Tags = seed.Tags ?? [],
        TimeoutSeconds = 10,
        StartAt = createdAt,
        CreatedAt = createdAt,
        UpdatedAt = createdAt,
      };
    }).ToList();

    await using var scope = coordinator.Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    db.Jobs.AddRange(jobs);
    await db.SaveChangesAsync(Ct);
    return [.. jobs.Select(job => job.CorrelationId)];
  }

  private async Task<JobPageHttpResponse> GetPageAsync(string query)
  {
    using var response = await Client.GetAsync($"/api/jobs?{query}", Ct);
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var page = await response.Content.ReadFromJsonAsync<JobPageHttpResponse>(Ct);
    Assert.NotNull(page);
    return page;
  }

  private async Task<List<Guid>> GetAllIdsAsync(string query, int limit = 200)
  {
    var ids = new List<Guid>();
    Guid? after = null;
    do
    {
      var page = await GetPageAsync(after is null ? $"{query}&limit={limit}" : $"{query}&limit={limit}&after={after}");
      ids.AddRange(page.Items.Select(job => job.Id));
      after = page.NextAfter;
    }
    while (after is not null);
    return ids;
  }

  [Fact]
  public async Task Tags_MatchJobsThatHaveEverySelectedTag()
  {
    var (a, b) = (UniqueTag(), UniqueTag());
    var ids = await InsertAsync(new Seed(Tags: [a]), new Seed(Tags: [a, b]), new Seed(Tags: [b, a, "other"]), new Seed(Tags: [b]));

    Assert.Equal([ids[2], ids[1], ids[0]], await GetAllIdsAsync($"tag={a}"));
    Assert.Equal([ids[2], ids[1]], await GetAllIdsAsync($"tag={a}&tag={b}"));
  }

  [Fact]
  public async Task Tags_IgnoreCaseOfTheFilter()
  {
    var tag = UniqueTag();
    var ids = await InsertAsync(new Seed(Tags: [tag]));

    Assert.Equal(ids, await GetAllIdsAsync($"tag={tag.ToUpperInvariant()}"));
  }

  [Fact]
  public async Task Search_IgnoresCaseOfCyrillicToo()
  {
    var marker = Guid.NewGuid().ToString("N");
    var ids = await InsertAsync(new Seed(Name: $"Ночной Бэкап {marker}"));

    Assert.Equal(ids, await GetAllIdsAsync($"q={Uri.EscapeDataString($"бэкап {marker}")}"));
  }

  [Fact]
  public async Task Search_MatchesNameOrCommandIgnoringCase()
  {
    var word = $"Needle{Guid.NewGuid():N}";
    var ids = await InsertAsync(
      new Seed(Command: $"echo {word.ToUpperInvariant()}"),
      new Seed(Command: "echo hi", Name: $"job {word.ToLowerInvariant()} name"),
      new Seed(Command: "echo hi", Name: "unrelated"));

    Assert.Equal([ids[1], ids[0]], await GetAllIdsAsync($"q={Uri.EscapeDataString(word)}"));
  }

  [Fact]
  public async Task Search_TreatsLikeWildcardsAsText()
  {
    var marker = Guid.NewGuid().ToString("N");
    var ids = await InsertAsync(
      new Seed(Command: $"echo 100%_{marker}"),
      new Seed(Command: $"echo 100ab{marker}"),
      new Seed(Command: $@"echo 100\x{marker}"));

    Assert.Equal([ids[0]], await GetAllIdsAsync($"q={Uri.EscapeDataString($"100%_{marker}")}"));
    Assert.Equal([ids[2]], await GetAllIdsAsync($"q={Uri.EscapeDataString($@"100\x{marker}")}"));
  }

  [Fact]
  public async Task Statuses_MatchAnyOfTheGivenStatuses()
  {
    var tag = UniqueTag();
    var ids = await InsertAsync(
      new Seed(Tags: [tag], Status: JobStatus.Failed),
      new Seed(Tags: [tag], Status: JobStatus.Running),
      new Seed(Tags: [tag], Status: JobStatus.Succeeded));

    Assert.Equal([ids[1], ids[0]], await GetAllIdsAsync($"tag={tag}&status={JobStatus.Failed}&status={JobStatus.Running}"));
  }

  [Fact]
  public async Task CreatedRange_IsInclusiveFromAndExclusiveTo()
  {
    var tag = UniqueTag();
    var start = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(Random.Shared.Next(1, 100_000_000) * 10L);
    var ids = await InsertAsync(
      new Seed(Tags: [tag], CreatedAt: start.AddTicks(-10)),
      new Seed(Tags: [tag], CreatedAt: start),
      new Seed(Tags: [tag], CreatedAt: start.AddMinutes(1).AddTicks(-10)),
      new Seed(Tags: [tag], CreatedAt: start.AddMinutes(1)));

    var from = Uri.EscapeDataString(start.ToString("O"));
    var to = Uri.EscapeDataString(start.AddMinutes(1).ToOffset(TimeSpan.FromHours(3)).ToString("O"));

    // Neighbours 1 µs apart share a millisecond, and inside one millisecond UUIDv7 order is random: compare as sets.
    Assert.Equivalent(new[] { ids[1], ids[2] }, await GetAllIdsAsync($"tag={tag}&createdFrom={from}&createdTo={to}"), strict: true);
    Assert.Equivalent(new[] { ids[1], ids[2], ids[3] }, await GetAllIdsAsync($"tag={tag}&createdFrom={from}"), strict: true);
    Assert.Equivalent(new[] { ids[0], ids[1], ids[2] }, await GetAllIdsAsync($"tag={tag}&createdTo={to}"), strict: true);
  }

  [Fact]
  public async Task Filters_CombineWithEachOtherAndWithTheCursor()
  {
    var tag = UniqueTag();
    var word = $"combo{Guid.NewGuid():N}";
    var seeds = Enumerable.Range(0, 7)
      .Select(i => new Seed(Command: i % 2 == 0 ? $"echo {word}" : "echo hi", Tags: [tag], Status: i < 5 ? JobStatus.Queued : JobStatus.Failed))
      .ToArray();
    var ids = await InsertAsync(seeds);

    Guid[] expected = [ids[4], ids[2], ids[0]];
    Assert.Equal(expected, await GetAllIdsAsync($"tag={tag}&q={word}&status={JobStatus.Queued}", limit: 1));
  }

  [Fact]
  public async Task Items_CarryMetadata()
  {
    var tag = UniqueTag();
    await InsertAsync(new Seed(Name: "named", Tags: [tag, "second"]));

    var job = Assert.Single((await GetPageAsync($"tag={tag}")).Items);
    Assert.Equal("named", job.Name);
    Assert.Equal([tag, "second"], job.Tags);
  }

  [Theory]
  [InlineData("tag=-bad", "tag")]
  [InlineData("tag=a&tag=b&tag=c&tag=d&tag=e&tag=f&tag=g&tag=h", "tag")]
  [InlineData("status=queued&status=bogus", "status")]
  [InlineData("createdFrom=2026-01-02T00:00:00Z&createdTo=2026-01-01T00:00:00Z", "createdFrom")]
  public async Task InvalidFilter_Is400(string query, string errorKey)
  {
    using var response = await Client.GetAsync($"/api/jobs?{query}", Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.NotNull(problem);
    Assert.Contains(errorKey, problem.Errors.Keys);
  }

  [Fact]
  public async Task TooLongSearch_Is400()
  {
    using var response = await Client.GetAsync($"/api/jobs?q={new string('a', 201)}", Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
  }

  [Fact]
  public async Task TagSuggestions_AreRecentTagsByFrequencyThenName()
  {
    var prefix = UniqueTag()[..12];
    var (common, rare, other) = ($"{prefix}-common", $"{prefix}-a-rare", $"{prefix}-b-rare");
    await InsertAsync(new Seed(Tags: [common, rare]), new Seed(Tags: [common, other]), new Seed(Tags: [common]));

    var suggestions = await Client.GetFromJsonAsync<List<JobTagHttpResponse>>($"/api/jobs/tags?q={prefix}", Ct);

    Assert.Equal([new(common, 3), new(rare, 1), new(other, 1)], suggestions);
  }

  [Fact]
  public async Task TagSuggestions_MatchAnywhereInTheTag_PrefixMatchesFirst()
  {
    var word = UniqueTag()[1..12];
    var (inside, starts) = ($"x-{word}", $"{word}-y");
    await InsertAsync(new Seed(Tags: [inside]), new Seed(Tags: [inside]), new Seed(Tags: [starts]));

    var suggestions = await Client.GetFromJsonAsync<List<JobTagHttpResponse>>($"/api/jobs/tags?q={word.ToUpperInvariant()}", Ct);

    Assert.Equal([new(starts, 1), new(inside, 2)], suggestions);
  }

  [Fact]
  public async Task TagSuggestions_RespectLimit()
  {
    var prefix = UniqueTag()[..12];
    await InsertAsync(new Seed(Tags: [$"{prefix}1", $"{prefix}2", $"{prefix}3"]));

    var suggestions = await Client.GetFromJsonAsync<List<JobTagHttpResponse>>($"/api/jobs/tags?q={prefix}&limit=2", Ct);

    Assert.NotNull(suggestions);
    Assert.Equal(2, suggestions.Count);
  }

  [Theory]
  [InlineData("q=with%20space", "q")]
  [InlineData("limit=0", "limit")]
  [InlineData("limit=101", "limit")]
  public async Task InvalidTagSuggestionQuery_Is400(string query, string errorKey)
  {
    using var response = await Client.GetAsync($"/api/jobs/tags?{query}", Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.NotNull(problem);
    Assert.Contains(errorKey, problem.Errors.Keys);
  }
}
