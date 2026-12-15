using TaskFlow.Coordinator.Jobs;

namespace TaskFlow.UnitTests.Coordinator.Jobs;

public sealed class IdempotencyKeyTests
{
  [Theory]
  [InlineData("6f1c2a1e-8a52-4d3b-9a0e-2b7f0c9d4e11")]
  [InlineData("a")]
  [InlineData("!")]
  [InlineData("~")]
  [InlineData("order:42/retry#1")]
  public void ValidKeyIsAccepted(string raw)
  {
    Assert.True(IdempotencyKey.TryParse(raw, out var key, out var error));
    Assert.Null(error);
    Assert.Equal(raw, key.Value);
  }

  [Fact]
  public void KeyOfMaxLengthIsAccepted()
  {
    var raw = new string('k', IdempotencyKey.MaxLength);

    Assert.True(IdempotencyKey.TryParse(raw, out var key, out _));
    Assert.Equal(raw, key.Value);
  }

  [Fact]
  public void KeyLongerThanMaxLengthIsRejected()
  {
    var raw = new string('k', IdempotencyKey.MaxLength + 1);

    Assert.False(IdempotencyKey.TryParse(raw, out _, out var error));
    Assert.NotEmpty(error);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData(" ")]
  [InlineData("a b")]
  [InlineData(" abc")]
  [InlineData("abc\t")]
  [InlineData("a\nb")]
  [InlineData("\u0001")]
  [InlineData("\u007F")]
  [InlineData("ключ")]
  [InlineData("café")]
  public void InvalidKeyIsRejected(string? raw)
  {
    Assert.False(IdempotencyKey.TryParse(raw, out var key, out var error));
    Assert.NotEmpty(error);
    Assert.Equal(default, key);
  }

  [Fact]
  public void KeysWithSameValueAreEqual()
  {
    Assert.True(IdempotencyKey.TryParse("same", out var a, out _));
    Assert.True(IdempotencyKey.TryParse("same", out var b, out _));

    Assert.Equal(a, b);
  }

  [Fact]
  public void KeysAreCaseSensitive()
  {
    Assert.True(IdempotencyKey.TryParse("abc", out var lower, out _));
    Assert.True(IdempotencyKey.TryParse("ABC", out var upper, out _));

    Assert.NotEqual(lower, upper);
  }
}
