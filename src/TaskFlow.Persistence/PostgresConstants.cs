namespace TaskFlow.Persistence;

public static class PostgresConstants
{
  public const string InboxStateUniqueConstraint = "ak_inbox_state_message_id_consumer_id";
  public const string JobsDueNotificationName = "jobs_due";
}
