using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Coordinator.Triggers;
using TaskFlow.Coordinator.Triggers.Http;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.IntegrationTests.Coordinator.Triggers;

[Collection(InfraCollectionDefinition.Name)]
public sealed class TriggerTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private async Task<TriggerHttpResponse> CreateAsync(object body)
  {
    using var response = await Client.PostAsJsonAsync("/api/triggers", body, Ct);
    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    return (await response.Content.ReadFromJsonAsync<TriggerHttpResponse>(Ct))!;
  }

  private static object JobTrigger(string cron = "*/5 * * * *", string? overlap = null, string command = "echo tick") =>
    new { cron, overlap, job = new { command, timeoutSeconds = 60 } };

  private async Task MakeDueAsync(Guid triggerId, TimeSpan ago)
  {
    await using var scope = Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    var at = TimeProvider.System.GetUtcNow() - ago;
    var due = new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0, TimeSpan.Zero);
    await db.Triggers.Where(t => t.Id == triggerId).ExecuteUpdateAsync(set => set.SetProperty(t => t.NextFireAt, due), Ct);
  }

  private async Task<int> FireAllAsync()
  {
    var fired = 0;
    while (true)
    {
      await using var scope = Factory.Services.CreateAsyncScope();
      if (!await scope.ServiceProvider.GetRequiredService<TriggerFirer>().FireNextAsync(Ct))
      {
        return fired;
      }
      fired++;
    }
  }

  private async Task<TriggerFirePageHttpResponse> FiresAsync(Guid triggerId) =>
    (await Client.GetFromJsonAsync<TriggerFirePageHttpResponse>($"/api/triggers/{triggerId}/fires", Ct))!;

  [Fact]
  public async Task Created_trigger_shows_its_next_five_fires_and_pause_and_resume_stop_and_restart_them()
  {
    var trigger = await CreateAsync(new { name = "nightly", cron = "0 3 * * *", timeZone = "Europe/Moscow", job = new { command = "make", timeoutSeconds = 60 } });

    Assert.Equal(("skip", "job", "Europe/Moscow"), (trigger.Overlap, trigger.Kind, trigger.TimeZone));
    Assert.Equal(5, trigger.NextFires.Count);
    Assert.All(trigger.NextFires, fire => Assert.Equal((0, 0), (fire.UtcDateTime.Hour, fire.Minute)));
    Assert.Equal(trigger.NextFireAt, trigger.NextFires[0]);
    Assert.Equal("make", trigger.Job?.Command);

    using var paused = await Client.PostAsync($"/api/triggers/{trigger.Id}/pause", null, Ct);
    var pausedBody = (await paused.Content.ReadFromJsonAsync<TriggerHttpResponse>(Ct))!;
    Assert.Equal((true, (DateTimeOffset?)null, 0), (pausedBody.Paused, pausedBody.NextFireAt, pausedBody.NextFires.Count));

    using var resumed = await Client.PostAsync($"/api/triggers/{trigger.Id}/resume", null, Ct);
    Assert.Equal(trigger.NextFireAt, (await resumed.Content.ReadFromJsonAsync<TriggerHttpResponse>(Ct))!.NextFireAt);

    using var replaced = await Client.PutAsJsonAsync($"/api/triggers/{trigger.Id}", new { cron = "30 * * * *", run = new { tasks = new[] { new { key = "a", command = "true", timeoutSeconds = 10 } } } }, Ct);
    var replacedBody = (await replaced.Content.ReadFromJsonAsync<TriggerHttpResponse>(Ct))!;
    Assert.Equal(("run", "UTC", 30), (replacedBody.Kind, replacedBody.TimeZone, replacedBody.NextFireAt!.Value.Minute));
    Assert.Null(replacedBody.Job);

    using var deleted = await Client.DeleteAsync($"/api/triggers/{trigger.Id}", Ct);
    using var gone = await Client.GetAsync($"/api/triggers/{trigger.Id}", Ct);
    Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NotFound), (deleted.StatusCode, gone.StatusCode));
  }

  [Fact]
  public async Task Preview_lists_the_next_fires_or_explains_the_bad_field()
  {
    using var good = await Client.PostAsJsonAsync("/api/triggers/preview", new { cron = "0 9 * * 1-5", timeZone = "Europe/Moscow" }, Ct);
    using var bad = await Client.PostAsJsonAsync("/api/triggers/preview", new { cron = "0 9 * *", timeZone = "Nowhere/City" }, Ct);

    var fires = (await good.Content.ReadFromJsonAsync<TriggerPreviewHttpResponse>(Ct))!.NextFires;
    Assert.Equal(5, fires.Count);
    Assert.All(fires, fire => Assert.Equal((6, 0), (fire.UtcDateTime.Hour, fire.Minute)));
    Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    var problem = await bad.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.Equal(["Cron", "TimeZone"], problem!.Errors.Keys.Order(StringComparer.Ordinal));
  }

  [Fact]
  public async Task Invalid_triggers_report_every_field()
  {
    using var response = await Client.PostAsJsonAsync("/api/triggers", new
    {
      cron = "* * * *",
      timeZone = "Mars/Olympus",
      overlap = "queue",
      job = new { command = "", timeoutSeconds = 60, startAt = "2030-01-01T00:00:00Z" },
    }, Ct);
    using var both = await Client.PostAsJsonAsync("/api/triggers", new
    {
      cron = "* * * * *",
      job = new { command = "a", timeoutSeconds = 1 },
      run = new { tasks = new[] { new { key = "a", command = "a", timeoutSeconds = 1 } } },
    }, Ct);

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
    Assert.Equal(["Cron", "Job.StartAt", "Overlap", "TimeZone"], problem!.Errors.Keys.Order(StringComparer.Ordinal));
    Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
  }

  [Fact]
  public async Task Due_trigger_creates_one_job_for_a_gap_counts_what_it_missed_and_skips_while_the_job_runs()
  {
    var trigger = await CreateAsync(JobTrigger(cron: "* * * * *"));
    await MakeDueAsync(trigger.Id, TimeSpan.FromMinutes(10));
    using var fireMetric = new MetricCollector<long>(Factory.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, TriggerMetrics.FiresName);
    using var missedMetric = new MetricCollector<long>(Factory.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, TriggerMetrics.MissedName);

    Assert.Equal(1, await FireAllAsync());
    Assert.Equal("created", Assert.Single(fireMetric.GetMeasurementSnapshot()).Tags[TriggerMetrics.OutcomeTag]);
    Assert.InRange(Assert.Single(missedMetric.GetMeasurementSnapshot()).Value, 9, 11);

    var fire = Assert.Single((await FiresAsync(trigger.Id)).Items);
    Assert.Equal("created", fire.Outcome);
    Assert.InRange(fire.Missed, 9, 11);
    var job = (await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{fire.JobId}", Ct))!;
    Assert.Equal((trigger.Id, "echo tick"), (job.TriggerId, job.Command));
    var after = (await Client.GetFromJsonAsync<TriggerHttpResponse>($"/api/triggers/{trigger.Id}", Ct))!;
    Assert.Equal(fire.JobId, after.LastJobId);
    Assert.True(after.NextFireAt > TimeProvider.System.GetUtcNow());

    await MakeDueAsync(trigger.Id, TimeSpan.FromMinutes(1));
    Assert.Equal(1, await FireAllAsync());

    var fires = (await FiresAsync(trigger.Id)).Items;
    Assert.Equal(["skipped_overlap", "created"], fires.Select(f => f.Outcome));
    Assert.Null(fires[0].JobId);
  }

  [Fact]
  public async Task Overlap_allow_starts_again_and_a_run_trigger_creates_a_run()
  {
    var allow = await CreateAsync(JobTrigger(cron: "* * * * *", overlap: "allow"));
    var run = await CreateAsync(new { cron = "* * * * *", run = new { name = "nightly", tasks = new[] { new { key = "a", command = "true", timeoutSeconds = 10 } } } });
    await MakeDueAsync(allow.Id, TimeSpan.FromMinutes(2));
    await MakeDueAsync(run.Id, TimeSpan.FromMinutes(2));
    await FireAllAsync();
    await MakeDueAsync(allow.Id, TimeSpan.FromMinutes(1));
    await FireAllAsync();

    Assert.Equal(["created", "created"], (await FiresAsync(allow.Id)).Items.Select(f => f.Outcome));
    var runFire = Assert.Single((await FiresAsync(run.Id)).Items);
    var created = (await Client.GetFromJsonAsync<RunHttpResponse>($"/api/runs/{runFire.RunId}", Ct))!;
    Assert.Equal((run.Id, "nightly"), (created.TriggerId, created.Name));
  }

  [Fact]
  public async Task Trigger_whose_job_cannot_be_created_records_a_failed_fire_and_moves_on()
  {
    var trigger = await CreateAsync(new
    {
      cron = "* * * * *",
      job = new { command = "cat inputs/x", timeoutSeconds = 60, inputs = new[] { new { resourceId = Guid.CreateVersion7() } } },
    });
    await MakeDueAsync(trigger.Id, TimeSpan.FromMinutes(1));

    await FireAllAsync();

    var fire = Assert.Single((await FiresAsync(trigger.Id)).Items);
    Assert.Equal("failed", fire.Outcome);
    Assert.Contains("does not exist", fire.Error);
    Assert.True((await Client.GetFromJsonAsync<TriggerHttpResponse>($"/api/triggers/{trigger.Id}", Ct))!.NextFireAt > TimeProvider.System.GetUtcNow());
  }

  [Fact]
  public async Task Two_loops_in_parallel_fire_twenty_due_triggers_exactly_once()
  {
    List<TriggerHttpResponse> triggers = [];
    for (var i = 0; i < 20; i++)
    {
      triggers.Add(await CreateAsync(JobTrigger(overlap: "allow", command: $"echo {i}")));
    }
    foreach (var trigger in triggers)
    {
      await MakeDueAsync(trigger.Id, TimeSpan.FromMinutes(1));
    }

    var counts = await Task.WhenAll(Task.Run(FireAllAsync, Ct), Task.Run(FireAllAsync, Ct));

    Assert.Equal(20, counts.Sum());
    await using var scope = Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    var ids = triggers.Select(t => (Guid?)t.Id).ToList();
    var jobs = await db.Jobs.Where(job => ids.Contains(job.TriggerId)).Select(job => job.TriggerId).ToListAsync(Ct);
    Assert.Equal(20, jobs.Count);
    Assert.Equal(20, jobs.Distinct().Count());
    Assert.Equal(20, await db.TriggerFires.CountAsync(fire => ids.Contains(fire.TriggerId), Ct));
  }
}
