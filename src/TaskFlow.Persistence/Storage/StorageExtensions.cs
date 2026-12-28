using Amazon.Runtime;
using Amazon.S3;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace TaskFlow.Persistence.Storage;

public static class StorageExtensions
{
  public static TBuilder AddObjectStorage<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
  {
    builder.Services
      .AddOptions<StorageOptions>()
      .BindConfiguration(StorageOptions.SectionName)
      .ValidateOnStart();
    builder.Services.AddSingleton<IValidateOptions<StorageOptions>, ValidateStorageOptions>();
    builder.Services.AddSingleton<IAmazonS3>(serviceProvider =>
      CreateClient(serviceProvider.GetRequiredService<IOptions<StorageOptions>>().Value, publicEndpoint: false));
    builder.Services.AddKeyedSingleton<IAmazonS3>(StorageAudience.Public, (serviceProvider, _) =>
      CreateClient(serviceProvider.GetRequiredService<IOptions<StorageOptions>>().Value, publicEndpoint: true));
    builder.Services.TryAddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<IObjectStorage, S3ObjectStorage>();

    return builder;
  }

  private static AmazonS3Client CreateClient(StorageOptions options, bool publicEndpoint)
  {
    var endpoint = publicEndpoint ? options.PublicEndpoint ?? options.Endpoint : options.Endpoint;
    var config = new AmazonS3Config
    {
      ServiceURL = endpoint?.ToString(),
      ForcePathStyle = true,
      AuthenticationRegion = options.Region,
      RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
      ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
    };
    return new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey), config);
  }
}
