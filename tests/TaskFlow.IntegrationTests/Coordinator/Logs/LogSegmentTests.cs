using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Logs;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Logs;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.Persistence.Storage;

namespace TaskFlow.IntegrationTests.Coordinator.Logs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class LogSegmentTests(CoordinatorFixture coordinator, InfraFixture infra) : IClassFixture<CoordinatorFixture>
{
  private static readonly DateTimeOffset Now = TimeProvider.System.GetUtcNow();
  private static readonly DateTimeOffset Old = Now.AddDays(-8);
  private static readonly DateTimeOffset Cutoff = Now.AddDays(-7);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private IServiceProvider Services => coordinator.Factory.Services;

  private LogArchiveCleanup Cleanup => Services.GetRequiredService<LogArchiveCleanup>();

  private IObjectStorage Storage => Services.GetRequiredService<IObjectStorage>();

  [Fact]
  public async Task History_IsTheSameAfterTheMove_ForAnyPageSize()
  {
    var jobId = await SeedJobAsync(Services);
    await AddAsync(Services, [.. Attempt(jobId, 1, 2500, Old), .. Attempt(jobId, 2, 130, Old), .. Attempt(jobId, 3, 90, Now)]);
    var before = await WalkAsync(coordinator.Client, jobId, 1000);
    Assert.Equal(2720, before.Count);

    await Cleanup.CleanupOnceAsync(Ct);

    Assert.Equal([3], (await BatchesAsync(jobId)).Select(b => b.Attempt).Distinct());
    var segments = await SegmentsAsync(jobId);
    Assert.Equal([(1, 0L, 2500L, true), (2, 0L, 130L, true)], segments.Select(s => (s.Attempt, s.FirstSeq, s.EndSeq, s.IsLast)));
    foreach (var limit in (int[])[1000, 200, 77])
    {
      Assert.Equal(before, await WalkAsync(coordinator.Client, jobId, limit));
    }
  }

  [Fact]
  public async Task AttemptWithAFreshBatch_IsNotMoved()
  {
    var jobId = await SeedJobAsync(Services);
    await AddAsync(Services, [Row(jobId, 1, 0, 10, Old), Row(jobId, 1, 10, 10, Now)]);

    await Cleanup.CleanupOnceAsync(Ct);

    Assert.Equal(2, (await BatchesAsync(jobId)).Count);
    Assert.Empty(await SegmentsAsync(jobId));
  }

  [Fact]
  public async Task CrashAfterTheUpload_LosesNothing_AndTheNextPassFinishesTheMove()
  {
    var jobId = await SeedJobAsync(Services);
    await AddAsync(Services, Attempt(jobId, 1, 300, Old));
    var before = await WalkAsync(coordinator.Client, jobId, 100);
    var crashing = new HookedStorage(Storage, afterPut: () => throw new InvalidOperationException("crash"));

    await using (var scope = Services.CreateAsyncScope())
    {
      await Assert.ThrowsAsync<InvalidOperationException>(() =>
        new LogSegmentStore(DbOf(scope), crashing).MoveAsync(new LogAttempt(jobId, 1), Cutoff, Ct));
    }

    Assert.Equal(6, (await BatchesAsync(jobId)).Count);
    Assert.Empty(await SegmentsAsync(jobId));
    Assert.Equal(before, await WalkAsync(coordinator.Client, jobId, 100));

    await Cleanup.CleanupOnceAsync(Ct);

    Assert.Empty(await BatchesAsync(jobId));
    Assert.Single(await SegmentsAsync(jobId));
    Assert.Equal(before, await WalkAsync(coordinator.Client, jobId, 100));
  }

  [Fact]
  public async Task TwoCoordinators_MoveAnAttemptOnce()
  {
    var jobId = await SeedJobAsync(Services);
    await AddAsync(Services, Attempt(jobId, 1, 100, Old));
    var uploaded = new TaskCompletionSource();
    var release = new TaskCompletionSource();
    var slow = new HookedStorage(Storage, afterPut: () =>
    {
      uploaded.SetResult();
      return release.Task;
    });
    await using var first = Services.CreateAsyncScope();
    await using var second = Services.CreateAsyncScope();

    var moving = new LogSegmentStore(DbOf(first), slow).MoveAsync(new LogAttempt(jobId, 1), Cutoff, Ct);
    await uploaded.Task.WaitAsync(Ct);
    var other = new LogSegmentStore(DbOf(second), Storage);
    var whileMoving = await other.MoveAsync(new LogAttempt(jobId, 1), Cutoff, Ct);
    release.SetResult();

    Assert.True(await moving);
    Assert.False(whileMoving);
    Assert.False(await other.MoveAsync(new LogAttempt(jobId, 1), Cutoff, Ct));
    Assert.Single(await SegmentsAsync(jobId));
  }

  [Fact]
  public async Task RepeatedBatches_AreNotShownTwice_AndLateOnesAreMovedToo()
  {
    var jobId = await SeedJobAsync(Services);
    await AddAsync(Services, [Row(jobId, 1, 0, 50, Old), Row(jobId, 1, 50, 50, Old)]);
    await Cleanup.CleanupOnceAsync(Ct);

    await AddAsync(Services, [Row(jobId, 1, 50, 50, Old), Row(jobId, 1, 100, 20, Old), Row(jobId, 1, 120, 0, Old, isLast: true)]);
    var expected = Enumerable.Range(0, 120).Select(i => (long)i).ToList();
    Assert.Equal(expected, (await WalkAsync(coordinator.Client, jobId, 30)).Select(line => line.Seq));

    await Cleanup.CleanupOnceAsync(Ct);

    Assert.Empty(await BatchesAsync(jobId));
    Assert.Equal([(0L, 100L), (100L, 120L)], (await SegmentsAsync(jobId)).Select(s => (s.FirstSeq, s.EndSeq)));
    Assert.Equal(expected, (await WalkAsync(coordinator.Client, jobId, 30)).Select(line => line.Seq));
  }

  [Fact]
  public async Task AttemptWithoutOutput_KeepsItsEndMarker_WithoutAnObject()
  {
    var jobId = await SeedJobAsync(Services);
    await AddAsync(Services, [Row(jobId, 1, 0, 0, Old, isLast: true)]);

    await Cleanup.CleanupOnceAsync(Ct);

    var segment = Assert.Single(await SegmentsAsync(jobId));
    Assert.Equal(0, segment.Size);
    Assert.Null(await Storage.GetInfoAsync(LogSegments.KeyOf(segment), Ct));
    await using var scope = Services.CreateAsyncScope();
    var tail = await scope.ServiceProvider.GetRequiredService<LogArchiveStore>().ReadTailAsync(jobId, 1, Ct);
    Assert.Equal(new ArchiveTail(segment.StreamOffset, CurrentAttemptFinished: true), tail);
  }

  [Fact]
  public async Task ExpiredSegment_IsDeletedWithItsObject()
  {
    var jobId = await SeedJobAsync(Services);
    await AddAsync(Services, Attempt(jobId, 1, 100, Old));
    await Cleanup.CleanupOnceAsync(Ct);
    var segment = Assert.Single(await SegmentsAsync(jobId));
    Assert.NotNull(await Storage.GetInfoAsync(LogSegments.KeyOf(segment), Ct));
    await using (var scope = Services.CreateAsyncScope())
    {
      await DbOf(scope).JobLogSegments.Where(s => s.JobId == jobId)
        .ExecuteUpdateAsync(set => set.SetProperty(s => s.ArchivedAt, Now.AddDays(-31)), Ct);
    }

    await Cleanup.CleanupOnceAsync(Ct);

    Assert.Empty(await SegmentsAsync(jobId));
    Assert.Null(await Storage.GetInfoAsync(LogSegments.KeyOf(segment), Ct));
    Assert.Empty(await WalkAsync(coordinator.Client, jobId, 100));
  }

  [Fact]
  public async Task LostObject_HidesOnlyItsOwnLines()
  {
    var jobId = await SeedJobAsync(Services);
    await AddAsync(Services, [.. Attempt(jobId, 1, 10, Old), .. Attempt(jobId, 2, 10, Old), .. Attempt(jobId, 3, 10, Now)]);
    await Cleanup.CleanupOnceAsync(Ct);
    await Storage.DeleteAsync(LogSegments.KeyOf((await SegmentsAsync(jobId)).Single(s => s.Attempt == 2)), Ct);

    var lines = await WalkAsync(coordinator.Client, jobId, 100);

    Assert.Equal([1, 3], lines.Select(line => line.Attempt).Distinct());
  }

  [Fact]
  public async Task UnavailableStorage_LeavesLogsInPostgres_AndFreshOnesReadable()
  {
    await using var factory = await CoordinatorFactory.CreateAsync(infra, Ct);
    await using var offline = factory.WithWebHostBuilder(builder => builder.UseSetting("Storage:Endpoint", "http://127.0.0.1:9"));
    using var client = offline.CreateClient();
    var moved = await SeedJobAsync(offline.Services);
    var stuck = await SeedJobAsync(offline.Services);
    await AddAsync(offline.Services, Attempt(moved, 1, 50, Old));
    await using (var scope = offline.Services.CreateAsyncScope())
    {
      Assert.True(await new LogSegmentStore(DbOf(scope), Storage).MoveAsync(new LogAttempt(moved, 1), Cutoff, Ct));
    }
    await AddAsync(offline.Services, [.. Attempt(moved, 2, 50, Now), .. Attempt(stuck, 1, 50, Old)]);

    var result = await offline.Services.GetRequiredService<LogArchiveCleanup>().CleanupOnceAsync(Ct);

    Assert.Equal(new LogCleanupResult(0, 0, 0), result);
    Assert.Equal(50, (await WalkAsync(client, stuck, 1000)).Count);
    var fresh = await PageAsync(client, moved, "?limit=100");
    Assert.Equal(50, fresh.Lines.Count);
    Assert.Equal(new JobLogCursorHttpResponse(2, 0), fresh.NextBefore);
    using var older = await client.GetAsync($"/api/jobs/{moved}/logs?beforeAttempt=2&beforeSeq=0", Ct);
    Assert.Equal(HttpStatusCode.ServiceUnavailable, older.StatusCode);
    Assert.Equal("application/problem+json", older.Content.Headers.ContentType?.MediaType);
  }

  private static TaskFlowDbContext DbOf(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();

  private static async Task<Guid> SeedJobAsync(IServiceProvider services) =>
    Assert.Single(await JobSeed.InsertAsync(services, [JobStatus.Succeeded], Ct));

  private static async Task AddAsync(IServiceProvider services, IEnumerable<JobLogBatch> rows)
  {
    await using var scope = services.CreateAsyncScope();
    var db = DbOf(scope);
    db.JobLogBatches.AddRange(rows);
    await db.SaveChangesAsync(Ct);
  }

  private async Task<List<JobLogBatch>> BatchesAsync(Guid jobId)
  {
    await using var scope = Services.CreateAsyncScope();
    return await DbOf(scope).JobLogBatches.AsNoTracking().Where(b => b.JobId == jobId).ToListAsync(Ct);
  }

  private async Task<List<JobLogSegment>> SegmentsAsync(Guid jobId)
  {
    await using var scope = Services.CreateAsyncScope();
    return await DbOf(scope).JobLogSegments.AsNoTracking()
      .Where(s => s.JobId == jobId).OrderBy(s => s.Attempt).ThenBy(s => s.FirstSeq).ToListAsync(Ct);
  }

  private static async Task<JobLogPageHttpResponse> PageAsync(HttpClient client, Guid jobId, string query)
  {
    using var response = await client.GetAsync($"/api/jobs/{jobId}/logs{query}", Ct);
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    return (await response.Content.ReadFromJsonAsync<JobLogPageHttpResponse>(Ct))!;
  }

  private static async Task<List<JobLogLineHttpResponse>> WalkAsync(HttpClient client, Guid jobId, int limit)
  {
    var page = await PageAsync(client, jobId, $"?limit={limit}");
    var lines = page.Lines.ToList();
    while (page.NextBefore is { } next)
    {
      page = await PageAsync(client, jobId, $"?beforeAttempt={next.Attempt}&beforeSeq={next.Seq}&limit={limit}");
      lines.InsertRange(0, page.Lines);
    }
    return lines;
  }

  private static List<JobLogBatch> Attempt(Guid jobId, int attempt, int lines, DateTimeOffset archivedAt)
  {
    List<JobLogBatch> rows = [];
    for (var first = 0; first < lines; first += 64)
    {
      rows.Add(Row(jobId, attempt, first, Math.Min(64, lines - first), archivedAt));
    }
    rows.Add(Row(jobId, attempt, lines, 0, archivedAt, isLast: true));
    return rows;
  }

  private static JobLogBatch Row(Guid jobId, int attempt, long firstSeq, int count, DateTimeOffset archivedAt, bool isLast = false)
  {
    IReadOnlyList<LogLine> lines =
      [.. Enumerable.Range(0, count).Select(i => new LogLine(LogStream.Stdout, DateTimeOffset.UnixEpoch, $"строка {attempt}:{firstSeq + i}"))];
    return new JobLogBatch
    {
      JobId = jobId,
      Attempt = attempt,
      FirstSeq = firstSeq,
      LineCount = count,
      IsLast = isLast,
      Lines = JsonSerializer.Serialize(lines, LogsJsonContext.Default.IReadOnlyListLogLine),
      StreamOffset = attempt * 10_000 + firstSeq,
      ArchivedAt = archivedAt,
    };
  }

  private sealed class HookedStorage(IObjectStorage inner, Func<Task> afterPut) : IObjectStorage
  {
    public async Task PutAsync(string key, Stream content, long length, CancellationToken ct)
    {
      await inner.PutAsync(key, content, length, ct);
      await afterPut();
    }

    public Task EnsureBucketAsync(CancellationToken ct) => inner.EnsureBucketAsync(ct);

    public Task<bool> IsAvailableAsync(CancellationToken ct) => inner.IsAvailableAsync(ct);

    public Task<Stream> OpenReadAsync(string key, CancellationToken ct) => inner.OpenReadAsync(key, ct);

    public Task<byte[]> ReadRangeAsync(string key, long offset, int length, CancellationToken ct) => inner.ReadRangeAsync(key, offset, length, ct);

    public Task<ObjectInfo?> GetInfoAsync(string key, CancellationToken ct) => inner.GetInfoAsync(key, ct);

    public Task DeleteAsync(string key, CancellationToken ct) => inner.DeleteAsync(key, ct);

    public Task<Uri> PresignAsync(string key, StorageAccess access, TimeSpan validFor, PresignOptions? options = null) =>
      inner.PresignAsync(key, access, validFor, options);
  }
}
