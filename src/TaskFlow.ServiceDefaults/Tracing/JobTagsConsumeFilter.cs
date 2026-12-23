using System.Diagnostics;
using System.Reflection;

using MassTransit;

namespace TaskFlow.ServiceDefaults.Tracing;

internal sealed class JobTagsConsumeFilter<TMessage> : IFilter<ConsumeContext<TMessage>> where TMessage : class
{
  public Task Send(ConsumeContext<TMessage> context, IPipe<ConsumeContext<TMessage>> next)
  {
    if (Activity.Current is { IsAllDataRequested: true } activity)
    {
      JobTags<TMessage>.Apply(activity, context.Message);
    }
    return next.Send(context);
  }

  public void Probe(ProbeContext context) => context.CreateFilterScope("jobTags");
}

internal static class JobTags<TMessage> where TMessage : class
{
  private static readonly Func<TMessage, Guid>? JobId = Getter<Guid>("JobId");
  private static readonly Func<TMessage, int>? Attempt = Getter<int>("Attempt");

  public static void Apply(Activity activity, TMessage message)
  {
    if (JobId is null)
    {
      return;
    }
    activity.SetTag(OtelConstants.JobIdTag, JobId(message).ToString());
    if (Attempt is not null)
    {
      activity.SetTag(OtelConstants.JobAttemptTag, Attempt(message));
    }
  }

  private static Func<TMessage, TValue>? Getter<TValue>(string name) =>
    typeof(TMessage).GetProperty(name, BindingFlags.Public | BindingFlags.Instance) is { PropertyType: var type, GetMethod: { } getter }
      && type == typeof(TValue)
        ? getter.CreateDelegate<Func<TMessage, TValue>>()
        : null;
}
