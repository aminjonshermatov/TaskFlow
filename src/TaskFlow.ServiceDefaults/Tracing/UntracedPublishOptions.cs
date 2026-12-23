using Microsoft.Extensions.DependencyInjection;

namespace TaskFlow.ServiceDefaults.Tracing;

public sealed class UntracedPublishOptions
{
  public HashSet<Type> MessageTypes { get; } = [];
}

public static class UntracedPublishServiceCollectionExtensions
{
  extension(IServiceCollection services)
  {
    public IServiceCollection AddUntracedPublish<TMessage>() where TMessage : class =>
      services.Configure<UntracedPublishOptions>(options => options.MessageTypes.Add(typeof(TMessage)));
  }
}
