using System.Formats.Tar;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Resources;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence.Storage;
using TaskFlow.UnitTests.Fixtures;
using TaskFlow.Worker.Diagnostics;
using TaskFlow.Worker.Execution;
using TaskFlow.Worker.Execution.Cgroups;
using TaskFlow.Worker.Resources;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.IntegrationTests.Worker;

[Collection(InfraCollectionDefinition.Name)]
public sealed class ResourceTransferTests(InfraFixture infra) : IAsyncLifetime
{
  private static readonly TimeSpan ValidFor = TimeSpan.FromMinutes(5);

  private readonly Dictionary<Guid, string> _stored = [];
  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-resource-jobs-{Guid.CreateVersion7():N}");
  private CgroupTestRoot? _cgroupRoot;
  private IHost? _storageHost;
  private ServiceProvider? _services;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private IObjectStorage Storage => _storageHost!.Services.GetRequiredService<IObjectStorage>();

  public ValueTask InitializeAsync()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    SandboxEnvironment.SkipUnlessAvailable();
    _cgroupRoot = CgroupTestRoot.Create();
    _storageHost = infra.CreateStorageHost();
    _services = new ServiceCollection()
      .AddMetrics()
      .AddLogging()
      .AddSingleton<WorkerMetrics>()
      .Configure<ResourceTransferOptions>(_ => { })
      .AddSingleton<IResourceTransfers, ResourceTransfers>()
      .AddHttpClient()
      .BuildServiceProvider();
    return ValueTask.CompletedTask;
  }

  public async ValueTask DisposeAsync()
  {
    if (_services is not null)
    {
      await _services.DisposeAsync();
    }
    _storageHost?.Dispose();
    if (_cgroupRoot is not null)
    {
      await _cgroupRoot.DisposeAsync();
    }
    if (Directory.Exists(_workRoot))
    {
      Directory.Delete(_workRoot, recursive: true);
    }
  }

  [Fact]
  public async Task Inputs_are_in_place_and_read_only_and_outputs_are_uploaded_after_a_failed_command()
  {
    var file = await StoreAsync(Encoding.UTF8.GetBytes("id,value\n1,42\n"));
    var directory = await StoreAsync(Tar(("a.txt", "alpha"), ("nested/b.txt", "beta")));
    var report = await OutputAsync("report", "out/report.txt");
    var dist = await OutputAsync("dist", "dist");
    var request = NewRequest(
      """
      cat inputs/data.csv
      cat inputs/dir/a.txt inputs/dir/nested/b.txt; echo
      echo x > inputs/data.csv 2>/dev/null || echo file-ro
      touch inputs/dir/new 2>/dev/null || echo dir-ro
      cp "$TASKFLOW_INPUTS" manifest.json
      mkdir -p out dist/sub && echo done > out/report.txt && echo one > dist/sub/one.txt
      exit 3
      """) with
    {
      Inputs = [await InputAsync(file, "inputs/data.csv", ResourceKind.File, "data.csv"), await InputAsync(directory, "inputs/dir", ResourceKind.Directory)],
      Outputs = [report, dist, await OutputAsync("missing", "nope")],
    };
    var sink = new CollectingOutputSink();
    string? manifest = null;

    var result = await CreateRunner(dir => manifest = File.ReadAllText(Path.Combine(dir, "manifest.json"))).RunAsync(request, sink, Ct);

    Assert.Equal(JobResult.Failed, result.Result);
    Assert.Equal(3, result.ExitCode);
    Assert.Null(result.InputsError);
    Assert.Equal(["id,value", "1,42", "alphabeta", "file-ro", "dir-ro"], sink.Stdout);
    using (var json = JsonDocument.Parse(manifest!))
    {
      var first = json.RootElement[0];
      Assert.Equal("inputs/data.csv", first.GetProperty("path").GetString());
      Assert.Equal("data.csv", first.GetProperty("name").GetString());
      Assert.Equal("directory", json.RootElement[1].GetProperty("kind").GetString());
    }

    Assert.Equal(["dist", "report"], result.Outputs!.Select(o => o.Name).Order());
    var uploadedReport = result.Outputs!.Single(o => o.Name == "report");
    Assert.Null(uploadedReport.Error);
    Assert.Equal(ResourceKind.File, uploadedReport.Kind);
    var reportBytes = await ReadAsync(report.ResourceId);
    Assert.Equal("done\n", Encoding.UTF8.GetString(reportBytes));
    Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(reportBytes)), uploadedReport.Sha256);
    Assert.Equal(reportBytes.Length, uploadedReport.Size);

    var uploadedDist = result.Outputs!.Single(o => o.Name == "dist");
    Assert.Equal(ResourceKind.Directory, uploadedDist.Kind);
    Assert.Equal(["sub/one.txt: one"], await TarEntriesAsync(await ReadAsync(dist.ResourceId)));
  }

  [Fact]
  public async Task Input_with_another_sha256_is_not_run()
  {
    var key = await StoreAsync(Encoding.UTF8.GetBytes("real"));
    var request = NewRequest("echo SHOULD-NOT-RUN") with
    {
      Inputs = [await InputAsync(key, "in.txt", ResourceKind.File) with { Sha256 = new string('0', 64) }],
    };
    var sink = new CollectingOutputSink();

    var result = await CreateRunner().RunAsync(request, sink, Ct);

    Assert.Contains("SHA-256", result.InputsError);
    Assert.Empty(sink.Stdout);
  }

  [Fact]
  public async Task Directory_input_with_an_entry_outside_it_is_not_run()
  {
    var key = await StoreAsync(Tar(("../escape.txt", "x")));
    var request = NewRequest("echo SHOULD-NOT-RUN") with { Inputs = [await InputAsync(key, "inputs/dir", ResourceKind.Directory)] };
    var sink = new CollectingOutputSink();

    var result = await CreateRunner().RunAsync(request, sink, Ct);

    Assert.NotNull(result.InputsError);
    Assert.Empty(sink.Stdout);
  }

  [Fact]
  public async Task Output_that_was_not_uploaded_is_reported_failed_and_the_result_stays()
  {
    var output = new OutputUpload("report", "report.txt", Guid.CreateVersion7(), await Storage.PresignAsync(KeyOf(Guid.CreateVersion7()), StorageAccess.Read, ValidFor));
    var request = NewRequest("echo hi > report.txt") with { Outputs = [output] };

    var result = await CreateRunner().RunAsync(request, new CollectingOutputSink(), Ct);

    Assert.Equal(JobResult.Succeeded, result.Result);
    var uploaded = Assert.Single(result.Outputs!);
    Assert.NotNull(uploaded.Error);
  }

  private static string KeyOf(Guid id) => $"tests/worker/{id}";

  private async Task<Guid> StoreAsync(byte[] bytes)
  {
    var id = Guid.CreateVersion7();
    await using var content = new MemoryStream(bytes);
    await Storage.PutAsync(KeyOf(id), content, bytes.Length, Ct);
    _stored[id] = Convert.ToHexStringLower(SHA256.HashData(bytes));
    return id;
  }

  private async Task<InputDownload> InputAsync(Guid id, string path, ResourceKind kind, string? name = null) =>
    new(id, path, kind, _stored[id], await Storage.PresignAsync(KeyOf(id), StorageAccess.Read, ValidFor), name);

  private async Task<OutputUpload> OutputAsync(string name, string path)
  {
    var id = Guid.CreateVersion7();
    return new OutputUpload(name, path, id, await Storage.PresignAsync(KeyOf(id), StorageAccess.Write, ValidFor));
  }

  private async Task<byte[]> ReadAsync(Guid id)
  {
    await using var read = await Storage.OpenReadAsync(KeyOf(id), Ct);
    using var copy = new MemoryStream();
    await read.CopyToAsync(copy, Ct);
    return copy.ToArray();
  }

  private static byte[] Tar(params (string Name, string Content)[] files)
  {
    using var archive = new MemoryStream();
    using (var writer = new TarWriter(archive, TarEntryFormat.Pax, leaveOpen: true))
    {
      foreach (var (name, content) in files)
      {
        writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)) });
      }
    }
    return archive.ToArray();
  }

  private static async Task<List<string>> TarEntriesAsync(byte[] archive)
  {
    List<string> entries = [];
    await using var reader = new TarReader(new MemoryStream(archive));
    while (await reader.GetNextEntryAsync(cancellationToken: Ct) is { } entry)
    {
      if (entry.EntryType == TarEntryType.RegularFile)
      {
        using var text = new StreamReader(entry.DataStream!);
        entries.Add($"{entry.Name}: {(await text.ReadToEndAsync(Ct)).Trim()}");
      }
    }
    return entries;
  }

  private static ProcessRunRequest NewRequest(string command) =>
    new(Guid.CreateVersion7(), Attempt: 1, command, TimeSpan.FromMinutes(1));

  private ProcessRunner CreateRunner(Action<string>? beforeCleanup = null)
  {
    var options = MsOptions.Create(new ProcessRunnerOptions { WorkRoot = _workRoot, CgroupRoot = _cgroupRoot!.Path });
    var cgroups = new CgroupSubtree(options, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
    cgroups.EnsureLayout();
    var transfers = _services!.GetRequiredService<IResourceTransfers>();
    return new ProcessRunner(options, cgroups, beforeCleanup is null ? transfers : new Peek(transfers, beforeCleanup), TimeProvider.System, NullLogger<ProcessRunner>.Instance);
  }

  private sealed class Peek(IResourceTransfers inner, Action<string> peek) : IResourceTransfers
  {
    public Task<string?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct) =>
      inner.DownloadInputsAsync(inputs, missing, workdir, ct);

    public Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct)
    {
      peek(workdir);
      return inner.UploadOutputsAsync(outputs, workdir, ct);
    }
  }
}
