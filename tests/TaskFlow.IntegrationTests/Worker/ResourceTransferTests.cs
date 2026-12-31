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
using TaskFlow.Worker.Execution.Terminals;
using TaskFlow.Worker.Resources;

using MsOptions = Microsoft.Extensions.Options.Options;

namespace TaskFlow.IntegrationTests.Worker;

[Collection(InfraCollectionDefinition.Name)]
public sealed class ResourceTransferTests(InfraFixture infra) : IAsyncLifetime
{
  private static readonly TimeSpan ValidFor = TimeSpan.FromMinutes(5);

  private readonly Dictionary<Guid, string> _stored = [];
  private readonly string _workRoot = Path.Combine(Path.GetTempPath(), $"taskflow-resource-jobs-{Guid.CreateVersion7():N}");
  private readonly string _cacheRoot = Path.Combine(Path.GetTempPath(), $"taskflow-resource-cache-{Guid.CreateVersion7():N}");
  private CgroupTestRoot? _cgroupRoot;
  private IHost? _storageHost;
  private ServiceProvider? _services;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private IObjectStorage Storage => _storageHost!.Services.GetRequiredService<IObjectStorage>();

  public async ValueTask InitializeAsync()
  {
    CgroupEnvironment.SkipUnlessAvailable();
    SandboxEnvironment.SkipUnlessAvailable();
    _cgroupRoot = CgroupTestRoot.Create();
    _storageHost = infra.CreateStorageHost();
    _services = new ServiceCollection()
      .AddMetrics()
      .AddLogging()
      .AddSingleton<WorkerMetrics>()
      .AddSingleton(TimeProvider.System)
      .Configure<ResourceTransferOptions>(options => options.CacheRoot = _cacheRoot)
      .AddSingleton<ResourceCache>()
      .AddSingleton<IResourceTransfers, ResourceTransfers>()
      .AddHttpClient()
      .BuildServiceProvider();
    await _services.GetRequiredService<ResourceCache>().StartingAsync(Ct);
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
    if (Directory.Exists(_cacheRoot))
    {
      Directory.Delete(_cacheRoot, recursive: true);
    }
  }

  [Fact]
  public async Task Inputs_unpack_into_their_directories_read_only_and_outputs_are_packed_under_their_names()
  {
    var data = await StoreAsync(Tar(("data.csv", "id,value\n1,42\n")));
    var site = await StoreAsync(Tar(("site/index.html", "<h1>"), ("site/assets/a.js", "js")));
    var config = await StoreAsync(Tar(("app.yaml", "k: v")));
    var report = await OutputAsync("report", "out/report.txt");
    var dist = await OutputAsync("dist", "dist");
    var request = NewRequest(
      """
      cat inputs/data.csv inputs/site/index.html inputs/site/assets/a.js cfg/app.yaml; echo
      echo x > inputs/data.csv 2>/dev/null || echo input-ro
      touch cfg/new 2>/dev/null || echo dir-ro
      cp "$TASKFLOW_INPUTS" manifest.json
      mkdir -p out dist/sub && echo done > out/report.txt && echo one > dist/sub/one.txt
      exit 3
      """) with
    {
      Inputs =
      [
        await InputAsync(data, "inputs", ["data.csv"], "data"),
        await InputAsync(site, "inputs", ["site/index.html", "site/assets/a.js"]),
        await InputAsync(config, "cfg", ["app.yaml"]),
      ],
      Outputs = [report, dist, await OutputAsync("missing", "nope")],
    };
    var sink = new CollectingOutputSink();
    string? manifest = null;

    var result = await CreateRunner(dir => manifest = File.ReadAllText(Path.Combine(dir, "manifest.json"))).RunAsync(request, sink, Ct);

    Assert.Equal((JobResult.Failed, 3, (string?)null), (result.Result, result.ExitCode, result.InputsError));
    Assert.Equal(["id,value", "1,42", "<h1>jsk: v", "input-ro", "dir-ro"], sink.Stdout);
    using (var json = JsonDocument.Parse(manifest!))
    {
      Assert.Equal(["cfg", "inputs", "inputs"], json.RootElement.EnumerateArray().Select(entry => entry.GetProperty("path").GetString()));
      Assert.Equal("data", json.RootElement[1].GetProperty("name").GetString());
      Assert.Equal(["site/index.html", "site/assets/a.js"], json.RootElement[2].GetProperty("files").EnumerateArray().Select(file => file.GetString()));
    }

    Assert.Equal(["dist", "report"], result.Outputs!.Select(o => o.Name).Order());
    var uploadedReport = result.Outputs!.Single(o => o.Name == "report");
    Assert.Null(uploadedReport.Error);
    Assert.Equal(["report.txt"], uploadedReport.Files);
    var reportBytes = await ReadAsync(report.ResourceId);
    Assert.Equal(["report.txt: done"], await TarEntriesAsync(reportBytes));
    Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(reportBytes)), uploadedReport.Sha256);
    Assert.Equal(reportBytes.Length, uploadedReport.Size);

    var uploadedDist = result.Outputs!.Single(o => o.Name == "dist");
    Assert.Equal(["dist/sub/one.txt"], uploadedDist.Files);
    Assert.Equal(["dist/sub/one.txt: one"], await TarEntriesAsync(await ReadAsync(dist.ResourceId)));
  }

  [Fact]
  public async Task Second_job_with_the_same_input_does_not_touch_the_storage_and_cannot_change_the_cache()
  {
    var input = await InputAsync(await StoreAsync(Tar(("data.txt", "original"))), "inputs", ["data.txt"]);
    var spoil = NewRequest($"cat inputs/data.txt; echo; ls -A {_cacheRoot} 2>/dev/null | wc -l; chmod -R u+w inputs; echo bad > inputs/data.txt; true") with { Inputs = [input] };
    var offline = NewRequest("cat inputs/data.txt") with { Inputs = [input with { Url = new Uri("http://127.0.0.1:9/never") }] };
    var (first, second) = (new CollectingOutputSink(), new CollectingOutputSink());
    var runner = CreateRunner();

    await runner.RunAsync(spoil, first, Ct);
    var result = await runner.RunAsync(offline, second, Ct);

    Assert.Equal(["original", "0"], first.Stdout);
    Assert.Equal(JobResult.Succeeded, result.Result);
    Assert.Equal(["original"], second.Stdout);
  }

  [Fact]
  public async Task Inputs_whose_files_collide_fail_without_downloading()
  {
    var first = await StoreAsync(Tar(("config.yaml", "a")));
    var second = await StoreAsync(Tar(("config.yaml", "b")));
    var request = NewRequest("echo SHOULD-NOT-RUN") with
    {
      Inputs =
      [
        await InputAsync(first, "inputs", ["config.yaml"]),
        (await InputAsync(second, "inputs", ["config.yaml"])) with { Url = new Uri("http://127.0.0.1:9/never") },
      ],
    };
    var sink = new CollectingOutputSink();

    var result = await CreateRunner().RunAsync(request, sink, Ct);

    Assert.True(result.InputsConflict);
    Assert.Contains("inputs/config.yaml", result.InputsError);
    Assert.Empty(sink.Stdout);
  }

  [Fact]
  public async Task Input_with_another_sha256_is_not_run()
  {
    var key = await StoreAsync(Tar(("in.txt", "real")));
    var request = NewRequest("echo SHOULD-NOT-RUN") with
    {
      Inputs = [await InputAsync(key, "inputs", ["in.txt"]) with { Sha256 = new string('0', 64) }],
    };
    var sink = new CollectingOutputSink();

    var result = await CreateRunner().RunAsync(request, sink, Ct);

    Assert.Contains("SHA-256", result.InputsError);
    Assert.Equal([".lock"], Directory.GetFiles(_cacheRoot).Select(file => Path.GetFileName(file)));
    Assert.False(result.InputsConflict);
    Assert.Empty(sink.Stdout);
  }

  [Fact]
  public async Task Directory_input_with_an_entry_outside_it_is_not_run()
  {
    var key = await StoreAsync(Tar(("../escape.txt", "x")));
    var request = NewRequest("echo SHOULD-NOT-RUN") with { Inputs = [await InputAsync(key, "inputs", ["escape.txt"])] };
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

  private async Task<InputDownload> InputAsync(Guid id, string path, string[] files, string? name = null) =>
    new(id, path, _stored[id], await Storage.PresignAsync(KeyOf(id), StorageAccess.Read, ValidFor), files, name);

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
    new(Guid.CreateVersion7(), Attempt: 1, command, TimeSpan.FromMinutes(1), new AttemptLimits(MemoryMiB: 512, CpuMillis: 4000));

  private ProcessRunner CreateRunner(Action<string>? beforeCleanup = null)
  {
    var options = MsOptions.Create(new ProcessRunnerOptions { WorkRoot = _workRoot, CgroupRoot = _cgroupRoot!.Path, SandboxHiddenPaths = [_cacheRoot] });
    var cgroups = new CgroupSubtree(options, TimeProvider.System, NullLogger<CgroupSubtree>.Instance);
    cgroups.EnsureLayout();
    cgroups.EnableControllers();
    var transfers = _services!.GetRequiredService<IResourceTransfers>();
    var terminals = new AttemptTerminals(options, TimeProvider.System, NullLogger<AttemptTerminals>.Instance);
    return new ProcessRunner(options, cgroups, beforeCleanup is null ? transfers : new Peek(transfers, beforeCleanup), terminals, TestHolds.Create(terminals), TestPauses.Create(), TimeProvider.System, NullLogger<ProcessRunner>.Instance);
  }

  private sealed class Peek(IResourceTransfers inner, Action<string> peek) : IResourceTransfers
  {
    public Task<InputsProblem?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct) =>
      inner.DownloadInputsAsync(inputs, missing, workdir, ct);

    public Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct)
    {
      peek(workdir);
      return inner.UploadOutputsAsync(outputs, workdir, ct);
    }
  }
}
