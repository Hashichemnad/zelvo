using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Microsoft.Kiota.Http.HttpClientLibrary.Middleware;
using Zelvo.Sdk.Generated;
using Zelvo.Sdk.Generated.Api.V1;

namespace Zelvo.Sdk;

/// <summary>OAuth 2.0 client credentials of an integration (Settings → Integrations → OAuth client).</summary>
/// <param name="TokenUrl">The tenant realm's token endpoint (shown in Settings → Integrations).</param>
/// <param name="ClientId">The client id (<c>zelvo-int-…</c>).</param>
/// <param name="ClientSecret">The client secret.</param>
public sealed record ZelvoClientCredentials(Uri TokenUrl, string ClientId, string ClientSecret);

/// <summary>How to reach and sign in to a Zelvo installation.</summary>
public sealed class ZelvoClientOptions
{
    /// <summary>The installation's address, for example <c>https://servicedesk.example.ae</c>.</summary>
    public required Uri BaseUrl { get; init; }

    /// <summary>The tenant's slug, sent as <c>X-Zelvo-Tenant</c>; leave empty for the installation's default tenant or its own host.</summary>
    public string? Tenant { get; init; }

    /// <summary>An API key (<c>zvk_…</c>), sent as <c>X-Api-Key</c>.</summary>
    public string? ApiKey { get; init; }

    /// <summary>OAuth client credentials, instead of an API key.</summary>
    public ZelvoClientCredentials? ClientCredentials { get; init; }

    /// <summary>How often a request refused with 429 (or 503 with Retry-After) is sent again (default 3).</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>The longest wait between retries (default 60 seconds).</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Timeout of one request (default 100 seconds).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(100);

    /// <summary>Tests and special networks: the innermost handler (a <see cref="SocketsHttpHandler"/> without redirects by default).</summary>
    public HttpMessageHandler? InnerHandler { get; init; }
}

/// <summary>
/// The Zelvo SDK's entry point (task X2): the generated client of the REST API behind Zelvo's own
/// handler (sign-in, tenant header, retries with back-off, problem details as
/// <see cref="ZelvoApiException"/>), and the MCP client.
/// </summary>
/// <example>
/// <code>
/// using var zelvo = ZelvoClient.Create(new() { BaseUrl = new("https://servicedesk.example.ae"), ApiKey = key });
/// var incidents = await zelvo.V1.Incidents.GetAsync();
/// </code>
/// </example>
public sealed class ZelvoClient : IDisposable
{
    private readonly HttpClient _http;

    private ZelvoClient(HttpClient http, ZelvoApiClient api, Uri baseUrl)
    {
        _http = http;
        Api = api;
        Mcp = new ZelvoMcpClient(http, new Uri(baseUrl, "api/v1/mcp"));
    }

    /// <summary>The generated client: every operation of the REST API.</summary>
    public ZelvoApiClient Api { get; }

    /// <summary>The REST API below <c>/api/v1</c>.</summary>
    public V1RequestBuilder V1 => Api.Api.V1;

    /// <summary>The MCP server's tools (for AI agents; the integration must be made an AI agent).</summary>
    public ZelvoMcpClient Mcp { get; }

    /// <summary>A client for <paramref name="options"/>.</summary>
    public static ZelvoClient Create(ZelvoClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ApiKey is null && options.ClientCredentials is null)
        {
            throw new ArgumentException("Give an API key or OAuth client credentials.", nameof(options));
        }

        var baseUrl = options.BaseUrl.AbsoluteUri.EndsWith('/') ? options.BaseUrl : new Uri(options.BaseUrl.AbsoluteUri + "/");
        var inner = options.InnerHandler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        var tokens = options.ClientCredentials is { } credentials ? new ClientCredentialsTokens(credentials, new HttpClient(inner, disposeHandler: false)) : null;
        var zelvo = new ZelvoHandler(options, tokens) { InnerHandler = inner };

        // Kiota's handlers, without its redirect handler (a redirect would carry the key to another
        // host) and its retry handler (ZelvoHandler retries with the API's own Retry-After).
        var handlers = KiotaClientFactory.CreateDefaultHandlers().Where(h => h is not RedirectHandler and not RetryHandler).ToList();
        var first = KiotaClientFactory.ChainHandlersCollectionAndGetFirstLink(zelvo, [.. handlers]) ?? zelvo;
        var http = new HttpClient(first) { BaseAddress = baseUrl, Timeout = options.Timeout };
        var adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: http)
        {
            BaseUrl = baseUrl.AbsoluteUri.TrimEnd('/'),
        };
        return new ZelvoClient(http, new ZelvoApiClient(adapter), baseUrl);
    }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();
}
