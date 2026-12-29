using TaskFlow.Contracts.Resources;
using TaskFlow.Worker.Resources;

namespace TaskFlow.IntegrationTests.Fixtures;

internal sealed class NoResourceTransfers : IResourceTransfers
{
  public Task<string?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct) =>
    Task.FromResult<string?>(null);

  public Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct) =>
    Task.FromResult<IReadOnlyList<UploadedOutput>>([]);
}
