using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Zelvo.Sdk;

/// <summary>
/// A small client of Zelvo's MCP server (<c>/api/v1/mcp</c>, Streamable HTTP, stateless): the tools
/// the integration's AI agent may use and calling one. Changes wait for a person's approval unless
/// the administrator turned approval off for the tool.
/// </summary>
public sealed class ZelvoMcpClient
{
    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private int _id;

    internal ZelvoMcpClient(HttpClient http, Uri endpoint)
    {
        _http = http;
        _endpoint = endpoint;
    }

    /// <summary>The tools offered to this integration: <c>{ name, description, inputSchema }</c> each.</summary>
    public async Task<JsonArray> ListToolsAsync(CancellationToken cancellationToken = default)
    {
        var result = await CallAsync("tools/list", new JsonObject(), cancellationToken).ConfigureAwait(false);
        return result["tools"] as JsonArray ?? [];
    }

    /// <summary>Calls a tool; the result's <c>content</c> and <c>isError</c> as the server sent them.</summary>
    public Task<JsonObject> CallToolAsync(string name, JsonObject? arguments = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return CallAsync("tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments ?? [] }, cancellationToken);
    }

    private async Task<JsonObject> CallAsync(string method, JsonObject parameters, CancellationToken cancellationToken)
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref _id), ["method"] = method, ["params"] = parameters };
        using var message = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var answer = Parse(text, response.Content.Headers.ContentType?.MediaType);
        if (answer?["error"] is JsonObject error)
        {
            throw new ZelvoApiException(response.StatusCode, "mcp-error", error["message"]?.GetValue<string>(), error.ToJsonString(), new Dictionary<string, string[]>(), text);
        }

        return answer?["result"] as JsonObject ?? [];
    }

    /// <summary>A JSON-RPC answer from JSON or from Server-Sent Events (the last <c>data:</c> message with an id).</summary>
    internal static JsonObject? Parse(string text, string? mediaType)
    {
        if (mediaType is "text/event-stream")
        {
            JsonObject? last = null;
            foreach (var line in text.Split('\n'))
            {
                if (line.StartsWith("data:", StringComparison.Ordinal) && TryParse(line[5..].Trim()) is { } data && data.ContainsKey("id"))
                {
                    last = data;
                }
            }

            return last;
        }

        return TryParse(text);
    }

    private static JsonObject? TryParse(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
