using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Zelvo.Integrations;

namespace Zelvo.Api.Identity;

/// <summary>
/// Task M3 (ASVS V6.2.12, decision 23): the range address Keycloak's <c>zelvoBreachedPassword</c>
/// policy asks. It answers only with the shared token, only while the operator turned the check
/// on, and only for a five-character hash prefix, which it passes to Have I Been Pwned's range
/// service (with padding) through the outgoing-request policy: HTTPS, no internal addresses
/// unless listed, no redirects. The password and its full hash never reach Zelvo's API.
/// Not routed by the reverse proxy; never in the OpenAPI document.
/// </summary>
internal static partial class BreachedPasswordEndpoints
{
    /// <summary>Header with the shared token.</summary>
    public const string TokenHeader = "X-Zelvo-Internal-Token";

    public static IEndpointRouteBuilder MapBreachedPasswordEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/internal/passwords/pwned-range/{prefix}", RangeAsync).ExcludeFromDescription().AllowAnonymous();
        return app;
    }

    internal static async Task<IResult> RangeAsync(string prefix, HttpContext http, IOptions<IdentityOptions> identity, PwnedRangeClient client, CancellationToken cancellationToken)
    {
        var options = identity.Value.BreachedPasswords;
        var token = http.Request.Headers[TokenHeader].ToString();
        if (!options.Enabled || options.Token is not { Length: >= 16 } expected
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(token)))
        {
            return Results.NotFound();
        }

        if (!PrefixPattern().IsMatch(prefix))
        {
            return Results.BadRequest();
        }

        var body = await client.RangeAsync(prefix.ToUpperInvariant(), cancellationToken);
        http.Response.Headers.CacheControl = "no-store";
        return body is null ? Results.StatusCode(StatusCodes.Status502BadGateway) : Results.Text(body, "text/plain");
    }

    [GeneratedRegex("^[0-9A-Fa-f]{5}$")]
    private static partial Regex PrefixPattern();
}

/// <summary>Asks the range service (task M3) through the outgoing-request policy.</summary>
internal sealed partial class PwnedRangeClient : IDisposable
{
    private readonly HttpClient _client;
    private readonly BreachedPasswordOptions _options;
    private readonly ILogger<PwnedRangeClient> _logger;

    public PwnedRangeClient(IOptions<IdentityOptions> identity, ILogger<PwnedRangeClient> logger)
        : this(identity, logger, null)
    {
    }

    /// <summary>Tests: sends through <paramref name="handler"/>.</summary>
    internal PwnedRangeClient(IOptions<IdentityOptions> identity, ILogger<PwnedRangeClient> logger, HttpMessageHandler? handler)
    {
        _options = identity.Value.BreachedPasswords;
        _logger = logger;
        var policy = new OutboundAddressPolicy(_options.Network);
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = (context, token) => policy.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, token),
        })
        { Timeout = _options.Timeout, MaxResponseContentBufferSize = 1024 * 1024 };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("Zelvo/1.0");
    }

    /// <summary>The range answer for <paramref name="prefix"/>, or null when it could not be fetched.</summary>
    public async Task<string?> RangeAsync(string prefix, CancellationToken cancellationToken)
    {
        if (_options.RangeUrl.Scheme != Uri.UriSchemeHttps && !_options.Network.AllowInsecureHttp)
        {
            LogRefused(_logger, "https-required");
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_options.RangeUrl, prefix));
            // Every answer is padded to the same size, so its length says nothing about the prefix.
            request.Headers.Add("Add-Padding", "true");
            using var response = await _client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogRefused(_logger, ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
                return null;
            }

            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OutboundRequestBlockedException)
        {
            LogRefused(_logger, exception.GetType().Name);
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The breached-password range could not be fetched ({Reason}); the password is allowed.")]
    private static partial void LogRefused(ILogger logger, string reason);
}
