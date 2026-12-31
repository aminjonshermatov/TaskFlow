using TaskFlow.Contracts.Terminals;

namespace TaskFlow.Worker.Execution.Terminals;

internal readonly record struct TerminalSize(ushort Columns, ushort Rows)
{
  public static TerminalSize Of(int columns, int rows) => new(Clamp(columns), Clamp(rows));

  private static ushort Clamp(int value) => (ushort)Math.Clamp(value, TerminalLimits.MinSize, TerminalLimits.MaxSize);
}
