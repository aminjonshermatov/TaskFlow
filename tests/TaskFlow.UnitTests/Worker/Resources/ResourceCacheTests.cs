using System.Security.Cryptography;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.ServiceDefaults;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Resources;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.UnitTests.Worker.Resources;

public sealed class ResourceCacheTests : IAsyncDisposable
{
  private const int ArchiveSize = 100;

  private readonly string _root = Path.Combine(Path.GetTempPath(), $"taskflow-cache-tests-{Guid.CreateVersion7():N}");
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
  private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().AddSingleton<WorkerMetrics>().BuildServiceProvider();
  private readonly MetricCollector<long> _lookups;
  private readonly MetricCollector<long> _size;
  private readonly List<ResourceCache> _caches = [];
  private int _downloads;

  public ResourceCacheTests()
  {
    var meters = _services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
    _lookups = new MetricCollector<long>(meters, OtelConstants.TaskFlow, WorkerMetrics.CacheLookupsName);
    _size = new MetricCollector<long>(meters, OtelConstants.TaskFlow, WorkerMetrics.CacheSizeName);
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private string Uncached => Path.Combine(_root, "..", $"{Path.GetFileName(_root)}.uncached");

  public async ValueTask DisposeAsync()
  {
    _caches.ForEach(cache => cache.Dispose());
    await _services.DisposeAsync();
    File.Delete(Uncached);
    if (Directory.Exists(_root))
    {
      Directory.Delete(_root, recursive: true);
    }
  }

  [Fact]
  public async Task Second_use_takes_the_stored_archive()
  {
    var cache = await StartAsync();
    var archive = Archive(1);

    using (var first = await GetAsync(cache, archive))
    using (var second = await GetAsync(cache, archive))
    {
      Assert.Equal(first.Path, second.Path);
      Assert.Equal(archive, await File.ReadAllBytesAsync(second.Path, Ct));
    }

    Assert.Equal(1, _downloads);
    Assert.Equal([WorkerMetrics.CacheMiss, WorkerMetrics.CacheHit], Outcomes());
    Assert.Equal(ArchiveSize, CachedBytes());
  }

  [Fact]
  public async Task Concurrent_uses_download_once()
  {
    var cache = await StartAsync();
    var archive = Archive(1);
    var release = new TaskCompletionSource();

    var uses = Enumerable.Range(0, 5).Select(_ => GetAsync(cache, archive, release.Task)).ToList();
    release.SetResult();
    var archives = await Task.WhenAll(uses);

    Assert.Equal(1, _downloads);
    Assert.Single(archives.Select(cached => cached.Path).Distinct());
  }

  [Fact]
  public async Task Canceled_download_leaves_nothing_and_the_waiting_use_downloads_itself()
  {
    var cache = await StartAsync();
    var archive = Archive(1);
    using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    var started = new TaskCompletionSource();

    var canceled = cache.GetAsync(HashOf(archive), Uncached, async (placeFor, ct) =>
    {
      await File.WriteAllBytesAsync(placeFor(ArchiveSize), archive.AsMemory(0, 10), ct);
      started.SetResult();
      await Task.Delay(Timeout.Infinite, ct);
    }, cancel.Token);
    await started.Task;
    var waiting = GetAsync(cache, archive);
    await cancel.CancelAsync();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
    using var cached = await waiting;
    Assert.Equal(archive, await File.ReadAllBytesAsync(cached.Path, Ct));
    Assert.Equal(ArchiveSize, CachedBytes());
    Assert.Empty(Directory.GetFiles(_root, "*.part"));
  }

  [Fact]
  public async Task Failed_download_is_not_stored_and_gives_its_room_back()
  {
    var cache = await StartAsync();
    var archive = Archive(1);

    await Assert.ThrowsAsync<InvalidDataException>(() => cache.GetAsync(HashOf(archive), Uncached, async (placeFor, ct) =>
    {
      await File.WriteAllBytesAsync(placeFor(ArchiveSize), Archive(2), ct);
      throw new InvalidDataException("SHA-256");
    }, Ct));

    Assert.Equal(0, CachedBytes());
    Assert.Empty(StoredFiles());
    (await GetAsync(cache, archive)).Dispose();
    Assert.Equal(1, _downloads);
  }

  [Fact]
  public async Task Least_recently_used_archive_is_evicted()
  {
    var cache = await StartAsync(maxBytes: 2 * ArchiveSize);
    var (old, fresh, added) = (Archive(1), Archive(2), Archive(3));
    await UseAsync(cache, old);
    await UseAsync(cache, fresh);
    await UseAsync(cache, old);

    await UseAsync(cache, added);

    Assert.Equal(new[] { HashOf(old), HashOf(added) }.Order(), StoredFiles());
    Assert.Equal(2 * ArchiveSize, CachedBytes());
  }

  [Fact]
  public async Task Archive_in_use_is_not_evicted_and_the_new_one_goes_past_the_cache()
  {
    var cache = await StartAsync(maxBytes: ArchiveSize);
    var (busy, other) = (Archive(1), Archive(2));

    using (var held = await GetAsync(cache, busy))
    using (var bypassed = await GetAsync(cache, other))
    {
      Assert.Equal(Uncached, bypassed.Path);
      Assert.Equal(busy, await File.ReadAllBytesAsync(held.Path, Ct));
    }
    await UseAsync(cache, other);

    Assert.Equal([WorkerMetrics.CacheMiss, WorkerMetrics.CacheBypass, WorkerMetrics.CacheMiss], Outcomes());
    Assert.Equal([HashOf(other)], StoredFiles());
  }

  [Theory]
  [InlineData(ArchiveSize - 1)]
  [InlineData(0)]
  public async Task Archive_above_the_limit_goes_past_the_cache(long maxBytes)
  {
    var cache = await StartAsync(maxBytes);

    using var cached = await GetAsync(cache, Archive(1));

    Assert.Equal(Uncached, cached.Path);
    Assert.False(Directory.Exists(_root) && StoredFiles().Count > 0);
  }

  [Fact]
  public async Task Unknown_length_goes_past_the_cache()
  {
    var cache = await StartAsync();
    var archive = Archive(1);

    using var cached = await cache.GetAsync(HashOf(archive), Uncached, (placeFor, ct) => File.WriteAllBytesAsync(placeFor(null), archive, ct), Ct);

    Assert.Equal(Uncached, cached.Path);
  }

  [Fact]
  public async Task Restart_keeps_whole_archives_and_drops_unfinished_and_damaged_ones()
  {
    var (kept, damaged) = (Archive(1), Archive(2));
    var before = await StartAsync();
    await UseAsync(before, kept);
    await UseAsync(before, damaged);
    before.Dispose();
    await File.WriteAllBytesAsync(Path.Combine(_root, $"{HashOf(damaged)}.tar"), Archive(9), Ct);
    await File.WriteAllBytesAsync(Path.Combine(_root, $"{HashOf(Archive(3))}.part"), [1], Ct);
    _downloads = 0;

    var after = await StartAsync();
    await UseAsync(after, kept);
    Assert.Equal(0, _downloads);
    using var repaired = await GetAsync(after, damaged);

    Assert.Equal(1, _downloads);
    Assert.Equal(damaged, await File.ReadAllBytesAsync(repaired.Path, Ct));
    Assert.Empty(Directory.GetFiles(_root, "*.part"));
  }

  [Fact]
  public async Task Restart_with_a_lower_limit_evicts_the_least_recently_used()
  {
    var before = await StartAsync();
    await UseAsync(before, Archive(1));
    await UseAsync(before, Archive(2));
    before.Dispose();

    await StartAsync(maxBytes: ArchiveSize);

    Assert.Equal([HashOf(Archive(2))], StoredFiles());
  }

  [Fact]
  public async Task Archive_deleted_behind_the_cache_is_downloaded_again()
  {
    var cache = await StartAsync();
    await UseAsync(cache, Archive(1));
    File.Delete(Path.Combine(_root, $"{HashOf(Archive(1))}.tar"));

    await UseAsync(cache, Archive(1));

    Assert.Equal(2, _downloads);
    Assert.Equal(ArchiveSize, CachedBytes());
  }

  [Fact]
  public async Task Directory_of_another_worker_is_left_alone()
  {
    var owner = await StartAsync();
    await UseAsync(owner, Archive(1));
    var second = await StartAsync();

    using var cached = await GetAsync(second, Archive(1));

    Assert.Equal(Uncached, cached.Path);
    Assert.Equal([HashOf(Archive(1))], StoredFiles());
  }

  [Fact]
  public async Task Sandbox_hides_the_cache_from_jobs()
  {
    await using var provider = new ServiceCollection()
      .AddSingleton<IConfiguration>(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Resources:CacheRoot"] = _root })
        .Build())
      .AddProcessExecution()
      .BuildServiceProvider();

    var options = provider.GetRequiredService<IOptions<ProcessRunnerOptions>>().Value;

    Assert.Equal(["/var/run/secrets", _root], options.SandboxHiddenPaths);
  }

  private static byte[] Archive(byte seed) => [.. Enumerable.Repeat(seed, ArchiveSize)];

  private static string HashOf(byte[] archive) => Convert.ToHexStringLower(SHA256.HashData(archive));

  private async Task<ResourceCache> StartAsync(long maxBytes = 10 * ArchiveSize)
  {
    var cache = new ResourceCache(
      MsOptions.Create(new ResourceTransferOptions { CacheRoot = _root, CacheMaxBytes = maxBytes }),
      _services.GetRequiredService<WorkerMetrics>(),
      _time,
      NullLogger<ResourceCache>.Instance);
    _caches.Add(cache);
    await cache.StartingAsync(Ct);
    return cache;
  }

  private Task<CachedResource> GetAsync(ResourceCache cache, byte[] archive, Task? hold = null) =>
    cache.GetAsync(HashOf(archive), Uncached, async (placeFor, ct) =>
    {
      Interlocked.Increment(ref _downloads);
      var path = placeFor(archive.Length);
      await (hold ?? Task.CompletedTask);
      await File.WriteAllBytesAsync(path, archive, ct);
    }, Ct);

  private async Task UseAsync(ResourceCache cache, byte[] archive)
  {
    using var cached = await GetAsync(cache, archive);
    _time.Advance(TimeSpan.FromSeconds(1));
  }

  private List<string> StoredFiles() =>
    [.. Directory.GetFiles(_root, "*.tar").Select(file => Path.GetFileNameWithoutExtension(file)).Order()];

  private List<string?> Outcomes() =>
    [.. _lookups.GetMeasurementSnapshot().Select(measurement => (string?)measurement.Tags[WorkerMetrics.OutcomeTag])];

  private long CachedBytes() => _size.GetMeasurementSnapshot().Sum(measurement => measurement.Value);
}
