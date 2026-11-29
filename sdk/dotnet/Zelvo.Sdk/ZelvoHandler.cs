using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Zelvo.Sdk;

/// <summary>
/// Zelvo's handler under the generated client and the MCP client: signs every request in (API key
/// or a client-credentials token, refreshed before it expires and once more after a 401), names the
/// tenant, sends requests refused with 429 (or 503 with Retry-After) again after the API's
/// Retry-After or RateLimit-Reset (else 1, 2, 4 … seconds), and turns every other refusal into a
/// <see cref="ZelvoApiException"/> with the problem details' code.
/// </summary>
internal sealed class ZelvoHandler(ZelvoClientOptions options, ClientCredentialsTokens? tokens) : DelegatingHandler
{
    /// <summary>The API key header.</summary>
    public const string ApiKeyHeader = "X-Api-Key";

    /// <summary>The tenant header.</summary>
    public const string TenantHeader = "X-Zelvo-Tenant";

    /// <summary>Waits before retry n when the API names none (testable).</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Buffered once, so a retry can send the same body again.
        var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var contentHeaders = request.Content?.Headers.ToList();
        var refreshed = false;
        for (var attempt = 0; ; attempt++)
        {
            // The first attempt sends the caller's message; later ones send copies, disposed here.
            var message = await PrepareAsync(request, body, contentHeaders, attempt > 0, cancellationToken).ConfigureAwait(false);
            HttpResponseMessage response;
            try
            {
                response = await base.SendAsync(message, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (!ReferenceEquals(message, request))
                {
                    message.Dispose();
                }
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && tokens is not null && !refreshed)
            {
                refreshed = true;
                tokens.Invalidate();
                response.Dispose();
                attempt--;
                continue;
            }

            if (Retryable(response) && attempt < options.MaxRetries)
            {
                var wait = RetryDelay(response, attempt, options.MaxRetryDelay);
                response.Dispose();
                await Delay(wait, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotModified)
            {
                throw await ZelvoApiException.FromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            }

            return response;
        }
    }

    private async Task<HttpRequestMessage> PrepareAsync(HttpRequestMessage original, byte[]? body, List<KeyValuePair<string, IEnumerable<string>>>? contentHeaders, bool copy,
        CancellationToken cancellationToken)
    {
        var message = original;
        if (copy)
        {
            message = new HttpRequestMessage(original.Method, original.RequestUri) { Version = original.Version };
            foreach (var header in original.Headers)
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            foreach (var option in original.Options)
            {
                ((IDictionary<string, object?>)message.Options)[option.Key] = option.Value;
            }
        }

        if (body is not null)
        {
            message.Content = new ByteArrayContent(body);
            foreach (var header in contentHeaders ?? [])
            {
                message.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        message.Headers.Remove(ApiKeyHeader);
        message.Headers.Authorization = null;
        if (options.ApiKey is { } key)
        {
            message.Headers.TryAddWithoutValidation(ApiKeyHeader, key);
        }
        else if (tokens is not null)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetAsync(cancellationToken).ConfigureAwait(false));
        }

        if (options.Tenant is { Length: > 0 } tenant && !message.Headers.Contains(TenantHeader))
        {
            message.Headers.TryAddWithoutValidation(TenantHeader, tenant);
        }

        return message;
    }

    private static bool Retryable(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.TooManyRequests || (response.StatusCode == HttpStatusCode.ServiceUnavailable && response.Headers.RetryAfter is not null);

    /// <summary>How long to wait before sending again.</summary>
    internal static TimeSpan RetryDelay(HttpResponseMessage response, int attempt, TimeSpan max)
    {
        TimeSpan? named = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - DateTimeOffset.UtcNow,
            _ => null,
        };
        if (named is null && response.Headers.TryGetValues("RateLimit-Reset", out var values)
            && int.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            named = TimeSpan.FromSeconds(seconds);
        }

        var wait = named ?? TimeSpan.FromSeconds(Math.Pow(2, attempt));
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait > max ? max : wait;
    }
}

/// <summary>Client-credentials access tokens, fetched when needed and kept until a minute before they expire.</summary>
internal sealed class ClientCredentialsTokens(ZelvoClientCredentials credentials, HttpClient http) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expires;

    public async Task<string> GetAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_token is not null && DateTimeOffset.UtcNow < _expires)
            {
                return _token;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, credentials.TokenUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = credentials.ClientId,
                    ["client_secret"] = credentials.ClientSecret,
                }),
            };
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw await ZelvoApiException.FromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            }

            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            _token = json.RootElement.GetProperty("access_token").GetString() ?? throw new InvalidOperationException("The token endpoint sent no access token.");
            var lifetime = json.RootElement.TryGetProperty("expires_in", out var expiresIn) && expiresIn.TryGetInt32(out var s) ? s : 300;
            _expires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(10, lifetime - 60));
            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Invalidate() => _token = null;

    public void Dispose()
    {
        _lock.Dispose();
        http.Dispose();
    }
}
