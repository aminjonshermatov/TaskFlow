using System.Reflection;

using TaskFlow.Persistence.Options;
using TaskFlow.Persistence.Storage;
using TaskFlow.ServiceDefaults.Options;

namespace TaskFlow.Coordinator.Bootstrap;

internal static class BuildTimeOpenApi
{
  private const string AspNetCoreNamespace = "Microsoft.AspNetCore";

  private const string UnreachableHost = "openapi-build.invalid";

  public static bool IsGenerating { get; } =
    Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

  public static IReadOnlyDictionary<string, string?> PlaceholderSettings { get; } = new Dictionary<string, string?>
  {
    [$"{RabbitMqOptions.SectionName}:{nameof(RabbitMqOptions.Host)}"] = UnreachableHost,
    [$"{RabbitMqOptions.SectionName}:{nameof(RabbitMqOptions.Username)}"] = "openapi-build",
    [$"{RabbitMqOptions.SectionName}:{nameof(RabbitMqOptions.Password)}"] = "openapi-build",
    [$"{PostgresOptions.SectionName}:{nameof(PostgresOptions.ConnectionString)}"] = $"Host={UnreachableHost}",
    [$"{StorageOptions.SectionName}:{nameof(StorageOptions.Endpoint)}"] = $"http://{UnreachableHost}",
    [$"{StorageOptions.SectionName}:{nameof(StorageOptions.AccessKey)}"] = "openapi-build",
    [$"{StorageOptions.SectionName}:{nameof(StorageOptions.SecretKey)}"] = "openapi-build",
  };

  public static void RemoveBackgroundServices(IServiceCollection services)
  {
    var background = services
      .Where(descriptor => descriptor.ServiceType == typeof(IHostedService) && !IsAspNetCore(descriptor))
      .ToList();
    foreach (var descriptor in background)
    {
      services.Remove(descriptor);
    }
  }

  private static bool IsAspNetCore(ServiceDescriptor descriptor)
  {
    var implementation = descriptor.IsKeyedService
      ? descriptor.KeyedImplementationType
      : descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType();
    return implementation?.Namespace?.StartsWith(AspNetCoreNamespace, StringComparison.Ordinal) == true;
  }
}
