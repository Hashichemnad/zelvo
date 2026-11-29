using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Integrations;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Integrations;
using Zelvo.Data.Scripts;
using Zelvo.Integrations;
using Zelvo.Scripts;
using Zelvo.Secrets;

namespace Zelvo.Api.Scripts;

/// <summary>
/// What the script runner calls on a script's behalf (task X1; decision 2): <c>zelvo.http</c> to the
/// hosts approved for the script's running version, through the outgoing-request policy, and
/// <c>zelvo.secrets</c>. Only a script run's own token is accepted, and the proxy never routes
/// <c>/api/v1/script-runtime</c> (internal network only). Excluded from the OpenAPI document.
/// </summary>
internal static class ScriptRuntimeEndpoints
{
    /// <summary>Largest request and answer body (1 MB).</summary>
    public const int MaxBodyBytes = 1024 * 1024;

    private static readonly HashSet<string> ForbiddenHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "host", "content-length", "connection", "transfer-encoding", "keep-alive", "upgrade", "te", "trailer", "expect",
        "proxy-authorization", "proxy-connection", "x-forwarded-for", "x-forwarded-host", "x-forwarded-proto", "forwarded",
    };

    private static readonly string[] AnswerHeaders = ["content-type", "location", "etag", "last-modified", "retry-after", "x-request-id"];

    public static RouteGroupBuilder MapScriptRuntimeEndpoints(this RouteGroupBuilder group)
    {
        var runtime = group.MapGroup("/script-runtime").RequireTenant().ExcludeFromDescription();
        runtime.MapPost("/http", HttpAsync);
        runtime.MapGet("/secrets/{name}", SecretAsync);
        return group;
    }

    /// <summary>The running run of the calling script, or null when the caller is not one.</summary>
    private static async Task<(ScriptRun Run, ScriptVersion Version)?> RunAsync(HttpContext http, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        if (http.User.FindFirstValue(ApiClientClaims.ScriptRun) is not { } value || !Guid.TryParse(value, out var id))
        {
            return null;
        }

        var run = await db.ScriptRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.Status == ScriptRunStatus.Running, cancellationToken);
        var version = run?.VersionId is { } versionId ? await db.ScriptVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId, cancellationToken) : null;
        return run is null || version is null ? null : (run, version);
    }

    private static IResult Refused(int status, string code, string title) => ApiProblem.Create(status, code, title);

    internal static async Task<IResult> HttpAsync(HttpContext http, ScriptHttpRequest request, ZelvoDbContext db, ScriptHttpClient client, IAuditLog audit,
        CancellationToken cancellationToken)
    {
        if (await RunAsync(http, db, cancellationToken) is not var (run, version))
        {
            return Refused(StatusCodes.Status403Forbidden, "not-a-script-run", "Only a running script may call this.");
        }

        var method = (request.Method ?? "GET").ToUpperInvariant();
        if (method is not ("GET" or "HEAD" or "POST" or "PUT" or "PATCH" or "DELETE"))
        {
            return Refused(StatusCodes.Status400BadRequest, "method-invalid", "zelvo.http takes GET, HEAD, POST, PUT, PATCH or DELETE.");
        }

        if (run.DryRun && method is not ("GET" or "HEAD"))
        {
            return Refused(StatusCodes.Status403Forbidden, "script-dry-run", "A test run may only read: zelvo.http allows GET and HEAD.");
        }

        if (client.Policy.CheckUrl(request.Url, out var url) is { } urlProblem || url is null)
        {
            return Refused(StatusCodes.Status403Forbidden, "url-not-allowed", $"The address is not allowed ({client.Policy.CheckUrl(request.Url, out _) ?? "url-invalid"}).");
        }

        var host = url.IsDefaultPort ? url.IdnHost.ToLowerInvariant() : $"{url.IdnHost.ToLowerInvariant()}:{url.Port}";
        if (!version.Hosts.Contains(host, StringComparer.Ordinal))
        {
            return Refused(StatusCodes.Status403Forbidden, "host-not-approved", $"{host} is not an approved host of this script.");
        }

        var headers = request.Headers ?? [];
        if (headers.Count > 30 || headers.Any(h => string.IsNullOrWhiteSpace(h.Key) || ForbiddenHeaders.Contains(h.Key) || h.Key.StartsWith("proxy-", StringComparison.OrdinalIgnoreCase)
            || h.Key.Any(c => c <= ' ' || c >= 0x7f || c == ':') || h.Value is null || h.Value.Length > 8_192 || h.Value.Any(c => c is '\r' or '\n')))
        {
            return Refused(StatusCodes.Status400BadRequest, "headers-invalid", "Up to 30 headers, without Host, Content-Length, connection or proxy headers, or line breaks.");
        }

        if (request.Body is { } body && Encoding.UTF8.GetByteCount(body) > MaxBodyBytes)
        {
            return Refused(StatusCodes.Status400BadRequest, "body-too-large", "The body is larger than 1 MB.");
        }

        using var message = new HttpRequestMessage(new HttpMethod(method), url);
        string? contentType = null;
        foreach (var (name, value) in headers)
        {
            if (name.Equals("content-type", StringComparison.OrdinalIgnoreCase))
            {
                contentType = value;
                continue;
            }

            message.Headers.TryAddWithoutValidation(name, value);
        }

        if (request.Body is not null && method is not ("GET" or "HEAD"))
        {
            message.Content = new StringContent(request.Body, Encoding.UTF8);
            message.Content.Headers.ContentType = MediaTypeHeaderValue.TryParse(contentType ?? "application/json", out var type) ? type : new MediaTypeHeaderValue("application/json");
        }

        var remaining = (run.TokenExpiresAt ?? DateTimeOffset.UtcNow) - DateTimeOffset.UtcNow;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(remaining > TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1));
        var watch = Stopwatch.StartNew();
        int? status = null;
        string? answer = null;
        string? error = null;
        JsonObject? answerHeaders = null;
        try
        {
            using var response = await client.Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            status = (int)response.StatusCode;
            answer = await ReadAsync(response, timeout.Token);
            answerHeaders = [];
            foreach (var name in AnswerHeaders)
            {
                if (response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values))
                {
                    answerHeaders[name] = string.Join(", ", values);
                }
            }
        }
        catch (OutboundRequestBlockedException blocked)
        {
            error = $"{blocked.Code}: {blocked.Message}";
        }
        catch (InvalidDataException)
        {
            error = "answer-too-large: The answer is larger than 1 MB.";
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            error = timeout.IsCancellationRequested ? "timeout: The other system did not answer in time." : "unreachable: The other system could not be reached.";
        }

        db.IntegrationLog.Add(new IntegrationLogEntry
        {
            TenantId = run.TenantId,
            OccurredAt = DateTimeOffset.UtcNow,
            Direction = IntegrationDirection.Outgoing,
            EventType = "script.http",
            Method = method,
            Target = Shorten(url.GetLeftPart(UriPartial.Path) + PersonalDataMasker.MaskQueryString(url.Query), IntegrationLogEntry.TargetMaxLength),
            StatusCode = status,
            DurationMs = (int)watch.ElapsedMilliseconds,
            RequestBody = PersonalDataMasker.MaskBody(request.Body, contentType ?? "application/json", IntegrationLogEntry.BodyMaxLength),
            ResponseBody = PersonalDataMasker.MaskBody(answer, answerHeaders?["content-type"]?.GetValue<string>(), IntegrationLogEntry.BodyMaxLength),
            Error = error is null ? null : Shorten(PersonalDataMasker.MaskText(error), IntegrationLogEntry.ErrorMaxLength),
            CorrelationId = Activity.Current?.TraceId.ToString(),
        });
        await db.SaveChangesAsync(cancellationToken);

        if (error is not null)
        {
            var code = error.Split(':')[0];
            return Refused(StatusCodes.Status502BadGateway, code, error[(code.Length + 1)..].Trim());
        }

        return TypedResults.Ok(new JsonObject
        {
            ["status"] = status,
            ["ok"] = status is >= 200 and < 300,
            ["headers"] = answerHeaders,
            ["body"] = answer,
        });
    }

    internal static async Task<IResult> SecretAsync(string name, HttpContext http, ZelvoDbContext db, ISecretProtector secrets, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (await RunAsync(http, db, cancellationToken) is not var (run, _))
        {
            return Refused(StatusCodes.Status403Forbidden, "not-a-script-run", "Only a running script may call this.");
        }

        var secret = await db.ScriptSecrets.AsNoTracking().SingleOrDefaultAsync(s => s.ScriptId == run.ScriptId && s.Name == name, cancellationToken);
        if (secret is null)
        {
            return Refused(StatusCodes.Status404NotFound, "secret-not-found", "The script has no secret of this name.");
        }

        try
        {
            var value = await secrets.UnprotectAsync(ScriptEndpoints.SecretPurpose(run.ScriptId, secret.Id), secret.Value, cancellationToken);
            audit.Add(AuditCategory.Security, "scripts.secret.read", "script", run.ScriptId.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = name,
                ["runId"] = run.Id.ToString(),
            });
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(new { value });
        }
        catch (SecretDecryptionException)
        {
            return Refused(StatusCodes.Status409Conflict, "secret-unreadable", "The stored secret cannot be decrypted; set it again.");
        }
    }

    private static async Task<string> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[MaxBodyBytes + 1];
        var read = 0;
        int n;
        while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken)) > 0)
        {
            read += n;
        }

        if (read > MaxBodyBytes)
        {
            throw new InvalidDataException("The answer is larger than 1 MB.");
        }

        return Encoding.UTF8.GetString(buffer, 0, read);
    }

    private static string Shorten(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>A <c>zelvo.http</c> request.</summary>
public sealed class ScriptHttpRequest
{
    /// <summary>GET, HEAD, POST, PUT, PATCH or DELETE.</summary>
    public string? Method { get; init; }

    /// <summary>The address (HTTPS, on an approved host).</summary>
    public string? Url { get; init; }

    /// <summary>Headers.</summary>
    public Dictionary<string, string>? Headers { get; init; }

    /// <summary>The body, as text.</summary>
    public string? Body { get; init; }
}

/// <summary>
/// The HTTP client of <c>zelvo.http</c>: the outgoing-request policy (HTTPS only, no internal
/// addresses unless the operator allows them in <c>Scripts:Network</c>, checked after DNS), no
/// redirects (a redirect could leave the approved host), no cookies.
/// </summary>
internal sealed class ScriptHttpClient : IDisposable
{
    public ScriptHttpClient(ScriptOptions options)
    {
        Policy = new OutboundAddressPolicy(options.Network);
        Http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = (context, token) => Policy.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, token),
        })
        {
            Timeout = TimeSpan.FromSeconds(Zelvo.Scripts.Engine.ScriptLimits.MaxTimeoutMs / 1000 + 5),
        };
    }

    public OutboundAddressPolicy Policy { get; init; }

    public HttpClient Http { get; }

    public void Dispose() => Http.Dispose();
}

/// <summary>
/// Task X1: a test run changes nothing. Requests signed in with a dry run's token may only read
/// (GET, HEAD, OPTIONS); anything else is refused with 403 <c>script-dry-run</c>.
/// </summary>
internal sealed class ScriptDryRunMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (context.User.FindFirstValue(ApiClientClaims.DryRun) == "true" && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
            && !HttpMethods.IsOptions(context.Request.Method) && !context.Request.Path.StartsWithSegments("/api/v1/script-runtime", StringComparison.OrdinalIgnoreCase))
        {
            return ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, "script-dry-run", "A test run changes nothing: the API refuses this change.");
        }

        return next(context);
    }
}
