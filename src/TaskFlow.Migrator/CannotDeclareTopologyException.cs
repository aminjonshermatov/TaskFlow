namespace TaskFlow.Migrator;

internal sealed class CannotDeclareTopologyException(string message, Exception innerException)
  : Exception(message, innerException);
