using TaskFlow.Coordinator.Terminals;

namespace TaskFlow.UnitTests.Coordinator.Terminals;

public sealed class TerminalOptionsTests
{
  private static bool IsValid(TerminalOptions options) => new ValidateTerminalOptions().Validate(null, options).Succeeded;

  [Fact]
  public void Defaults_AreValid_AndTheTerminalWaitsForAnOrigin()
  {
    var options = new TerminalOptions();

    Assert.True(IsValid(options));
    Assert.True(options.Enabled);
    Assert.False(options.IsAvailable);
    Assert.False(options.IsAllowed("http://localhost:8080"));
  }

  [Theory]
  [InlineData("http://localhost:8080", true)]
  [InlineData("https://taskflow.example", true)]
  [InlineData("http://localhost:80", true)]
  [InlineData("http://localhost:8080/", false)]
  [InlineData("http://localhost:8080?x", false)]
  [InlineData("http://user@localhost:8080", false)]
  [InlineData("http://localhost:8080/ru", false)]
  [InlineData("localhost:8080", false)]
  [InlineData("*", false)]
  [InlineData("null", false)]
  public void AllowedOrigins_AreOriginsOnly(string origin, bool valid) =>
    Assert.Equal(valid, IsValid(new TerminalOptions { Enabled = true, AllowedOrigins = [origin] }));

  [Fact]
  public void Terminal_IsAvailable_WithAnOrigin_UnlessItIsTurnedOff()
  {
    string[] origins = ["http://localhost:8080"];

    Assert.True(new TerminalOptions { AllowedOrigins = origins }.IsAvailable);
    Assert.False(new TerminalOptions { AllowedOrigins = origins, Enabled = false }.IsAvailable);
  }

  [Fact]
  public void Silence_IsLongerThanTheKeepAlive() =>
    Assert.False(IsValid(new TerminalOptions { SilenceTimeout = TimeSpan.FromSeconds(10), KeepAliveInterval = TimeSpan.FromSeconds(10) }));

  [Fact]
  public void DefaultPort_IsTheSameOriginAsNoPort() =>
    Assert.True(new TerminalOptions { AllowedOrigins = ["http://localhost:80"] }.IsAllowed("http://localhost"));

  [Theory]
  [InlineData("http://localhost:8080", true)]
  [InlineData("HTTP://LOCALHOST:8080", true)]
  [InlineData("http://localhost:8081", false)]
  [InlineData("https://localhost:8080", false)]
  [InlineData("http://localhost:8080.evil.example", false)]
  [InlineData("null", false)]
  [InlineData("", false)]
  [InlineData(null, false)]
  public void Origin_IsComparedAsAWhole(string? origin, bool allowed) =>
    Assert.Equal(allowed, new TerminalOptions { AllowedOrigins = ["http://localhost:8080"] }.IsAllowed(origin));
}
