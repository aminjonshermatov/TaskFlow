namespace TaskFlow.Coordinator.Jobs;

// A job id is Guid.CreateVersion7(createdAt): its first 48 bits are the Unix milliseconds of created_at,
// and uuid comparison in Postgres is byte-wise, so a created_at range maps to an id range (spec ADR-41).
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
