namespace TaskFlow.ServiceDefaults;

public static class OtelConstants
{
  public const string TaskFlow = "TaskFlow";
  public const string SystemRuntime = "System.Runtime";

  public const string JobIdTag = "taskflow.job.id";
  public const string RunIdTag = "taskflow.run.id";
  public const string ResourceIdTag = "taskflow.resource.id";
  public const string JobAttemptTag = "taskflow.job.attempt";
}
