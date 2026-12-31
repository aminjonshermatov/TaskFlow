using Microsoft.Extensions.DependencyInjection;

namespace TaskFlow.ServiceDefaults.Tracing;

public sealed class UntracedPublishOptions
{
  public HashSet<Type> MessageTypes { get; } = [];

  public HashSet<string> QueuePrefixes { get; } = new(StringComparer.Ordinal);
}

public static class UntracedPublishServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddUntracedPublish<TMessage>() where TMessage : class =>
      services.Configure<UntracedPublishOptions>(options => options.MessageTypes.Add(typeof(TMessage)));

    public IServiceCollection AddUntracedQueues(string prefix) =>
      services.Configure<UntracedPublishOptions>(options => options.QueuePrefixes.Add(prefix));
  }
}
