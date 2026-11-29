using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Zelvo.Scripts.Engine;

/// <summary>
/// The runner's <see cref="IScriptHost"/>: every call goes to Zelvo's API at its internal address
/// with the run's token in <c>X-Api-Key</c> and the run's tenant in <c>X-Zelvo-Tenant</c>.
/// <c>zelvo.api</c> reaches <c>/api/v1/…</c> as the script's integration identity; <c>zelvo.http</c>
/// and <c>zelvo.secrets</c> reach the API's internal script endpoints, which check the approved
/// hosts, the outgoing-request policy and the script's own secrets.
/// </summary>
/// <param name="client">An HTTP client whose base address is the API (no redirects followed).</param>
/// <param name="tenant">The run's tenant.</param>
/// <param name="token">The run's token.</param>
public sealed class ApiScriptHost(HttpClient client, string tenant, string token) : IScriptHost
{
    /// <summary>Largest answer body handed to a script (1 MB).</summary>
    public const int MaxBodyBytes = 1024 * 1024;

    /// <summary>The header that carries the run's token.</summary>
    public const string TokenHeader = "X-Api-Key";

    /// <inheritdoc />
    public async Task<string> ApiAsync(string method, string path, string? bodyJson, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(path);
        if (!IsApiPath(path))
        {
            throw new ScriptHostException("path-invalid", "zelvo.api takes a path below /api/v1 that starts with /, for example /incidents?page=1.");
        }

        var verb = method.ToUpperInvariant();
        if (verb is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE"))
        {
            throw new ScriptHostException("method-invalid", "zelvo.api takes GET, POST, PUT, PATCH or DELETE.");
        }

        using var request = Request(new HttpMethod(verb), "api/v1" + path);
        if (bodyJson is not null)
        {
            request.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
        }

        if (ifMatch is { Length: > 0 })
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var body = await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        return new JsonObject
        {
            ["status"] = (int)response.StatusCode,
            ["ok"] = response.IsSuccessStatusCode,
            ["etag"] = response.Headers.ETag?.ToString(),
            ["location"] = response.Headers.Location?.ToString(),
            ["body"] = body,
        }.ToJsonString(ScriptJson.Options);
    }

    /// <inheritdoc />
    public async Task<string> HttpAsync(string requestJson, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, "api/v1/script-runtime/http");
        request.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw Refused(text, "http-refused");
        }

        return text;
    }

    /// <inheritdoc />
    public async Task<string?> SecretAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        using var request = Request(HttpMethod.Get, "api/v1/script-runtime/secrets/" + Uri.EscapeDataString(name));
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw Refused(text, "secret-refused");
        }

        return JsonNode.Parse(text)?["value"]?.GetValue<string>();
    }

    /// <summary>Whether <paramref name="path"/> is a relative API path a script may call.</summary>
    public static bool IsApiPath(string path) =>
        path is { Length: > 1 and <= 2_000 } && path[0] == '/' && path[1] != '/' && !path.Contains("..", StringComparison.Ordinal)
        && !path.Contains('\\', StringComparison.Ordinal) && !path.Contains("://", StringComparison.Ordinal) && !path.Contains('#', StringComparison.Ordinal)
        && path.All(c => c > ' ' && c < 0x7f);

    private HttpRequestMessage Request(HttpMethod method, string relative)
    {
        var request = new HttpRequestMessage(method, new Uri(relative, UriKind.Relative));
        request.Headers.TryAddWithoutValidation(TokenHeader, token);
        request.Headers.TryAddWithoutValidation("X-Zelvo-Tenant", tenant);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private static async Task<JsonNode?> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[MaxBodyBytes + 1];
        var read = 0;
        int n;
        while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false)) > 0)
        {
            read += n;
        }

        if (read > MaxBodyBytes)
        {
            throw new ScriptHostException("answer-too-large", "The API's answer is larger than 1 MB; ask for a smaller page.");
        }

        if (read == 0)
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(buffer, 0, read);
        var type = response.Content.Headers.ContentType?.MediaType;
        if (type is not null && type.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                return JsonValue.Create(text);
            }
        }

        return JsonValue.Create(text);
    }

    private static ScriptHostException Refused(string text, string fallback)
    {
        try
        {
            var problem = JsonNode.Parse(text);
            return new ScriptHostException(problem?["code"]?.GetValue<string>() ?? fallback, problem?["detail"]?.GetValue<string>() ?? problem?["title"]?.GetValue<string>() ?? "The call was refused.");
        }
        catch (JsonException)
        {
            return new ScriptHostException(fallback, "The call was refused.");
        }
    }
}
