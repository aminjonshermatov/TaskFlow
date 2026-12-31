using TaskFlow.Coordinator.Jobs.Http;

namespace TaskFlow.UnitTests.Coordinator.Jobs;

public sealed class RequestFingerprintTests
{
  private static readonly DateTimeOffset StartAtUtc = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

  private static SubmitJobHttpRequest Request(RetryHttpRequest? retry = null) =>
      new(Command: "echo hello", StartAt: StartAtUtc, TimeoutSeconds: 60, Retry: retry);

  private static RetryHttpRequest Retry(params string[]? retryOn) =>
      new(MaxAttempts: 3, RetryOn: retryOn, BackoffSeconds: 10);

  private static void AssertSame(SubmitJobHttpRequest a, SubmitJobHttpRequest b) =>
      Assert.Equal(RequestFingerprint.Compute(a), RequestFingerprint.Compute(b));

  private static void AssertDifferent(SubmitJobHttpRequest a, SubmitJobHttpRequest b) =>
      Assert.NotEqual(RequestFingerprint.Compute(a), RequestFingerprint.Compute(b));

  [Fact]
  public void FingerprintIsSha256Sized()
  {
    Assert.Equal(32, RequestFingerprint.Compute(Request()).Length);
  }

  [Fact]
  public void SameRequestGivesSameFingerprint()
  {
    AssertSame(Request(Retry("lost", "failed")), Request(Retry("lost", "failed")));
  }

  // Stored fingerprints must stay comparable: never update this value, add a new fingerprint version instead.
  [Fact]
  public void CanonicalFormIsStable()
  {
    var hash = RequestFingerprint.Compute(Request(Retry("lost", "failed")));

    Assert.Equal(
        "526350EF7996E21F827D6B8ECD7D4B88016E0616DD6483FD43BB0CA9BF70120F",
        Convert.ToHexString(hash));
  }

  [Fact]
  public void LimitsAreAPartOfTheFingerprint()
  {
    AssertSame(Request() with { MemoryMiB = 512, CpuMillis = 1000 }, Request() with { MemoryMiB = 512, CpuMillis = 1000 });
    AssertDifferent(Request() with { MemoryMiB = 512 }, Request());
    AssertDifferent(Request() with { CpuMillis = 1000 }, Request());
    AssertDifferent(Request() with { MemoryMiB = 1000 }, Request() with { CpuMillis = 1000 });
    AssertDifferent(Request() with { HoldMinutes = 15 }, Request());
    AssertDifferent(Request() with { Priority = "high" }, Request());
    AssertDifferent(Request() with { Priority = "high" }, Request() with { Priority = "low" });
    AssertDifferent(Request() with { HoldMinutes = 15 }, Request() with { HoldMinutes = 30 });
  }

  [Fact]
  public void RetryOnOrderDoesNotMatter()
  {
    AssertSame(Request(Retry("lost", "failed", "timed_out")), Request(Retry("timed_out", "lost", "failed")));
  }

  [Fact]
  public void StartAtOffsetDoesNotMatterForSameInstant()
  {
    var moscow = StartAtUtc.ToOffset(TimeSpan.FromHours(3));

    AssertSame(Request(), Request() with { StartAt = moscow });
  }

  [Fact]
  public void MissingStartAtDiffersFromExplicitStartAt()
  {
    AssertDifferent(Request() with { StartAt = null }, Request());
  }

  [Fact]
  public void MissingRetryDiffersFromExplicitDefaults()
  {
    AssertDifferent(
        Request(retry: null),
        Request(new RetryHttpRequest(MaxAttempts: 1, RetryOn: ["lost"], BackoffSeconds: 0)));
  }

  [Fact]
  public void NullRetryDiffersFromEmptyRetry()
  {
    AssertDifferent(
        Request(retry: null),
        Request(new RetryHttpRequest(MaxAttempts: null, RetryOn: null, BackoffSeconds: null)));
  }

  [Fact]
  public void MissingRetryOnDiffersFromEmptyRetryOn()
  {
    AssertDifferent(Request(Retry(retryOn: null)), Request(Retry()));
  }

  [Fact]
  public void CommandIsHashedVerbatim()
  {
    AssertDifferent(Request(), Request() with { Command = " echo hello" });
    AssertDifferent(Request(), Request() with { Command = "echo hello " });
    AssertDifferent(Request(), Request() with { Command = "Echo hello" });
  }

  [Fact]
  public void EveryFieldAffectsFingerprint()
  {
    var baseline = Request(Retry("lost"));

    AssertDifferent(baseline, baseline with { Command = "echo bye" });
    AssertDifferent(baseline, baseline with { StartAt = StartAtUtc.AddSeconds(1) });
    AssertDifferent(baseline, baseline with { TimeoutSeconds = 61 });
    AssertDifferent(baseline, baseline with { Retry = baseline.Retry! with { MaxAttempts = 4 } });
    AssertDifferent(baseline, baseline with { Retry = baseline.Retry! with { BackoffSeconds = 11 } });
    AssertDifferent(baseline, baseline with { Retry = baseline.Retry! with { RetryOn = ["failed"] } });
  }

  [Fact]
  public void StartAtPrecisionIsPreserved()
  {
    AssertDifferent(Request(), Request() with { StartAt = StartAtUtc.AddTicks(1) });
  }

  [Fact]
  public void CanonicalFormWithMetadataIsStable()
  {
    var hash = RequestFingerprint.Compute(
        Request(Retry("lost", "failed")) with { Name = "Nightly backup", Description = "Copies /data.", Tags = ["nightly", "backup"] });

    Assert.Equal(
        "00315C7EE40D795A94E40320495646DC6F9BBB1D838370AFDBCEA62F18D9F65A",
        Convert.ToHexString(hash));
  }

  [Fact]
  public void EachMetadataFieldAffectsFingerprint()
  {
    var baseline = Request() with { Name = "a", Description = "b", Tags = ["c"] };

    AssertDifferent(Request(), Request() with { Name = "a" });
    AssertDifferent(Request(), Request() with { Description = "b" });
    AssertDifferent(Request(), Request() with { Tags = ["c"] });
    AssertDifferent(baseline, baseline with { Name = "A" });
    AssertDifferent(baseline, baseline with { Description = "b " });
    AssertDifferent(baseline, baseline with { Tags = ["c", "d"] });
  }

  [Fact]
  public void TagOrderDoesNotMatter()
  {
    AssertSame(Request() with { Tags = ["backup", "nightly"] }, Request() with { Tags = ["nightly", "backup"] });
  }

  [Fact]
  public void MissingTagsDifferFromEmptyTags()
  {
    AssertDifferent(Request(), Request() with { Tags = [] });
  }
}
