namespace TaskFlow.Coordinator.Jobs;

public static class JobIdBounds
{
  public static Guid SmallestAt(DateTimeOffset createdAt) => SmallestAtMilliseconds(createdAt.ToUnixTimeMilliseconds());

  public static Guid SmallestAfter(DateTimeOffset createdAt) => SmallestAtMilliseconds(createdAt.ToUnixTimeMilliseconds() + 1);

  private static Guid SmallestAtMilliseconds(long unixMilliseconds)
  {
    Span<byte> bytes = stackalloc byte[16];
    for (var i = 5; i >= 0; i--)
    {
      bytes[i] = (byte)unixMilliseconds;
      unixMilliseconds >>= 8;
    }
    bytes[6] = 0x70;
    bytes[8] = 0x80;
    return new Guid(bytes, bigEndian: true);
  }
}
