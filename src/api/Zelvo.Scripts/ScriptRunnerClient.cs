using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Zelvo.Integrations;
using Zelvo.Scripts.Engine;

namespace Zelvo.Scripts;

/// <summary>Installation settings of scripts (section <c>Scripts</c>), set by the operator.</summary>
public sealed class ScriptOptions
{
    /// <summary>Configuration section.</summary>
    public const string Section = "Scripts";

    /// <summary>The script-runner service's internal address.</summary>
    public Uri RunnerUrl { get; set; } = new("http://script-runner:8080/");

    /// <summary>The shared token the runner accepts (<c>ZELVO_SCRIPT_RUNNER_TOKEN</c>); without it no script runs.</summary>
    public string? RunnerToken { get; set; }

    /// <summary>How often the worker looks for queued runs and due schedules.</summary>
    public TimeSpan WorkInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long runs are kept (30 days).</summary>
    public TimeSpan RunRetention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Waits before a queued run is tried again when the runner was busy or unreachable.</summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; set; } =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)];

    /// <summary>
    /// The outgoing-request policy of <c>zelvo.http</c> (on top of each script's approved hosts):
    /// networks systems may be on (<c>Scripts:Network:AllowedPrivateNetworks</c>) and plain HTTP for tests.
    /// </summary>
    public OutboundNetworkOptions Network { get; } = new();

    /// <summary>Whether runs can happen at all.</summary>
    public bool Configured => RunnerToken is { Length: >= 32 };

    /// <summary>Reads the section.</summary>
    public static ScriptOptions Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(Section);
        var options = new ScriptOptions();
        if (section["RunnerUrl"] is { Length: > 0 } url && Uri.TryCreate(url.EndsWith('/') ? url : url + "/", UriKind.Absolute, out var runner))
        {
            options.RunnerUrl = runner;
        }

        options.RunnerToken = section["RunnerToken"] is { Length: > 0 } token ? token : null;
        options.WorkInterval = Time(section["WorkInterval"]) ?? options.WorkInterval;
        options.RunRetention = Time(section["RunRetention"]) ?? options.RunRetention;
        var delays = section.GetSection("RetryDelays").GetChildren().Select(c => Time(c.Value)).Where(t => t is not null).Select(t => t!.Value).ToList();
        if (delays.Count > 0)
        {
            options.RetryDelays = delays;
        }

        OutboundNetworkOptions.Read(section.GetSection("Network"), options.Network);
        return options;
    }

    private static TimeSpan? Time(string? value) =>
        TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var time) && time >= TimeSpan.Zero ? time : null;
}

/// <summary>Runs a script somewhere: the script-runner service, or in tests the engine in the same process.</summary>
public interface IScriptRunner
{
    /// <summary>Runs <paramref name="request"/>; failures to reach the runner come back as <c>runner-unavailable</c>.</summary>
    Task<ScriptRunResult> RunAsync(ScriptRunRequest request, CancellationToken cancellationToken);
}

/// <summary>The script-runner service over HTTP, with the shared token.</summary>
public sealed class HttpScriptRunner(HttpClient client, ScriptOptions options) : IScriptRunner
{
    /// <inheritdoc />
    public async Task<ScriptRunResult> RunAsync(ScriptRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!options.Configured)
        {
            return ScriptRunResult.Failure("runner-not-configured", "Scripts are not set up on this installation (ZELVO_SCRIPT_RUNNER_TOKEN).");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(request.Limits.Clamped().TimeoutMs) + TimeSpan.FromSeconds(10));
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(options.RunnerUrl, "run"))
            {
                Content = JsonContent.Create(request, options: ScriptJson.Options),
            };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.RunnerToken);
            using var response = await client.SendAsync(message, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable
                && await response.Content.ReadFromJsonAsync<ScriptRunResult>(ScriptJson.Options, timeout.Token).ConfigureAwait(false) is { } result)
            {
                return result;
            }

            return ScriptRunResult.Failure("runner-unavailable", $"The script runner answered {(int)response.StatusCode}.");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !cancellationToken.IsCancellationRequested)
        {
            return ScriptRunResult.Failure("runner-unavailable", "The script runner could not be reached.");
        }
    }
}

/// <summary>
/// A run's token: <c>zvs_&lt;12-character prefix&gt;_&lt;secret&gt;</c>, 256 random bits. Only its SHA-256
/// is kept on the run; the token goes to the runner and back to the API in <c>X-Api-Key</c>.
/// </summary>
public static class ScriptRunTokens
{
    /// <summary>The token's prefix.</summary>
    public const string Prefix = "zvs_";

    private const string PrefixAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>A new token: its public prefix, hash and the token.</summary>
    public static (string KeyPrefix, byte[] Hash, string Token) Create()
    {
        var prefix = RandomNumberGenerator.GetString(PrefixAlphabet, Data.Scripts.ScriptRun.TokenPrefixLength);
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var token = $"{Prefix}{prefix}_{secret}";
        return (prefix, Hash(token), token);
    }

    /// <summary>SHA-256 of a token.</summary>
    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>The prefix of a well-formed run token, or null.</summary>
    public static string? PrefixOf(string? token)
    {
        var length = Data.Scripts.ScriptRun.TokenPrefixLength;
        if (token is null || token.Length < Prefix.Length + length + 2 || token.Length > 200
            || !token.StartsWith(Prefix, StringComparison.Ordinal) || token[Prefix.Length + length] != '_')
        {
            return null;
        }

        var prefix = token.Substring(Prefix.Length, length);
        return prefix.All(PrefixAlphabet.Contains) ? prefix : null;
    }
}
