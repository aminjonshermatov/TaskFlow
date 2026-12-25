namespace TaskFlow.Contracts.Runs;

public enum TriggerRule
{
  AllSuccess = 1,
  AllDone = 2,
  AnySuccess = 3,
  AnyDone = 4
}
