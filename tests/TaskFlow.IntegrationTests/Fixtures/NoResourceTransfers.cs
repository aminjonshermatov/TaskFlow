using TaskFlow.Contracts.Resources;
using TaskFlow.Worker.Resources;

namespace TaskFlow.IntegrationTests.Fixtures;

internal sealed class NoResourceTransfers : IResourceTransfers
{
  public Task<InputsProblem?> DownloadInputsAsync(IReadOnlyList<InputDownload> inputs, IReadOnlyList<MissingInput> missing, string workdir, CancellationToken ct) =>
    Task.FromResult<InputsProblem?>(null);

  public Task<IReadOnlyList<UploadedOutput>> UploadOutputsAsync(IReadOnlyList<OutputUpload> outputs, string workdir, CancellationToken ct) =>
    Task.FromResult<IReadOnlyList<UploadedOutput>>([]);
}
