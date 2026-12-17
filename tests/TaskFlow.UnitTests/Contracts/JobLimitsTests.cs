using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Worker.Execution;

namespace TaskFlow.UnitTests.Contracts;

public sealed class JobLimitsTests
{
  [Fact]
  public void LongestAttemptWithWorstCaseStopFitsIntoRunJobConsumerTimeout()
  {
    var killGrace = RangeMaximum(nameof(ProcessRunnerOptions.KillGrace));
    var cgroupDrain = RangeMaximum(nameof(ProcessRunnerOptions.CgroupDrainTimeout));
    var longestAttempt = TimeSpan.FromSeconds(JobLimits.TimeoutSecondsMax) + killGrace + cgroupDrain;

    Assert.True(longestAttempt < RunJobQueue.ConsumerTimeout,
      $"timeout {JobLimits.TimeoutSecondsMax}s + kill grace {killGrace} + cgroup drain {cgroupDrain} = {longestAttempt} " +
      $"must be below the run-job consumer timeout {RunJobQueue.ConsumerTimeout}.");
  }

  private static TimeSpan RangeMaximum(string propertyName)
  {
    var range = typeof(ProcessRunnerOptions).GetProperty(propertyName)?.GetCustomAttribute<RangeAttribute>()
      ?? throw new InvalidOperationException($"{nameof(ProcessRunnerOptions)}.{propertyName} has no [Range].");
    Assert.Equal(typeof(TimeSpan), range.OperandType);
    return TimeSpan.Parse(Assert.IsType<string>(range.Maximum), CultureInfo.InvariantCulture);
  }
}
