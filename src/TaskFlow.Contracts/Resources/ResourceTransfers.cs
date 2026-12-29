namespace TaskFlow.Contracts.Resources;

public sealed record InputDownload(
  Guid ResourceId,
  string Path,
  string Sha256,
  Uri Url,
  IReadOnlyList<string> Files,
  string? Name = null,
  ParentOrigin? Parent = null);

public sealed record OutputUpload(string Name, string Path, Guid ResourceId, Uri Url);

public sealed record UploadedOutput(
  string Name,
  Guid ResourceId,
  long Size,
  string Sha256,
  IReadOnlyList<string> Files,
  string? Error);
