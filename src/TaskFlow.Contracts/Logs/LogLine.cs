namespace TaskFlow.Contracts.Logs;

public readonly record struct LogLine(
  LogStream Stream,
  DateTimeOffset Ts,
  string Text);
