using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using TaskFlow.Contracts.Jobs;
using TaskFlow.Contracts.Terminals;
using TaskFlow.Coordinator.Jobs;
using TaskFlow.IntegrationTests.Fixtures;
using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.IntegrationTests.Terminals;

[Collection(InfraCollectionDefinition.Name)]
public sealed class JobTerminalTests(InfraFixture infra) : IAsyncLifetime
{
  private const string Origin = "http://ui.example";

  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

  private CoordinatorFactory? _factory;
  private WebApplicationFactory<JobService>? _coordinator;
  private HttpClient? _client;
  private TerminalWorker? _worker;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private HttpClient Client => _client!;

  public async ValueTask InitializeAsync()
  {
    _factory = await CoordinatorFactory.CreateAsync(infra, Ct);
    _worker = await TerminalWorker.StartAsync(
      infra, _factory.VHost, new Dictionary<string, string?> { ["Terminal:Enabled"] = "true" }, Ct);
    (_coordinator, _client) = StartCoordinator(enabled: true);
  }

  public async ValueTask DisposeAsync()
  {
    _client?.Dispose();
    if (_coordinator is not null)
    {
      await _coordinator.DisposeAsync();
    }
    if (_worker is not null)
    {
      await _worker.DisposeAsync();
    }
    if (_factory is not null)
    {
      await _factory.DisposeAsync();
    }
  }

  [Fact]
  public async Task InputAndOutput_KeepTheirOrder_AndExitClosesTheSession()
  {
    var jobId = await RunJobAsync("exec sleep 300");
    using var terminal = await ConnectAsync(jobId, "?columns=100&rows=30");

    await terminal.TypeAsync("stty -echo; stty size; echo re''ady\r");
    Assert.Contains("30 100", await terminal.UntilAsync("ready\r\n"));
    await terminal.ResizeAsync(77, 22);
    await terminal.TypeAsync("stty size; seq 1 60000; echo do''ne\r");
    var text = await terminal.UntilAsync("done\r\n");
    foreach (var letter in "echo typed-by-letters-строка\r".EnumerateRunes())
    {
      await terminal.TypeAsync(letter.ToString());
    }
    await terminal.UntilAsync("typed-by-letters-строка\r\n");
    await terminal.TypeAsync("exit\r");

    Assert.Contains("22 77\r\n", text);
    Assert.Contains(string.Join("\r\n", Enumerable.Range(1, 60_000)) + "\r\n", text);
    Assert.Equal((WebSocketCloseStatus.NormalClosure, "shell-exited"), await terminal.UntilClosedAsync());
    var job = await GetJobAsync(Client, jobId);
    Assert.True(job.GetProperty("terminalEnabled").GetBoolean());
    Assert.Equal("running", job.GetProperty("status").GetString());
    await WaitUntilAsync(async () =>
      (await GetJobAsync(Client, jobId)).GetProperty("attempts")[0].GetProperty("terminalOpenedAt").ValueKind == JsonValueKind.String);
    await AssertNoTraceOfSessionsAsync();
    await CancelAsync(jobId);
  }

  [Fact]
  public async Task EndOfTheAttempt_ClosesTheSession()
  {
    var natural = await RunJobAsync("until [ -e stop ]; do sleep 0.1; done");
    using var first = await ConnectAsync(natural);
    await first.TypeAsync("touch stop; sleep 300\r");

    var canceled = await RunJobAsync("exec sleep 300");
    using var second = await ConnectAsync(canceled);
    await second.TypeAsync("echo re''ady\r");
    await second.UntilAsync("ready");
    await CancelAsync(canceled);

    Assert.Equal((WebSocketCloseStatus.NormalClosure, "attempt-finished"), await first.UntilClosedAsync());
    Assert.Equal((WebSocketCloseStatus.NormalClosure, "attempt-finished"), await second.UntilClosedAsync());
    await WaitForStatusAsync(natural, "succeeded");
    await AssertNoTraceOfSessionsAsync();
  }

  [Fact]
  public async Task HeldSandbox_OpensInATerminal_UntilItIsReleased()
  {
    var jobId = await SubmitAsync("echo evidence > note.txt; exit 7", holdMinutes: 15);
    await WaitForStatusAsync(jobId, "failed");
    var attempt = (await GetJobAsync(Client, jobId)).GetProperty("attempts")[0];
    Assert.Equal(7, attempt.GetProperty("exitCode").GetInt32());
    Assert.InRange(attempt.GetProperty("sandboxHeldUntil").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(14), DateTimeOffset.UtcNow.AddMinutes(15));

    using var terminal = await ConnectAsync(jobId);
    await terminal.TypeAsync("cat note.txt; echo re''ady\r");
    Assert.Contains("evidence", await terminal.UntilAsync("ready\r\n"));
    Assert.Equal(HttpStatusCode.Accepted, await ReleaseAsync(jobId));

    Assert.Equal((WebSocketCloseStatus.NormalClosure, "attempt-finished"), await terminal.UntilClosedAsync());
    await WaitUntilAsync(() => IsReleasedAsync(jobId));
    Assert.Equal(HttpStatusCode.Conflict, await ReleaseAsync(jobId));
    Assert.Equal(HttpStatusCode.Conflict, await RefusalAsync(Client, jobId, Origin));
    Assert.Equal(HttpStatusCode.NotFound, await ReleaseAsync(Guid.CreateVersion7()));
  }

  [Fact]
  public async Task PausedJob_StaysRunning_OpensInATerminal_AndGoesOn()
  {
    var jobId = await RunJobAsync("until [ -e stop ]; do sleep 0.05; done; echo gone > note.txt");
    using var terminal = await ConnectAsync(jobId);
    await terminal.TypeAsync("echo re''ady\r");
    await terminal.UntilAsync("ready\r\n");

    Assert.Equal(HttpStatusCode.Accepted, await PostAsync(jobId, "pause"));
    await WaitUntilAsync(() => IsPausedAsync(jobId));
    Assert.Equal(HttpStatusCode.Accepted, await PostAsync(jobId, "pause"));
    await terminal.TypeAsync("touch stop; sleep 0.5; ls no* || echo st''ill\r");
    await terminal.UntilAsync("still\r\n");
    Assert.Equal("running", (await GetJobAsync(Client, jobId)).GetProperty("status").GetString());

    Assert.Equal(HttpStatusCode.Accepted, await PostAsync(jobId, "resume"));
    await WaitForStatusAsync(jobId, "succeeded");
    Assert.False(await IsPausedAsync(jobId));
    Assert.Equal(HttpStatusCode.Conflict, await PostAsync(jobId, "pause"));
    Assert.Equal(HttpStatusCode.Conflict, await PostAsync(jobId, "resume"));
    Assert.Equal(HttpStatusCode.NotFound, await PostAsync(Guid.CreateVersion7(), "pause"));
  }

  [Fact]
  public async Task PauseThatUsedUpTheLimit_IsRefused()
  {
    var jobId = await RunJobAsync("exec sleep 300");
    await using (var scope = _coordinator!.Services.CreateAsyncScope())
    {
      await scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>().Set<JobAttempt>()
        .Where(attempt => attempt.JobId == jobId)
        .ExecuteUpdateAsync(set => set.SetProperty(attempt => attempt.PausedSeconds, JobLimits.PauseSecondsMax), Ct);
    }

    Assert.Equal(HttpStatusCode.Conflict, await PostAsync(jobId, "pause"));
    await CancelAsync(jobId);
  }

  [Fact]
  public async Task HeldSandbox_IsRemovedByAManualRetry()
  {
    var jobId = await SubmitAsync("exit 1", holdMinutes: 15);
    await WaitForStatusAsync(jobId, "failed");

    using var retry = await Client.PostAsJsonAsync($"/api/jobs/{jobId}/retry", new { attempt = 1 }, Ct);
    Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);

    await WaitUntilAsync(() => IsReleasedAsync(jobId));
    await WaitUntilAsync(async () => (await GetJobAsync(Client, jobId)).GetProperty("attempts") is var attempts
      && attempts.GetArrayLength() == 2 && attempts[1].GetProperty("sandboxHeldUntil").ValueKind == JsonValueKind.String);
  }

  [Fact]
  public async Task ClosedBrowser_ClosesTheShell_WhetherItSaysGoodbyeOrNot()
  {
    var jobId = await RunJobAsync("exec sleep 300");
    using var polite = await ConnectAsync(jobId);
    var rude = await ConnectAsync(jobId);
    using var watcher = await ConnectAsync(jobId);
    await polite.TypeAsync("exec sleep 1001\r");
    await rude.TypeAsync("exec sleep 1002\r");
    await watcher.TypeAsync("PS1=; stty -echo; until [ $(pgrep -c -f 'sleep 100[12]') = 2 ]; do sleep 0.1; done; echo bo''th\r");
    await watcher.UntilAsync("both\r\n");

    await polite.CloseAsync();
    rude.Dispose();

    await watcher.TypeAsync("while pgrep -f 'sleep 100[12]' >/dev/null; do sleep 0.1; done; echo go''ne\r");
    await watcher.UntilAsync("gone\r\n");
    await CancelAsync(jobId);
  }

  [Fact]
  public async Task ClientThatDoesNotRead_StopsTheTerminal_NotTheCommand()
  {
    var jobId = await RunJobAsync("sleep 4; echo finished");
    using var terminal = await ConnectAsync(jobId);

    await terminal.TypeAsync("yes\r");

    await WaitForStatusAsync(jobId, "succeeded");
    await AssertNoTraceOfSessionsAsync();
  }

  [Fact]
  public async Task OutputWithoutAcknowledgements_StopsAtTheWindow()
  {
    var jobId = await RunJobAsync("exec sleep 300");
    using var terminal = await ConnectAsync(jobId, acknowledges: false);

    await terminal.TypeAsync("yes\r");
    await terminal.ReadUntilSilentAsync(TimeSpan.FromSeconds(2));

    Assert.InRange(
      terminal.Received, TerminalLimits.OutputWindowBytes - TerminalLimits.MaxChunkBytes, TerminalLimits.OutputWindowBytes);
    await CancelAsync(jobId);
  }

  [Fact]
  public async Task FifthSession_IsRefused_AndAFreedPlaceIsUsedAgain()
  {
    var jobId = await RunJobAsync("exec sleep 300");
    List<TerminalClient> open = [];
    for (var i = 0; i < 4; i++)
    {
      var terminal = await ConnectAsync(jobId);
      open.Add(terminal);
      await terminal.TypeAsync("echo re''ady\r");
      await terminal.UntilAsync("ready");
    }

    using var fifth = await ConnectAsync(jobId);
    Assert.Equal((WebSocketCloseStatus.PolicyViolation, "limit-reached"), await fifth.UntilClosedAsync());
    await open[0].TypeAsync("exit\r");
    await open[0].UntilClosedAsync();
    using var next = await ConnectAsync(jobId);
    await next.TypeAsync("echo ag''ain\r");
    await next.UntilAsync("again");

    open.ForEach(terminal => terminal.Dispose());
    await CancelAsync(jobId);
  }

  [Theory]
  [InlineData("not json")]
  [InlineData("""{"type":"resize","columns":0,"rows":10}""")]
  [InlineData("""{"type":"unknown"}""")]
  [InlineData("""{"type":"ack","offset":1000000}""")]
  [InlineData("""{"type":"ack","offset":0}""")]
  public async Task InvalidControlMessage_ClosesTheSession(string message)
  {
    var jobId = await RunJobAsync("exec sleep 300");
    using var terminal = await ConnectAsync(jobId);

    await terminal.SendTextAsync(message);

    Assert.Equal((WebSocketCloseStatus.InvalidPayloadData, "invalid-message"), await terminal.UntilClosedAsync());
    await CancelAsync(jobId);
  }

  [Fact]
  public async Task Traces_HaveTheOpening_AndNoSessionMessages()
  {
    var jobId = await RunJobAsync("exec sleep 300");
    using var spans = new TerminalSpans();
    using var terminal = await ConnectAsync(jobId);

    await terminal.ResizeAsync(90, 20);
    await terminal.TypeAsync("seq 1 50000; echo do''ne; exit\r");
    await terminal.UntilAsync("done\r\n");
    await terminal.UntilClosedAsync();

    Assert.Equal((await spans.SentAsync<OpenTerminal>(Ct)).TraceId, (await spans.SentAsync<AttemptTerminalOpened>(Ct)).TraceId);
    await AssertNoTraceOfSessionsAsync();
    Assert.Empty(spans.OfSessionMessages);
    await CancelAsync(jobId);
  }

  [Fact]
  public async Task Refusals()
  {
    var jobId = await RunJobAsync("exec sleep 300");

    Assert.Equal(HttpStatusCode.Forbidden, await RefusalAsync(Client, jobId, "http://evil.example"));
    Assert.Equal(HttpStatusCode.Forbidden, await RefusalAsync(Client, jobId, origin: null));
    Assert.Equal(HttpStatusCode.Forbidden, await RefusalAsync(Client, jobId, "null"));
    Assert.Equal(HttpStatusCode.Forbidden, await RefusalAsync(Client, jobId, Client.BaseAddress!.GetLeftPart(UriPartial.Authority)));
    Assert.Equal(HttpStatusCode.NotFound, await RefusalAsync(Client, Guid.CreateVersion7(), Origin));
    using (var plain = new HttpRequestMessage(HttpMethod.Get, $"/api/jobs/{jobId}/terminal"))
    {
      plain.Headers.Add("Origin", Origin);
      using var response = await Client.SendAsync(plain, Ct);
      Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    await CancelAsync(jobId);
    Assert.Equal(HttpStatusCode.Conflict, await RefusalAsync(Client, jobId, Origin));

    var (disabled, client) = StartCoordinator(enabled: false);
    await using (disabled)
    using (client)
    {
      Assert.Equal(HttpStatusCode.NotFound, await RefusalAsync(client, jobId, Origin));
      Assert.False((await GetJobAsync(client, jobId)).GetProperty("terminalEnabled").GetBoolean());
    }
  }

  private (WebApplicationFactory<JobService>, HttpClient) StartCoordinator(bool enabled)
  {
    var coordinator = _factory!.WithWebHostBuilder(builder => builder
      .UseSetting("urls", "http://127.0.0.1:0")
      .UseSetting("Terminal:Enabled", enabled.ToString())
      .UseSetting("Terminal:AllowedOrigins:0", Origin));
    coordinator.UseKestrel();
    coordinator.StartServer();
    return (coordinator, coordinator.CreateClient());
  }

  private async Task<HttpStatusCode> PostAsync(Guid jobId, string action)
  {
    using var response = await Client.PostAsync($"/api/jobs/{jobId}/{action}", content: null, Ct);
    return response.StatusCode;
  }

  private async Task<bool> IsPausedAsync(Guid jobId) =>
    (await GetJobAsync(Client, jobId)).GetProperty("attempts")[0].GetProperty("pausedUntil").ValueKind == JsonValueKind.String;

  private async Task<HttpStatusCode> ReleaseAsync(Guid jobId)
  {
    using var response = await Client.PostAsync($"/api/jobs/{jobId}/release-sandbox", content: null, Ct);
    return response.StatusCode;
  }

  private async Task<bool> IsReleasedAsync(Guid jobId) =>
    (await GetJobAsync(Client, jobId)).GetProperty("attempts")[0].GetProperty("sandboxReleasedAt").ValueKind == JsonValueKind.String;

  private async Task<Guid> RunJobAsync(string command)
  {
    var jobId = await SubmitAsync(command);
    await WaitForStatusAsync(jobId, "running");
    return jobId;
  }

  private async Task<Guid> SubmitAsync(string command, int? holdMinutes = null)
  {
    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/jobs")
    {
      Content = JsonContent.Create(new { command, timeoutSeconds = 120, holdMinutes }),
    };
    request.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
    using var response = await Client.SendAsync(request, Ct);
    response.EnsureSuccessStatusCode();
    return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
  }

  private async Task CancelAsync(Guid jobId)
  {
    using var response = await Client.PostAsync($"/api/jobs/{jobId}/cancel", content: null, Ct);
    response.EnsureSuccessStatusCode();
    await WaitForStatusAsync(jobId, "canceled");
  }

  private static Task<JsonElement> GetJobAsync(HttpClient client, Guid jobId) =>
    client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}", Ct);

  private Task WaitForStatusAsync(Guid jobId, string status) =>
    WaitUntilAsync(async () => (await GetJobAsync(Client, jobId)).GetProperty("status").GetString() == status);

  private async Task AssertNoTraceOfSessionsAsync()
  {
    await WaitUntilAsync(async () => !(await infra.ListQueuesAsync(_factory!.VHost, Ct))
      .Any(queue => queue.StartsWith(TerminalQueues.Prefix, StringComparison.Ordinal)));
    using var health = await Client.GetAsync("/healthz/ready", Ct);
    Assert.Equal(HttpStatusCode.OK, health.StatusCode);
  }

  private static async Task WaitUntilAsync(Func<Task<bool>> condition)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
    timeout.CancelAfter(WaitTimeout);
    while (!await condition())
    {
      await Task.Delay(50, timeout.Token);
    }
  }

  private async Task<TerminalClient> ConnectAsync(Guid jobId, string query = "", bool acknowledges = true)
  {
    var socket = CreateSocket(Origin);
    await socket.ConnectAsync(TerminalUri(Client, jobId, query), Ct);
    return new TerminalClient(socket) { Acknowledges = acknowledges };
  }

  private static async Task<HttpStatusCode> RefusalAsync(HttpClient client, Guid jobId, string? origin)
  {
    using var socket = CreateSocket(origin);
    await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(TerminalUri(client, jobId, ""), Ct));
    return socket.HttpStatusCode;
  }

  private static ClientWebSocket CreateSocket(string? origin)
  {
    var socket = new ClientWebSocket();
    socket.Options.CollectHttpResponseDetails = true;
    if (origin is not null)
    {
      socket.Options.SetRequestHeader("Origin", origin);
    }
    return socket;
  }

  private static Uri TerminalUri(HttpClient client, Guid jobId, string query) =>
    new UriBuilder(new Uri(client.BaseAddress!, $"/api/jobs/{jobId}/terminal")) { Scheme = "ws", Query = query }.Uri;

  private sealed class TerminalClient(ClientWebSocket socket) : IDisposable
  {
    private const int AckEveryBytes = 64 * 1024;

    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private readonly StringBuilder _text = new();
    private readonly byte[] _buffer = new byte[32 * 1024];
    private long _received;
    private long _acknowledged;

    public bool Acknowledges { get; init; } = true;

    public long Received => _received;

    public async Task ReadUntilSilentAsync(TimeSpan silence)
    {
      Task<bool> reading;
      while (await Task.WhenAny(reading = ReadAsync(Ct), Task.Delay(silence, Ct)) == reading)
      {
        Assert.True(await reading);
      }
    }

    public Task TypeAsync(string text) =>
      socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Binary, endOfMessage: true, Ct);

    public Task ResizeAsync(int columns, int rows) =>
      SendTextAsync($$"""{"type":"resize","columns":{{columns}},"rows":{{rows}}}""");

    public Task SendTextAsync(string text) =>
      socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, Ct);

    public Task CloseAsync() => socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, Ct);

    public async Task<string> UntilAsync(string expected)
    {
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      timeout.CancelAfter(WaitTimeout);
      var from = 0;
      int found;
      while ((found = _text.ToString(from, _text.Length - from).IndexOf(expected, StringComparison.Ordinal)) < 0)
      {
        from = Math.Max(0, _text.Length - expected.Length);
        Assert.True(await ReadAsync(timeout.Token), $"Closed ({socket.CloseStatusDescription}) before '{expected}': {_text}");
      }
      var end = from + found + expected.Length;
      var text = _text.ToString(0, end);
      _text.Remove(0, end);
      return text;
    }

    public async Task<(WebSocketCloseStatus?, string?)> UntilClosedAsync()
    {
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      timeout.CancelAfter(WaitTimeout);
      while (await ReadAsync(timeout.Token))
      {
      }
      await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
      return (socket.CloseStatus, socket.CloseStatusDescription);
    }

    public void Dispose() => socket.Dispose();

    private async Task<bool> ReadAsync(CancellationToken ct)
    {
      var received = await socket.ReceiveAsync(_buffer, ct);
      var chars = new char[received.Count + 1];
      _text.Append(chars, 0, _decoder.GetChars(_buffer, 0, received.Count, chars, 0));
      _received += received.Count;
      if (Acknowledges && received.EndOfMessage && _received - _acknowledged >= AckEveryBytes)
      {
        _acknowledged = _received;
        await SendTextAsync($$"""{"type":"ack","offset":{{_received}}}""");
      }
      return received.MessageType != WebSocketMessageType.Close;
    }
  }
}
