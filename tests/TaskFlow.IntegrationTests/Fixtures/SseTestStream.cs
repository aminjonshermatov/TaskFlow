using System.Net;
using System.Text;
using System.Text.Json;

namespace TaskFlow.IntegrationTests.Fixtures;

internal sealed record SseEvent(string Type, string Data)
{
  public T Json<T>() => JsonSerializer.Deserialize<T>(Data, JsonSerializerOptions.Web)
    ?? throw new InvalidOperationException($"Event '{Type}' has no data.");
}

internal sealed class SseTestStream : IAsyncDisposable
{
  private readonly HttpResponseMessage _response;
  private readonly StreamReader? _reader;

  private SseTestStream(HttpResponseMessage response, StreamReader? reader)
  {
    _response = response;
    _reader = reader;
  }

  public HttpStatusCode StatusCode => _response.StatusCode;

  public string? ContentType => _response.Content.Headers.ContentType?.MediaType;

  public static async Task<SseTestStream> OpenAsync(HttpClient client, string url, CancellationToken ct)
  {
    var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, url), HttpCompletionOption.ResponseHeadersRead, ct);
    var reader = response.IsSuccessStatusCode
      ? new StreamReader(await response.Content.ReadAsStreamAsync(ct), Encoding.UTF8)
      : null;
    return new SseTestStream(response, reader);
  }

  public async Task<SseEvent?> ReadEventAsync(TimeSpan timeout, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(_reader);
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(timeout);

    string? type = null;
    var data = new StringBuilder();
    while (await _reader.ReadLineAsync(cts.Token) is { } line)
    {
      if (line.Length == 0)
      {
        if (type is not null || data.Length > 0)
        {
          return new SseEvent(type ?? "message", data.ToString());
        }
        continue;
      }

      if (line.StartsWith("event:", StringComparison.Ordinal))
      {
        type = line["event:".Length..].Trim();
      }
      else if (line.StartsWith("data:", StringComparison.Ordinal))
      {
        data.Append(line["data:".Length..].TrimStart());
      }
    }

    return null;
  }

  public async Task<List<SseEvent>> ReadUntilEndAsync(TimeSpan timeout, CancellationToken ct)
  {
    List<SseEvent> events = [];
    while (await ReadEventAsync(timeout, ct) is { } sse)
    {
      events.Add(sse);
      if (sse.Type == "end")
      {
        break;
      }
    }
    return events;
  }

  public async ValueTask DisposeAsync()
  {
    _reader?.Dispose();
    _response.Dispose();
    await Task.CompletedTask;
  }
}
