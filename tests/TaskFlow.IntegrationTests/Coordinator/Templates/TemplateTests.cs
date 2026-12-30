using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using TaskFlow.Coordinator.Jobs.Http;
using TaskFlow.Coordinator.Runs;
using TaskFlow.Coordinator.Runs.Http;
using TaskFlow.Coordinator.Templates;
using TaskFlow.Coordinator.Templates.Http;
using TaskFlow.Coordinator.Triggers;
using TaskFlow.Coordinator.Triggers.Http;
using TaskFlow.IntegrationTests.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.ServiceDefaults;

namespace TaskFlow.IntegrationTests.Coordinator.Templates;

[Collection(InfraCollectionDefinition.Name)]
public sealed class TemplateTests(CoordinatorFixture coordinator) : IClassFixture<CoordinatorFixture>
{
  private CoordinatorFactory Factory => coordinator.Factory;
  private HttpClient Client => coordinator.Client;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static object Task(string key, string command = "true", string[]? dependsOn = null) =>
    new { key, command, timeoutSeconds = 60, dependsOn };

  private static object Definition(params object[] tasks) => new { tasks };

  private static string UniqueName(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

  private async Task<TemplateHttpResponse> CreateAsync(object body)
  {
    using var response = await Client.PostAsJsonAsync("/api/templates", body, Ct);
    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    return (await response.Content.ReadFromJsonAsync<TemplateHttpResponse>(Ct))!;
  }

  private Task<TemplateHttpResponse> CreateDeployAsync(string? name = null) =>
    CreateAsync(new
    {
      name = name ?? UniqueName("deploy"),
      description = "Build and ship.",
      definition = Definition(Task("build", "make"), Task("ship", "echo \"$TASKFLOW_PARAM_env\"", ["build"])),
      @params = new object[]
      {
        new { name = "env", required = true },
        new { name = "branch", @default = "main", description = "Git branch" },
      },
      layout = new Dictionary<string, object> { ["build"] = new { x = 0, y = 0 }, ["ship"] = new { x = 240, y = 0 } },
      note = "first",
    });

  private static async Task<ValidationProblemDetails> ProblemAsync(HttpResponseMessage response)
  {
    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct))!;
  }

  [Fact]
  public async Task Created_template_is_listed_found_by_name_and_renamed_with_case_insensitive_unique_names()
  {
    var name = UniqueName("Nightly");
    var template = await CreateDeployAsync(name);

    Assert.Equal((1, 1, "first", 2), (template.LatestVersion, template.Version.Version, template.Version.Note, template.Version.Definition.Tasks.Length));
    Assert.Equal(["env", "branch"], template.Version.Params.Select(param => param.Name));
    Assert.Equal(new NodePositionHttp(240, 0), template.Version.Layout["ship"]);

    var page = await Client.GetFromJsonAsync<TemplatePageHttpResponse>($"/api/templates?q={name[..12].ToUpperInvariant()}", Ct);
    var listed = Assert.Single(page!.Items, item => item.Id == template.Id);
    Assert.Equal((2, 1), (listed.TaskCount, listed.LatestVersion));

    using var duplicate = await Client.PostAsJsonAsync("/api/templates", new { name = name.ToUpperInvariant(), definition = Definition(Task("a")) }, Ct);
    Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

    var renamed = UniqueName("renamed");
    using var patched = await Client.PatchAsJsonAsync($"/api/templates/{template.Id}", new { name = renamed, description = "" }, Ct);
    Assert.True(patched.IsSuccessStatusCode, await patched.Content.ReadAsStringAsync(Ct));
    var patchedBody = (await patched.Content.ReadFromJsonAsync<TemplateHttpResponse>(Ct))!;
    Assert.Equal((renamed, (string?)null, 1), (patchedBody.Name, patchedBody.Description, patchedBody.LatestVersion));
  }

  [Fact]
  public async Task Invalid_template_reports_every_field()
  {
    using var response = await Client.PostAsJsonAsync("/api/templates", new
    {
      name = "",
      definition = Definition(Task("a", ""), Task("b", "true", ["missing"])),
      @params = new object[] { new { name = "Bad-Name" }, new { name = "env", required = true, @default = "x" } },
      layout = new Dictionary<string, object> { ["ghost"] = new { x = 0, y = 0 } },
    }, Ct);

    var problem = await ProblemAsync(response);
    Assert.Contains("Name", problem.Errors.Keys);
    Assert.Contains("Params[0].Name", problem.Errors.Keys);
    Assert.Contains("Params[1].Required", problem.Errors.Keys);
    Assert.Contains(problem.Errors.Keys, key => key.StartsWith("Definition.Tasks[", StringComparison.Ordinal));

    using var startAt = await Client.PostAsJsonAsync("/api/templates", new
    {
      name = UniqueName("start"),
      definition = Definition(new { key = "a", command = "true", timeoutSeconds = 10, startAt = DateTimeOffset.UtcNow.AddHours(1) }),
    }, Ct);
    Assert.Equal(["Definition.Tasks"], (await ProblemAsync(startAt)).Errors.Keys);

    using var layout = await Client.PostAsJsonAsync("/api/templates", new
    {
      name = UniqueName("layout"),
      definition = Definition(Task("a")),
      layout = new Dictionary<string, object> { ["ghost"] = new { x = 0, y = 0 } },
    }, Ct);
    Assert.Equal(["Layout.ghost"], (await ProblemAsync(layout)).Errors.Keys);
  }

  [Fact]
  public async Task New_version_needs_the_latest_base_and_old_versions_stay_as_they_were()
  {
    var template = await CreateDeployAsync();

    using var second = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/versions",
      new { baseVersion = 1, definition = Definition(Task("only", "echo v2")), note = "second" }, Ct);
    Assert.Equal(HttpStatusCode.Created, second.StatusCode);
    Assert.Equal(2, (await second.Content.ReadFromJsonAsync<TemplateVersionHttpResponse>(Ct))!.Version);

    using var stale = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/versions",
      new { baseVersion = 1, definition = Definition(Task("lost")) }, Ct);
    Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    var conflict = (await stale.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!;
    Assert.Equal("2", conflict.Extensions["latestVersion"]?.ToString());

    var first = await Client.GetFromJsonAsync<TemplateVersionHttpResponse>($"/api/templates/{template.Id}/versions/1", Ct);
    Assert.Equal(["build", "ship"], first!.Definition.Tasks.Select(task => task.Key));
    var versions = await Client.GetFromJsonAsync<TemplateVersionSummaryHttpResponse[]>($"/api/templates/{template.Id}/versions", Ct);
    Assert.Equal([(2, "second", 1), (1, "first", 2)], versions!.Select(v => (v.Version, v.Note, v.TaskCount)));
    var latest = await Client.GetFromJsonAsync<TemplateHttpResponse>($"/api/templates/{template.Id}", Ct);
    Assert.Equal((2, 2), (latest!.LatestVersion, latest.Version.Version));
  }

  [Fact]
  public async Task Two_saves_from_the_same_base_at_once_give_one_version_and_one_conflict()
  {
    var template = await CreateDeployAsync();

    var saves = await System.Threading.Tasks.Task.WhenAll(Enumerable.Range(0, 2).Select(async i =>
    {
      using var client = Factory.CreateClient();
      using var response = await client.PostAsJsonAsync($"/api/templates/{template.Id}/versions",
        new { baseVersion = 1, definition = Definition(Task($"t{i}")) }, Ct);
      return response.StatusCode;
    }));

    Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], saves.Order());
  }

  [Fact]
  public async Task Run_from_a_template_resolves_parameters_and_its_tasks_carry_them()
  {
    var template = await CreateDeployAsync();
    var collector = new MetricCollector<long>(Factory.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, TemplateMetrics.RunsName);
    var submitted = new MetricCollector<long>(Factory.Services.GetRequiredService<IMeterFactory>(), OtelConstants.TaskFlow, RunMetrics.SubmittedName);

    using var missing = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/runs", new { }, Ct);
    Assert.Equal(["Params.env"], (await ProblemAsync(missing)).Errors.Keys);
    using var unknown = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/runs",
      new { @params = new Dictionary<string, string> { ["env"] = "prod", ["color"] = "red" } }, Ct);
    Assert.Equal(["Params.color"], (await ProblemAsync(unknown)).Errors.Keys);
    using var noVersion = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/runs",
      new { version = 9, @params = new Dictionary<string, string> { ["env"] = "prod" } }, Ct);
    Assert.Equal(HttpStatusCode.NotFound, noVersion.StatusCode);

    var key = Guid.NewGuid().ToString();
    using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/templates/{template.Id}/runs")
    {
      Content = JsonContent.Create(new { @params = new Dictionary<string, string> { ["env"] = "prod" } }),
    };
    request.Headers.Add(IdempotencyHeaders.Key, key);
    using var created = await Client.SendAsync(request, Ct);
    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var run = (await created.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!;

    Assert.Equal((template.Id, (int?)1, template.Name), (run.TemplateId!.Value, run.TemplateVersion, run.Name!));
    Assert.Equal(new Dictionary<string, string> { ["env"] = "prod", ["branch"] = "main" }, run.Params);
    var byTemplate = await Client.GetFromJsonAsync<RunPageHttpResponse>($"/api/runs?templateId={template.Id}", Ct);
    Assert.Equal([run.Id], byTemplate!.Items.Select(item => item.Id));
    var ship = await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{run.Tasks.Single(task => task.Key == "ship").JobId}", Ct);
    Assert.Equal(new Dictionary<string, string> { ["env"] = "prod", ["branch"] = "main" }, ship!.Params);
    Assert.Equal("echo \"$TASKFLOW_PARAM_env\"", ship.Command);

    using var replay = new HttpRequestMessage(HttpMethod.Post, $"/api/templates/{template.Id}/runs")
    {
      Content = JsonContent.Create(new { @params = new Dictionary<string, string> { ["env"] = "prod" } }),
    };
    replay.Headers.Add(IdempotencyHeaders.Key, key);
    using var newer = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/versions",
      new { baseVersion = 1, definition = Definition(Task("other")), @params = new object[] { new { name = "env" } } }, Ct);
    Assert.Equal(HttpStatusCode.Created, newer.StatusCode);
    using var replayed = await Client.SendAsync(replay, Ct);
    Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
    Assert.Equal(run.Id, (await replayed.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!.Id);

    using var other = new HttpRequestMessage(HttpMethod.Post, $"/api/templates/{template.Id}/runs")
    {
      Content = JsonContent.Create(new { @params = new Dictionary<string, string> { ["env"] = "staging" } }),
    };
    other.Headers.Add(IdempotencyHeaders.Key, key);
    using var mismatch = await Client.SendAsync(other, Ct);
    Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);

    Assert.Contains(collector.GetMeasurementSnapshot(), m => m.Value == 1 && Equals(m.Tags[TemplateMetrics.SourceTag], TemplateMetrics.SourceApi));
    Assert.Equal(1, submitted.GetMeasurementSnapshot().Sum(m => m.Value));
  }

  [Fact]
  public async Task A_task_value_overrides_the_template_value_of_the_same_name_in_that_task_only()
  {
    var template = await CreateAsync(new
    {
      name = UniqueName("override"),
      definition = Definition(
        new { key = "build", command = "true", timeoutSeconds = 10 },
        new { key = "ship", command = "true", timeoutSeconds = 10, @params = new Dictionary<string, string> { ["env"] = "staging", ["region"] = "eu" } }),
      @params = new object[] { new { name = "env", required = true } },
    });
    Assert.Equal(new Dictionary<string, string> { ["env"] = "staging", ["region"] = "eu" }, template.Version.Definition.Tasks[1].Params);

    using var created = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/runs",
      new { @params = new Dictionary<string, string> { ["env"] = "prod" } }, Ct);
    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var run = (await created.Content.ReadFromJsonAsync<RunHttpResponse>(Ct))!;

    var build = await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{run.Tasks.Single(task => task.Key == "build").JobId}", Ct);
    var ship = await Client.GetFromJsonAsync<JobHttpResponse>($"/api/jobs/{run.Tasks.Single(task => task.Key == "ship").JobId}", Ct);
    Assert.Equal(new Dictionary<string, string> { ["env"] = "prod" }, build!.Params);
    Assert.Equal(new Dictionary<string, string> { ["env"] = "staging", ["region"] = "eu" }, ship!.Params);
    Assert.Equal(new Dictionary<string, string> { ["env"] = "prod" }, run.Params);
  }

  [Fact]
  public async Task Template_trigger_runs_the_latest_version_and_keeps_the_template_from_being_archived()
  {
    var template = await CreateDeployAsync();

    using var invalid = await Client.PostAsJsonAsync("/api/triggers",
      new { cron = "* * * * *", template = new { templateId = template.Id, @params = new Dictionary<string, string> { ["color"] = "red" } } }, Ct);
    var problem = await ProblemAsync(invalid);
    Assert.Equal(["Template.Params.color", "Template.Params.env"], problem.Errors.Keys.Order(StringComparer.Ordinal));
    using var ghost = await Client.PostAsJsonAsync("/api/triggers",
      new { cron = "* * * * *", template = new { templateId = Guid.NewGuid() } }, Ct);
    Assert.Equal(["Template.TemplateId"], (await ProblemAsync(ghost)).Errors.Keys);

    using var created = await Client.PostAsJsonAsync("/api/triggers",
      new { name = "deploy-nightly", cron = "* * * * *", template = new { templateId = template.Id, @params = new Dictionary<string, string> { ["env"] = "prod" } } }, Ct);
    Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    var trigger = (await created.Content.ReadFromJsonAsync<TriggerHttpResponse>(Ct))!;
    Assert.Equal(("template", template.Id), (trigger.Kind, trigger.Template!.TemplateId));

    using var second = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/versions", new
    {
      baseVersion = 1,
      definition = Definition(Task("only", "echo v2")),
      @params = new object[] { new { name = "env", required = true } },
    }, Ct);
    Assert.Equal(HttpStatusCode.Created, second.StatusCode);

    await MakeDueAsync(trigger.Id);
    Assert.True(await FireAsync());
    var fire = Assert.Single((await Client.GetFromJsonAsync<TriggerFirePageHttpResponse>($"/api/triggers/{trigger.Id}/fires", Ct))!.Items);
    Assert.Equal(TriggerFireOutcome.Created, fire.Outcome);
    var run = await Client.GetFromJsonAsync<RunHttpResponse>($"/api/runs/{fire.RunId}", Ct);
    Assert.Equal((template.Id, (int?)2, trigger.Id, "deploy-nightly"), (run!.TemplateId!.Value, run.TemplateVersion, run.TriggerId!.Value, run.Name!));
    Assert.Equal(["only"], run.Tasks.Select(task => task.Key));

    using var blocked = await Client.DeleteAsync($"/api/templates/{template.Id}", Ct);
    Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
    using var deletedTrigger = await Client.DeleteAsync($"/api/triggers/{trigger.Id}", Ct);
    using var deleted = await Client.DeleteAsync($"/api/templates/{template.Id}", Ct);
    Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (deletedTrigger.StatusCode, deleted.StatusCode));
    var orphan = await Client.GetFromJsonAsync<RunHttpResponse>($"/api/runs/{fire.RunId}", Ct);
    Assert.Equal(template.Id, orphan!.TemplateId);
  }

  [Fact]
  public async Task Archived_template_stays_readable_frees_its_name_and_can_be_restored()
  {
    var name = UniqueName("archive");
    var template = await CreateDeployAsync(name);

    using var archived = await Client.DeleteAsync($"/api/templates/{template.Id}", Ct);
    using var again = await Client.DeleteAsync($"/api/templates/{template.Id}", Ct);
    Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (archived.StatusCode, again.StatusCode));

    var stored = await Client.GetFromJsonAsync<TemplateHttpResponse>($"/api/templates/{template.Id}", Ct);
    Assert.NotNull(stored!.ArchivedAt);
    var version = await Client.GetFromJsonAsync<TemplateVersionHttpResponse>($"/api/templates/{template.Id}/versions/1", Ct);
    Assert.Equal(1, version!.Version);

    var active = await Client.GetFromJsonAsync<TemplatePageHttpResponse>($"/api/templates?q={name}", Ct);
    var inArchive = await Client.GetFromJsonAsync<TemplatePageHttpResponse>($"/api/templates?q={name}&archived=true", Ct);
    Assert.DoesNotContain(active!.Items, item => item.Id == template.Id);
    Assert.Contains(inArchive!.Items, item => item.Id == template.Id && item.ArchivedAt != null);

    using var run = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/runs",
      new { @params = new Dictionary<string, string> { ["env"] = "prod" } }, Ct);
    using var newVersion = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/versions",
      new { baseVersion = 1, definition = Definition(Task("x")) }, Ct);
    using var trigger = await Client.PostAsJsonAsync("/api/triggers",
      new { cron = "* * * * *", template = new { templateId = template.Id, @params = new Dictionary<string, string> { ["env"] = "prod" } } }, Ct);
    Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (run.StatusCode, newVersion.StatusCode));
    Assert.Equal(["Template.TemplateId"], (await ProblemAsync(trigger)).Errors.Keys);

    var successor = await CreateDeployAsync(name.ToUpperInvariant());
    using var blocked = await Client.PostAsync($"/api/templates/{template.Id}/restore", null, Ct);
    Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

    using var renamed = await Client.PatchAsJsonAsync($"/api/templates/{template.Id}", new { name = $"{name}-old" }, Ct);
    Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
    using var restored = await Client.PostAsync($"/api/templates/{template.Id}/restore", null, Ct);
    Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
    Assert.Null((await restored.Content.ReadFromJsonAsync<TemplateHttpResponse>(Ct))!.ArchivedAt);
    Assert.NotEqual(template.Id, successor.Id);
  }

  [Fact]
  public async Task Template_trigger_records_a_failed_fire_when_the_new_version_needs_another_parameter()
  {
    var template = await CreateDeployAsync();
    using var created = await Client.PostAsJsonAsync("/api/triggers",
      new { cron = "* * * * *", template = new { templateId = template.Id, @params = new Dictionary<string, string> { ["env"] = "prod" } } }, Ct);
    var trigger = (await created.Content.ReadFromJsonAsync<TriggerHttpResponse>(Ct))!;
    using var second = await Client.PostAsJsonAsync($"/api/templates/{template.Id}/versions", new
    {
      baseVersion = 1,
      definition = Definition(Task("only")),
      @params = new object[] { new { name = "region", required = true } },
    }, Ct);
    Assert.Equal(HttpStatusCode.Created, second.StatusCode);

    await MakeDueAsync(trigger.Id);
    Assert.True(await FireAsync());

    var fire = Assert.Single((await Client.GetFromJsonAsync<TriggerFirePageHttpResponse>($"/api/triggers/{trigger.Id}/fires", Ct))!.Items);
    Assert.Equal(TriggerFireOutcome.Failed, fire.Outcome);
    Assert.Contains("Params.env", fire.Error, StringComparison.Ordinal);
    Assert.Contains("Params.region", fire.Error, StringComparison.Ordinal);
    var after = await Client.GetFromJsonAsync<TriggerHttpResponse>($"/api/triggers/{trigger.Id}", Ct);
    Assert.False(after!.Paused);
    await Client.DeleteAsync($"/api/triggers/{trigger.Id}", Ct);
  }

  [Fact]
  public async Task Archive_and_a_new_trigger_at_once_never_leave_a_trigger_on_an_archived_template()
  {
    for (var round = 0; round < 5; round++)
    {
      var template = await CreateDeployAsync();
      using var archiveClient = Factory.CreateClient();
      using var triggerClient = Factory.CreateClient();

      var archive = archiveClient.DeleteAsync($"/api/templates/{template.Id}", Ct);
      var trigger = triggerClient.PostAsJsonAsync("/api/triggers",
        new { cron = "0 3 * * *", template = new { templateId = template.Id, @params = new Dictionary<string, string> { ["env"] = "prod" } } }, Ct);
      using var archived = await archive;
      using var created = await trigger;

      Assert.True(
        (archived.StatusCode, created.StatusCode) is (HttpStatusCode.NoContent, HttpStatusCode.BadRequest) or (HttpStatusCode.Conflict, HttpStatusCode.Created),
        $"round {round}: archive {archived.StatusCode}, trigger {created.StatusCode}");
      if (created.StatusCode == HttpStatusCode.Created)
      {
        var body = (await created.Content.ReadFromJsonAsync<TriggerHttpResponse>(Ct))!;
        await Client.DeleteAsync($"/api/triggers/{body.Id}", Ct);
      }
    }
  }

  [Fact]
  public async Task A_trigger_whose_template_got_archived_records_the_reason_and_pauses()
  {
    var template = await CreateDeployAsync();
    using var created = await Client.PostAsJsonAsync("/api/triggers",
      new { cron = "* * * * *", template = new { templateId = template.Id, @params = new Dictionary<string, string> { ["env"] = "prod" } } }, Ct);
    var trigger = (await created.Content.ReadFromJsonAsync<TriggerHttpResponse>(Ct))!;
    await using (var scope = Factory.Services.CreateAsyncScope())
    {
      var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
      await db.Templates.Where(t => t.Id == template.Id)
        .ExecuteUpdateAsync(set => set.SetProperty(t => t.ArchivedAt, DateTimeOffset.UtcNow), Ct);
    }

    await MakeDueAsync(trigger.Id);
    Assert.True(await FireAsync());

    var fire = Assert.Single((await Client.GetFromJsonAsync<TriggerFirePageHttpResponse>($"/api/triggers/{trigger.Id}/fires", Ct))!.Items);
    Assert.Equal(TriggerFireOutcome.Failed, fire.Outcome);
    Assert.Contains("archived", fire.Error, StringComparison.Ordinal);
    var after = await Client.GetFromJsonAsync<TriggerHttpResponse>($"/api/triggers/{trigger.Id}", Ct);
    Assert.True(after!.Paused);
    await Client.DeleteAsync($"/api/triggers/{trigger.Id}", Ct);
  }

  private async Task MakeDueAsync(Guid triggerId)
  {
    await using var scope = Factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
    var at = TimeProvider.System.GetUtcNow().AddMinutes(-1);
    var due = new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0, TimeSpan.Zero);
    await db.Triggers.Where(t => t.Id == triggerId).ExecuteUpdateAsync(set => set.SetProperty(t => t.NextFireAt, due), Ct);
  }

  private async Task<bool> FireAsync()
  {
    await using var scope = Factory.Services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<TriggerFirer>().FireNextAsync(Ct);
  }
}
