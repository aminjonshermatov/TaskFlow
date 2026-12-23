using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using TaskFlow.Coordinator.Monitoring;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.UnitTests.Coordinator.Monitoring;

public sealed class StateGaugesTests : IDisposable
{
  private static readonly StateGaugesOptions GaugeOptions = new() { RefreshInterval = TimeSpan.FromSeconds(15) };

  private readonly FakeTimeProvider _time = new();
  private readonly ServiceProvider _provider = new ServiceCollection().AddMetrics().BuildServiceProvider();
  private readonly StateGauges _gauges;
  private readonly MetricCollector<double> _oldestQueuedAge;
  private readonly MetricCollector<long> _stuckRunning;
  private readonly MetricCollector<long> _workersAlive;

  public StateGaugesTests()
  {
    var meters = _provider.GetRequiredService<IMeterFactory>();
    _gauges = new StateGauges(meters, Options.Create(GaugeOptions), _time);
    _oldestQueuedAge = new MetricCollector<double>(meters, OtelConstants.TaskFlow, StateGauges.OldestQueuedAgeName);
    _stuckRunning = new MetricCollector<long>(meters, OtelConstants.TaskFlow, StateGauges.StuckRunningName);
    _workersAlive = new MetricCollector<long>(meters, OtelConstants.TaskFlow, StateGauges.WorkersAliveName);
  }

  public void Dispose()
  {
    _oldestQueuedAge.Dispose();
    _stuckRunning.Dispose();
    _workersAlive.Dispose();
    _provider.Dispose();
  }

  [Fact]
  public void Before_the_first_snapshot_no_gauge_reports_a_value()
  {
    Collect();

    Assert.Empty(_oldestQueuedAge.GetMeasurementSnapshot());
    Assert.Empty(_stuckRunning.GetMeasurementSnapshot());
    Assert.Empty(_workersAlive.GetMeasurementSnapshot());
  }

  [Fact]
  public void Fresh_snapshot_is_reported_as_is()
  {
    _gauges.Update(new StateSnapshot(_time.GetUtcNow(), OldestQueuedAgeSeconds: 42.5, StuckRunning: 2, WorkersAlive: 3));
    _time.Advance(GaugeOptions.StaleAfter);

    Collect();

    Assert.Equal(42.5, Assert.Single(_oldestQueuedAge.GetMeasurementSnapshot()).Value);
    Assert.Equal(2, Assert.Single(_stuckRunning.GetMeasurementSnapshot()).Value);
    Assert.Equal(3, Assert.Single(_workersAlive.GetMeasurementSnapshot()).Value);
  }

  [Fact]
  public void Stale_snapshot_disappears_instead_of_freezing()
  {
    _gauges.Update(new StateSnapshot(_time.GetUtcNow(), OldestQueuedAgeSeconds: 0, StuckRunning: 0, WorkersAlive: 3));
    _time.Advance(GaugeOptions.StaleAfter + TimeSpan.FromSeconds(1));

    Collect();

    Assert.Empty(_oldestQueuedAge.GetMeasurementSnapshot());
    Assert.Empty(_stuckRunning.GetMeasurementSnapshot());
    Assert.Empty(_workersAlive.GetMeasurementSnapshot());
  }

  [Fact]
  public void Newer_snapshot_replaces_the_previous_one()
  {
    _gauges.Update(new StateSnapshot(_time.GetUtcNow(), 0, 0, WorkersAlive: 3));
    _time.Advance(TimeSpan.FromSeconds(15));
    _gauges.Update(new StateSnapshot(_time.GetUtcNow(), 0, 0, WorkersAlive: 2));

    Collect();

    Assert.Equal(2, Assert.Single(_workersAlive.GetMeasurementSnapshot()).Value);
  }

  private void Collect()
  {
    _oldestQueuedAge.RecordObservableInstruments();
    _stuckRunning.RecordObservableInstruments();
    _workersAlive.RecordObservableInstruments();
  }
}
