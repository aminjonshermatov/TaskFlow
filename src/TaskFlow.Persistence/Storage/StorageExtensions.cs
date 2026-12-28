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
    {
      var options = serviceProvider.GetRequiredService<IOptions<StorageOptions>>().Value;
      var config = new AmazonS3Config
      {
        ServiceURL = options.Endpoint?.ToString(),
        ForcePathStyle = true,
        AuthenticationRegion = options.Region,
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
      };
      return new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey), config);
    });
    builder.Services.TryAddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<IObjectStorage, S3ObjectStorage>();

    return builder;
  }
}
