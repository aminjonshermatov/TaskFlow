namespace TaskFlow.Contracts.Resources;

public enum ResourceKind
{
  File = 1,
  Directory = 2,
}

public sealed record InputDownload(Guid ResourceId, string Path, ResourceKind Kind, string Sha256, Uri Url, string? Name = null, ParentOrigin? Parent = null);

public sealed record OutputUpload(string Name, string Path, Guid ResourceId, Uri Url);

public sealed record UploadedOutput(string Name, Guid ResourceId, ResourceKind Kind, long Size, string Sha256, string? Error);
