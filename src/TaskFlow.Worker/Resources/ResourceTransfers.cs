using System.Formats.Tar;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Options;

using TaskFlow.Contracts.Resources;
using TaskFlow.Worker.Diagnostics;

namespace TaskFlow.Worker.Resources;

internal interface IResourceTransfers
{
  Task<InputsProblem?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct);

  Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct);
}

internal sealed partial class ResourceTransfers(
  IHttpClientFactory httpClients,
  IOptions<ResourceTransferOptions> options,
  ResourceCache cache,
  WorkerMetrics metrics,
  ILogger<ResourceTransfers> logger) : IResourceTransfers
{
  public const string HttpClientName = "resources";
  public const string InputsManifest = ".taskflow/inputs.json";

  private const int BufferSize = 81920;

  private readonly ResourceTransferOptions _options = options.Value;

  public async Task<InputsProblem?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct)
  {
    if (ConflictOf(inputs, workdir) is { } conflict)
    {
      LogInputsConflict(conflict.Message);
      return conflict;
    }

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(_options.DownloadTimeout);
    var scratch = ScratchOf(workdir);
    var archives = new CachedResource?[inputs.Count];
    try
    {
      return await DownloadAndUnpackAsync(inputs, missing, workdir, scratch, archives, timeout.Token, ct);
    }
    finally
    {
      foreach (var archive in archives)
      {
        archive?.Dispose();
      }
      DeleteScratch(scratch);
    }
  }

  private async Task<InputsProblem?> DownloadAndUnpackAsync(
    IReadOnlyList<InputDownload> inputs,
    IReadOnlyList<MissingInput> missing,
    string workdir,
    string scratch,
    CachedResource?[] archives,
    CancellationToken timeout,
    CancellationToken ct)
  {
    try
    {
      Directory.CreateDirectory(scratch);
      await Parallel.ForAsync(
        0,
        inputs.Count,
        new ParallelOptions { MaxDegreeOfParallelism = _options.TransferConcurrency, CancellationToken = timeout },
        async (index, token) =>
        {
          var input = inputs[index];
          archives[index] = await cache.GetAsync(
            input.Sha256,
            ArchiveOf(scratch, index),
            (placeFor, downloadCt) => DownloadToAsync(input, placeFor, downloadCt),
            token);
        });
    }
    catch (Exception exception) when (IsTransferError(exception) || (exception is OperationCanceledException && !ct.IsCancellationRequested))
    {
      metrics.Transfer(WorkerMetrics.Download, WorkerMetrics.TransferFailed);
      LogDownloadFailed(exception);
      return new InputsProblem(
        exception is OperationCanceledException
          ? $"Inputs were not downloaded within {_options.DownloadTimeout}."
          : $"Inputs were not downloaded: {exception.Message}",
        Conflict: false);
    }

    try
    {
      for (var index = 0; index < inputs.Count; index++)
      {
        var target = Inside(workdir, inputs[index].Path);
        Directory.CreateDirectory(target);
        await TarFile.ExtractToDirectoryAsync(archives[index]!.Path, target, overwriteFiles: false, timeout);
      }
      await WriteManifestAsync(inputs, missing, workdir, timeout);
      return null;
    }
    catch (Exception exception) when (IsTransferError(exception))
    {
      LogInputsConflict(exception.Message);
      return new InputsProblem($"Inputs were not unpacked: {exception.Message}", Conflict: true);
    }
  }

  private static InputsProblem? ConflictOf(IReadOnlyList<InputDownload> inputs, string workdir)
  {
    try
    {
      foreach (var input in inputs)
      {
        Inside(workdir, input.Path);
      }
    }
    catch (InvalidDataException exception)
    {
      return new InputsProblem(exception.Message, Conflict: true);
    }
    var conflict = ResourceFiles.FirstConflict(inputs.SelectMany(input => input.Files.Select(file => ResourceFiles.Under(input.Path, file))));
    return conflict is null
      ? null
      : new InputsProblem($"Two inputs put '{conflict}' into the working directory, or one as a file and another as a directory.", Conflict: true);
  }

  private static string ArchiveOf(string scratch, int index) => Path.Combine(scratch, $"input-{index.ToString(CultureInfo.InvariantCulture)}.tar");

  public async Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(_options.UploadTimeout);
    var scratch = ScratchOf(workdir);
    var uploaded = new UploadedOutput?[outputs.Count];
    try
    {
      await Parallel.ForAsync(
        0,
        outputs.Count,
        new ParallelOptions { MaxDegreeOfParallelism = _options.TransferConcurrency },
        async (index, _) => uploaded[index] = await UploadOneAsync(outputs[index], workdir, scratch, timeout.Token));
    }
    finally
    {
      DeleteScratch(scratch);
    }
    return [.. uploaded.OfType<UploadedOutput>()];
  }

  private async Task<UploadedOutput?> UploadOneAsync(OutputUpload output, string workdir, string scratch, CancellationToken ct)
  {
    try
    {
      var source = Inside(workdir, output.Path);
      var isFile = File.Exists(source) && new FileInfo(source).LinkTarget is null;
      var isDirectory = !isFile && Directory.Exists(source) && new DirectoryInfo(source).LinkTarget is null;
      if (!isFile && !isDirectory)
      {
        return Path.Exists(source)
          ? Failed(output, "The output is a symbolic link; outputs must be regular files or directories.")
          : null;
      }

      Directory.CreateDirectory(scratch);
      var file = Path.Combine(scratch, $"{output.ResourceId}.tar");
      if (isFile)
      {
        await using var archive = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        await using var writer = new TarWriter(archive, TarEntryFormat.Pax, leaveOpen: false);
        await writer.WriteEntryAsync(source, Path.GetFileName(source), ct);
      }
      else
      {
        await TarFile.CreateFromDirectoryAsync(source, file, includeBaseDirectory: true, ct);
      }

      var size = new FileInfo(file).Length;
      if (size > _options.MaxSizeBytes)
      {
        return Failed(output, $"The output is {size} bytes; at most {_options.MaxSizeBytes} bytes are allowed.");
      }
      var files = await FilesOfAsync(file, ct);
      if (files.Count > ResourceLimits.MaxFiles)
      {
        return Failed(output, $"The output has {files.Count} files; at most {ResourceLimits.MaxFiles} are allowed.");
      }
      if (files.Count == 0)
      {
        return Failed(output, "The output directory has no files.");
      }

      var sha256 = await Sha256HexAsync(file, ct);
      await using (var content = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true))
      {
        using var body = new StreamContent(content, BufferSize);
        body.Headers.ContentLength = size;
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await httpClients.CreateClient(HttpClientName).PutAsync(output.Url, body, ct);
        response.EnsureSuccessStatusCode();
      }
      metrics.Transfer(WorkerMetrics.Upload, WorkerMetrics.TransferOk, size);
      return new UploadedOutput(output.Name, output.ResourceId, size, sha256, files, null);
    }
    catch (Exception exception) when (IsTransferError(exception) || exception is OperationCanceledException)
    {
      metrics.Transfer(WorkerMetrics.Upload, WorkerMetrics.TransferFailed);
      LogUploadFailed(exception, output.Name);
      return Failed(output, exception is OperationCanceledException
        ? $"The output was not uploaded within {_options.UploadTimeout}."
        : $"The output was not uploaded: {exception.Message}");
    }
  }

  private async Task DownloadToAsync(InputDownload input, Func<long?, string> placeFor, CancellationToken ct)
  {
    using var response = await httpClients.CreateClient(HttpClientName)
      .GetAsync(input.Url, HttpCompletionOption.ResponseHeadersRead, ct);
    response.EnsureSuccessStatusCode();
    if (response.Content.Headers.ContentLength > _options.MaxSizeBytes)
    {
      throw new InvalidDataException($"Input {input.ResourceId} is larger than {_options.MaxSizeBytes} bytes.");
    }

    var target = placeFor(response.Content.Headers.ContentLength);
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    long size = 0;
    await using (var source = await response.Content.ReadAsStreamAsync(ct))
    await using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
    {
      var buffer = new byte[BufferSize];
      int read;
      while ((read = await source.ReadAsync(buffer, ct)) > 0)
      {
        size += read;
        if (size > _options.MaxSizeBytes)
        {
          throw new InvalidDataException($"Input {input.ResourceId} is larger than {_options.MaxSizeBytes} bytes.");
        }
        hash.AppendData(buffer.AsSpan(0, read));
        await file.WriteAsync(buffer.AsMemory(0, read), ct);
      }
    }

    var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
    if (actual != input.Sha256)
    {
      throw new InvalidDataException($"Input {input.ResourceId} has SHA-256 {actual}, expected {input.Sha256}.");
    }
    metrics.Transfer(WorkerMetrics.Download, WorkerMetrics.TransferOk, size);
  }

  private static async Task WriteManifestAsync(
    IReadOnlyList<InputDownload> inputs,
    IReadOnlyList<MissingInput> missing,
    string workdir,
    CancellationToken ct)
  {
    var manifest = Path.Combine(workdir, InputsManifest);
    Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
    InputManifestEntry[] entries =
    [
      .. inputs.Select(input => new InputManifestEntry(
        input.Path,
        input.ResourceId,
        input.Name,
        input.Files,
        input.Sha256,
        input.Parent?.ParentKey,
        input.Parent?.Output,
        input.Parent?.ParentStatus)),
      .. missing.Select(input => new InputManifestEntry(
        input.Path, null, null, null, null, input.Parent.ParentKey, input.Parent.Output, input.Parent.ParentStatus)),
    ];
    await using var file = File.Create(manifest);
    await JsonSerializer.SerializeAsync(
      file,
      [.. entries.OrderBy(entry => entry.Path, StringComparer.Ordinal)],
      InputManifestJsonContext.Default.InputManifestEntryArray,
      ct);
  }

  private static async Task<string> Sha256HexAsync(string file, CancellationToken ct)
  {
    await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
    return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
  }

  private static string Inside(string workdir, string relative)
  {
    var root = Path.GetFullPath(workdir);
    var full = Path.GetFullPath(Path.Combine(root, relative));
    if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
    {
      throw new InvalidDataException($"Path '{relative}' leaves the working directory.");
    }
    return full;
  }

  private static string ScratchOf(string workdir) => Path.GetFullPath(workdir) + ".transfer";

  private void DeleteScratch(string scratch)
  {
    try
    {
      if (Directory.Exists(scratch))
      {
        Directory.Delete(scratch, recursive: true);
      }
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
      LogScratchNotDeleted(exception, scratch);
    }
  }

  private static UploadedOutput Failed(OutputUpload output, string error) =>
    new(output.Name, output.ResourceId, 0, "", [], error);

  private static async Task<IReadOnlyList<string>> FilesOfAsync(string archive, CancellationToken ct)
  {
    List<string> files = [];
    await using var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
    await using var reader = new TarReader(stream);
    while (await reader.GetNextEntryAsync(copyData: false, ct) is { } entry)
    {
      if (entry.EntryType is not (TarEntryType.Directory or TarEntryType.ExtendedAttributes or TarEntryType.GlobalExtendedAttributes))
      {
        files.Add(entry.Name.TrimEnd('/'));
      }
    }
    return files;
  }

  private static bool IsTransferError(Exception exception) =>
    exception is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException;

  [LoggerMessage(1, LogLevel.Warning, "Downloading the inputs of the attempt failed; the attempt is reported as lost.")]
  private partial void LogDownloadFailed(Exception exception);

  [LoggerMessage(2, LogLevel.Warning, "Uploading output {Output} failed; it is reported as failed.")]
  private partial void LogUploadFailed(Exception exception, string output);

  [LoggerMessage(4, LogLevel.Warning, "The inputs of the attempt conflict ({Reason}); the attempt fails without running the command.")]
  private partial void LogInputsConflict(string reason);

  [LoggerMessage(3, LogLevel.Warning, "The transfer scratch directory {Path} was not deleted.")]
  private partial void LogScratchNotDeleted(Exception exception, string path);
}

internal sealed record InputManifestEntry(
  string Path,
  Guid? ResourceId,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Files,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sha256,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ParentKey,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Output,
  [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ParentStatus);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(InputManifestEntry[]))]
internal sealed partial class InputManifestJsonContext : JsonSerializerContext;

internal sealed record InputsProblem(string Message, bool Conflict);
