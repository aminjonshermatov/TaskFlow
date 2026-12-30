using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;

using TaskFlow.Contracts.Logs;
using TaskFlow.Coordinator.Logs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.IntegrationTests.Coordinator.Logs;

[Collection(InfraCollectionDefinition.Name)]
public sealed class LogArchiverTests(InfraFixture infra)
{
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Batches_AreArchivedWithStreamOffsets_AndContractJson()
  {
    var jobId = Guid.CreateVersion7();
    var settings = await ArchiveSettingsAsync();
    using var host = await StartArchiverAsync(settings);
    try
    {
      LogBatch[] batches =
      [
        Batch(jobId, 1, 0, "a", "b"),
        Batch(jobId, 1, 2, "c"),
        new LogBatch(jobId, 1, 3, [], IsLast: true),
      ];
      await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings), batches, Ct);

      var rows = await WaitForRowsAsync(host.Services, jobId, 3);

      Assert.Equal([0L, 2L, 3L], rows.Select(r => r.FirstSeq));
      Assert.Equal([2, 1, 0], rows.Select(r => r.LineCount));
      Assert.Equal([false, false, true], rows.Select(r => r.IsLast));
      Assert.True(rows[0].StreamOffset < rows[1].StreamOffset && rows[1].StreamOffset < rows[2].StreamOffset);
      Assert.Equal(batches[0].Lines, JsonSerializer.Deserialize(rows[0].Lines, LogsJsonContext.Default.IReadOnlyListLogLine));
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task Restart_ContinuesAfterTheStoredOffset_WithoutReadingTheStreamAgain()
  {
    var jobId = Guid.CreateVersion7();
    var settings = await ArchiveSettingsAsync();

    using (var first = await StartArchiverAsync(settings))
    {
      await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings), [Batch(jobId, 1, 0, "a"), Batch(jobId, 1, 1, "b")], Ct);
      await WaitForRowsAsync(first.Services, jobId, 2);
      await first.StopAsync(CancellationToken.None);
    }

    await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings), [Batch(jobId, 1, 2, "c"), Batch(jobId, 1, 3, "d")], Ct);
    using var second = await BuildArchiverAsync(settings);
    using var archived = ArchivedCollector(second);
    await second.StartAsync(Ct);
    try
    {
      var rows = await WaitForRowsAsync(second.Services, jobId, 4);

      Assert.Equal([0L, 1L, 2L, 3L], rows.Select(r => r.FirstSeq));
      Assert.Equal(2, await SettledSumAsync(archived, expectedAtLeast: 2));
    }
    finally
    {
      await second.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task TwoArchivers_OnlyOneIsActive_AndTheOtherTakesOverAfterIt()
  {
    var jobId = Guid.CreateVersion7();
    var settings = await ArchiveSettingsAsync();
    using var a = await BuildArchiverAsync(settings);
    using var b = await BuildArchiverAsync(settings);
    using var archivedByA = ArchivedCollector(a);
    using var archivedByB = ArchivedCollector(b);
    await a.StartAsync(Ct);
    await b.StartAsync(Ct);
    try
    {
      await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings), [Batch(jobId, 1, 0, "a"), Batch(jobId, 1, 1, "b"), Batch(jobId, 1, 2, "c")], Ct);
      await WaitForRowsAsync(a.Services, jobId, 3);

      var aIsActive = Sum(archivedByA) > 0;
      var (active, passive, archivedByPassive) = aIsActive ? (a, b, archivedByB) : (b, a, archivedByA);
      Assert.Equal(0, Sum(archivedByPassive));

      await active.StopAsync(CancellationToken.None);
      await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings), [Batch(jobId, 1, 3, "d"), Batch(jobId, 1, 4, "e")], Ct);

      await WaitForRowsAsync(passive.Services, jobId, 5);
      Assert.Equal(2, await SettledSumAsync(archivedByPassive, expectedAtLeast: 2));
    }
    finally
    {
      await a.StopAsync(CancellationToken.None);
      await b.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task MessageThatIsNotALogBatch_IsSkipped_AndArchivingGoesOn()
  {
    var jobId = Guid.CreateVersion7();
    var settings = await ArchiveSettingsAsync();
    using var host = await StartArchiverAsync(settings);
    try
    {
      await LogStreamTestProducer.PublishRawAsync(infra, VHostOf(settings),
      [
        (jobId.ToString(), Encoding.UTF8.GetBytes("not a log batch")),
        (jobId.ToString(), Encoding.UTF8.GetBytes($$"""{"jobId":"{{jobId}}","attempt":1,"firstSeq":0}""")),
      ], Ct);
      await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings), [Batch(jobId, 1, 0, "after the broken one")], Ct);

      var row = Assert.Single(await WaitForRowsAsync(host.Services, jobId, 1));
      Assert.Equal(0, row.FirstSeq);
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task BatchThatPostgresRejects_IsSkipped_AndTheRestOfItsGroupIsArchived()
  {
    var poisoned = Guid.CreateVersion7();
    var before = Guid.CreateVersion7();
    var after = Guid.CreateVersion7();
    var settings = await ArchiveSettingsAsync();
    settings["LogArchive:FlushInterval"] = "00:00:01";
    using var host = await StartArchiverAsync(settings);
    try
    {
      await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings),
        [Batch(before, 1, 0, "fine"), Batch(poisoned, 1, 0, "nul \0 byte"), Batch(after, 1, 0, "also fine")], Ct);

      await WaitForRowsAsync(host.Services, after, 1);
      Assert.Single(await ReadRowsAsync(host.Services, before));
      Assert.Empty(await ReadRowsAsync(host.Services, poisoned));
    }
    finally
    {
      await host.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task ReadingTheStreamAgainFromScratch_DoesNotDuplicateBatches()
  {
    var jobId = Guid.CreateVersion7();
    var settings = await ArchiveSettingsAsync();
    using (var first = await StartArchiverAsync(settings))
    {
      await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings), [Batch(jobId, 1, 0, "a"), Batch(jobId, 1, 1, "b")], Ct);
      await WaitForRowsAsync(first.Services, jobId, 2);
      await first.StopAsync(CancellationToken.None);
    }

    var sentinel = Guid.CreateVersion7();
    var fromScratch = new Dictionary<string, string?>(settings) { ["LogArchive:ConsumerName"] = $"test-archiver-{Guid.CreateVersion7():N}" };
    using var second = await StartArchiverAsync(fromScratch);
    try
    {
      await LogStreamTestProducer.PublishAsync(infra, VHostOf(settings), [Batch(sentinel, 1, 0, "sentinel")], Ct);
      await WaitForRowsAsync(second.Services, sentinel, 1);

      Assert.Equal(2, (await ReadRowsAsync(second.Services, jobId)).Count);
    }
    finally
    {
      await second.StopAsync(CancellationToken.None);
    }
  }

  [Fact]
  public async Task Cleanup_DeletesOnlyBatchesOlderThanTheTotalRetention_InChunks()
  {
    var settings = await ArchiveSettingsAsync();
    settings["LogArchive:CleanupChunk"] = "100";
    using var host = await BuildArchiverAsync(settings);
    var now = TimeProvider.System.GetUtcNow();
    var oldJob = Guid.CreateVersion7();
    var freshJob = Guid.CreateVersion7();
    await using (var scope = host.Services.CreateAsyncScope())
    {
      var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
      db.JobLogBatches.AddRange(Enumerable.Range(0, 250).Select(i => Row(oldJob, i, now.AddDays(-31))));
      db.JobLogBatches.Add(Row(freshJob, 0, now.AddDays(-6)));
      db.JobLogBatches.Add(Row(freshJob, 1, now));
      await db.SaveChangesAsync(Ct);
    }

    var result = await host.Services.GetRequiredService<LogArchiveCleanup>().CleanupOnceAsync(Ct);

    Assert.Equal(new LogCleanupResult(0, DeletedBatches: 250, 0), result);
    await using (var scope = host.Services.CreateAsyncScope())
    {
      var compression = await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database
        .SqlQuery<string>($"""select attcompression::text as "Value" from pg_attribute where attrelid = 'job_log_batches'::regclass and attname = 'lines'""")
        .SingleAsync(Ct);
      Assert.Equal("l", compression);
    }
    Assert.Empty(await ReadRowsAsync(host.Services, oldJob));
    Assert.Equal(2, (await ReadRowsAsync(host.Services, freshJob)).Count);
  }

  private static string VHostOf(Dictionary<string, string?> settings) =>
    InfraFixture.VHostOf(settings["Postgres:ConnectionString"] ?? throw new InvalidOperationException("Archive settings have no database."));

  private async Task<Dictionary<string, string?>> ArchiveSettingsAsync()
  {
    var connectionString = await infra.CreateDatabaseAsync(Ct);
    await infra.EnsureMessagingTopologyAsync(InfraFixture.VHostOf(connectionString), Ct);
    return new()
    {
      ["Postgres:ConnectionString"] = connectionString,
      ["LogArchive:ConsumerName"] = $"test-archiver-{Guid.CreateVersion7():N}",
      ["LogArchive:FlushInterval"] = "00:00:00.050",
    };
  }

  private async Task<IHost> BuildArchiverAsync(IReadOnlyDictionary<string, string?> settings)
  {
    var host = await infra.BuildHostAsync(settings, services => services.AddLogArchive(), Ct);
    await MigrateAsync(host.Services);
    return host;
  }

  private async Task<IHost> StartArchiverAsync(IReadOnlyDictionary<string, string?> settings)
  {
    var host = await BuildArchiverAsync(settings);
    await host.StartAsync(Ct);
    return host;
  }

  private static async Task MigrateAsync(IServiceProvider services)
  {
    await using var scope = services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Database.MigrateAsync(Ct);
  }

  private static MetricCollector<long> ArchivedCollector(IHost host) =>
    new(host.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, LogArchiveMetrics.ArchivedBatchesName);

  private static long Sum(MetricCollector<long> collector) =>
    collector.GetMeasurementSnapshot().Sum(m => m.Value);

  private static async Task<long> SettledSumAsync(MetricCollector<long> collector, long expectedAtLeast)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);
    while (Sum(collector) < expectedAtLeast)
    {
      await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
    }
    await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
    return Sum(collector);
  }

  private static async Task<List<JobLogBatch>> WaitForRowsAsync(IServiceProvider services, Guid jobId, int count)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);
    while (true)
    {
      var rows = await ReadRowsAsync(services, jobId);
      if (rows.Count >= count)
      {
        return rows;
      }
      await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
    }
  }

  private static async Task<List<JobLogBatch>> ReadRowsAsync(IServiceProvider services, Guid jobId)
  {
    await using var scope = services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().JobLogBatches
      .AsNoTracking()
      .Where(r => r.JobId == jobId)
      .OrderBy(r => r.Attempt).ThenBy(r => r.FirstSeq)
      .ToListAsync(Ct);
  }

  private static LogBatch Batch(Guid jobId, int attempt, long firstSeq, params string[] texts) =>
    new(jobId, attempt, firstSeq, [.. texts.Select(t => new LogLine(LogStream.Stdout, DateTimeOffset.UnixEpoch, t))]);

  private static JobLogBatch Row(Guid jobId, long firstSeq, DateTimeOffset archivedAt) => new()
  {
    JobId = jobId,
    Attempt = 1,
    FirstSeq = firstSeq,
    LineCount = 0,
    IsLast = false,
    Lines = "[]",
    StreamOffset = firstSeq,
    ArchivedAt = archivedAt,
  };
}
