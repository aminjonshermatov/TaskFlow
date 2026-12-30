using System.Security.Cryptography;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Options;

using TaskFlow.Worker.Diagnostics;

namespace TaskFlow.Worker.Resources;

internal delegate Task ResourceDownload(Func<long?, string> placeFor, CancellationToken ct);

internal sealed partial class ResourceCache(
  IOptions<ResourceTransferOptions> options,
  WorkerMetrics metrics,
  TimeProvider timeProvider,
  ILogger<ResourceCache> logger) : IHostedLifecycleService, IDisposable
{
  private const string LockFile = ".lock";
  private const string ArchiveSuffix = ".tar";
  private const string PartSuffix = ".part";
  private const int BufferSize = 81920;

  private readonly string _root = Path.GetFullPath(options.Value.CacheRoot);
  private readonly long _maxBytes = options.Value.CacheMaxBytes;
  private readonly Lock _lock = new();
  private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

  private FileStream? _ownership;
  private long _size;

  public async Task<CachedResource> GetAsync(string sha256, string uncachedPath, ResourceDownload download, CancellationToken ct)
  {
    if (_ownership is null || !Sha256Hex().IsMatch(sha256))
    {
      return await DownloadUncachedAsync(uncachedPath, download, ct);
    }

    var entry = Rent(sha256);
    try
    {
      await entry.Gate.WaitAsync(ct);
      try
      {
        if (await IsUsableAsync(entry, ct))
        {
          metrics.CacheLookup(WorkerMetrics.CacheHit);
        }
        else if (await StoreAsync(entry, uncachedPath, download, ct))
        {
          metrics.CacheLookup(WorkerMetrics.CacheMiss);
        }
        else
        {
          metrics.CacheLookup(WorkerMetrics.CacheBypass);
          Release(entry);
          return new CachedResource(uncachedPath, null);
        }
        return new CachedResource(PathOf(sha256), () => Release(entry));
      }
      finally
      {
        entry.Gate.Release();
      }
    }
    catch
    {
      Release(entry);
      throw;
    }
  }

  public Task StartingAsync(CancellationToken cancellationToken)
  {
    if (_maxBytes == 0)
    {
      LogDisabled();
      return Task.CompletedTask;
    }

    Directory.CreateDirectory(_root);
    try
    {
      _ownership = new FileStream(Path.Combine(_root, LockFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    catch (IOException exception)
    {
      LogTaken(exception, _root);
      return Task.CompletedTask;
    }

    Load();
    return Task.CompletedTask;
  }

  public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  public void Dispose() => _ownership?.Dispose();

  private static async Task<CachedResource> DownloadUncachedAsync(string path, ResourceDownload download, CancellationToken ct)
  {
    await download(_ => path, ct);
    return new CachedResource(path, null);
  }

  private void Load()
  {
    lock (_lock)
    {
      foreach (var file in new DirectoryInfo(_root).EnumerateFiles())
      {
        if (PartName().IsMatch(file.Name))
        {
          file.Delete();
        }
        else if (ArchiveName().IsMatch(file.Name))
        {
          var sha256 = Path.GetFileNameWithoutExtension(file.Name);
          _entries[sha256] = new Entry(sha256) { Size = file.Length, LastUsed = file.LastWriteTimeUtc };
          Resize(file.Length);
        }
      }
      MakeRoom(0);
      LogLoaded(_entries.Count, _size, _root);
    }
  }

  private async Task<bool> IsUsableAsync(Entry entry, CancellationToken ct)
  {
    if (entry.Size == 0)
    {
      return false;
    }

    var file = new FileInfo(PathOf(entry.Sha256));
    if (file.Exists && file.Length == entry.Size
        && (entry.Verified || await Sha256OfAsync(file.FullName, ct) == entry.Sha256))
    {
      entry.Verified = true;
      return true;
    }

    LogDamaged(entry.Sha256);
    file.Delete();
    lock (_lock)
    {
      Resize(-entry.Size);
      entry.Size = 0;
      entry.Verified = false;
    }
    return false;
  }

  private async Task<bool> StoreAsync(Entry entry, string uncachedPath, ResourceDownload download, CancellationToken ct)
  {
    var part = Path.Combine(_root, entry.Sha256 + PartSuffix);
    long reserved = 0;
    try
    {
      await download(
        length =>
        {
          if (length is not { } bytes || !TryReserve(bytes))
          {
            return uncachedPath;
          }
          reserved = bytes;
          return part;
        },
        ct);
      if (reserved == 0)
      {
        return false;
      }

      File.Move(part, PathOf(entry.Sha256), overwrite: true);
      lock (_lock)
      {
        entry.Size = reserved;
        entry.Verified = true;
      }
      reserved = 0;
      return true;
    }
    finally
    {
      if (reserved > 0)
      {
        TryDelete(part);
        lock (_lock)
        {
          Resize(-reserved);
        }
      }
    }
  }

  private bool TryReserve(long bytes)
  {
    lock (_lock)
    {
      if (bytes <= 0 || !MakeRoom(bytes))
      {
        return false;
      }
      Resize(bytes);
      return true;
    }
  }

  private bool MakeRoom(long bytes)
  {
    var excess = _size + bytes - _maxBytes;
    if (excess <= 0)
    {
      return true;
    }

    var idle = _entries.Values.Where(entry => entry is { Users: 0, Size: > 0 }).OrderBy(entry => entry.LastUsed).ToList();
    if (idle.Sum(entry => entry.Size) < excess)
    {
      return false;
    }

    foreach (var entry in idle)
    {
      if (!TryDelete(PathOf(entry.Sha256)))
      {
        continue;
      }
      _entries.Remove(entry.Sha256);
      Resize(-entry.Size);
      excess -= entry.Size;
      if (excess <= 0)
      {
        return true;
      }
    }
    return false;
  }

  private Entry Rent(string sha256)
  {
    lock (_lock)
    {
      if (!_entries.TryGetValue(sha256, out var entry))
      {
        entry = new Entry(sha256);
        _entries.Add(sha256, entry);
      }
      entry.Users++;
      return entry;
    }
  }

  private void Release(Entry entry)
  {
    lock (_lock)
    {
      entry.Users--;
      entry.LastUsed = timeProvider.GetUtcNow();
      if (entry.Size > 0)
      {
        Touch(entry);
      }
      else if (entry.Users == 0)
      {
        _entries.Remove(entry.Sha256);
      }
    }
  }

  private void Touch(Entry entry)
  {
    try
    {
      File.SetLastWriteTimeUtc(PathOf(entry.Sha256), entry.LastUsed.UtcDateTime);
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
      LogFileProblem(exception, PathOf(entry.Sha256));
    }
  }

  private bool TryDelete(string path)
  {
    try
    {
      File.Delete(path);
      return true;
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
      LogFileProblem(exception, path);
      return false;
    }
  }

  private void Resize(long bytes)
  {
    _size += bytes;
    metrics.CacheResized(bytes);
  }

  private string PathOf(string sha256) => Path.Combine(_root, sha256 + ArchiveSuffix);

  private static async Task<string> Sha256OfAsync(string path, CancellationToken ct)
  {
    await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
    return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
  }

  private sealed class Entry(string sha256)
  {
    public string Sha256 { get; } = sha256;
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public int Users { get; set; }
    public long Size { get; set; }
    public bool Verified { get; set; }
    public DateTimeOffset LastUsed { get; set; }
  }

  [GeneratedRegex(@"^[0-9a-f]{64}\z")]
  private static partial Regex Sha256Hex();

  [GeneratedRegex(@"^[0-9a-f]{64}\.tar$")]
  private static partial Regex ArchiveName();

  [GeneratedRegex(@"^[0-9a-f]{64}\.part$")]
  private static partial Regex PartName();

  [LoggerMessage(1, LogLevel.Information, "The resource cache is off (Resources:CacheMaxBytes is 0).")]
  private partial void LogDisabled();

  [LoggerMessage(2, LogLevel.Warning, "The resource cache {Root} is used by another worker; this worker downloads every input.")]
  private partial void LogTaken(Exception exception, string root);

  [LoggerMessage(3, LogLevel.Information, "The resource cache has {Count} archives, {Bytes} bytes, in {Root}.")]
  private partial void LogLoaded(int count, long bytes, string root);

  [LoggerMessage(4, LogLevel.Warning, "The cached archive {Sha256} is missing or damaged; it is downloaded again.")]
  private partial void LogDamaged(string sha256);

  [LoggerMessage(5, LogLevel.Warning, "The resource cache could not update the file {Path}.")]
  private partial void LogFileProblem(Exception exception, string path);
}

internal sealed class CachedResource(string path, Action? release) : IDisposable
{
  private Action? _release = release;

  public string Path { get; } = path;

  public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
}
