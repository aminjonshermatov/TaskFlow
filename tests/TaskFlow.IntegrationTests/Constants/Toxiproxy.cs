namespace TaskFlow.IntegrationTests.Constants;

public static class Toxiproxy
{
  public const string DockerImage = "ghcr.io/shopify/toxiproxy:2.12.0";
  public const ushort ApiPort = 8474;
  public const ushort ProxyPort = 25673;
}
