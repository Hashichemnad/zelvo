namespace Zelvo.Scripts.Engine;

/// <summary>A call the script made to the host object that the host refused or that failed.</summary>
/// <param name="code">A stable code the script can check (<c>error.code</c>).</param>
/// <param name="message">What went wrong.</param>
public sealed class ScriptHostException(string code, string message) : Exception(message)
{
    /// <summary>The code, for example <c>host-not-approved</c>.</summary>
    public string Code { get; } = code;
}

/// <summary>
/// What the <c>zelvo</c> host object reaches (task X1). Everything crosses as JSON text, so no .NET
/// object is ever handed to a script. The runner's implementation calls Zelvo's API with the run's
/// token; nothing else is reachable from a script.
/// </summary>
public interface IScriptHost
{
    /// <summary>
    /// Calls Zelvo's REST API as the script's own integration identity: <paramref name="path"/> below
    /// <c>/api/v1</c>. Returns JSON <c>{ status, ok, etag, body }</c>.
    /// </summary>
    Task<string> ApiAsync(string method, string path, string? bodyJson, string? ifMatch, CancellationToken cancellationToken);

    /// <summary>
    /// An outgoing HTTP request (<c>{ method, url, headers, body }</c>) to a host approved for the
    /// script, made by the API through the outgoing-request policy. Returns JSON <c>{ status, ok, headers, body }</c>.
    /// </summary>
    Task<string> HttpAsync(string requestJson, CancellationToken cancellationToken);

    /// <summary>The value of the script's secret <paramref name="name"/>, or null.</summary>
    Task<string?> SecretAsync(string name, CancellationToken cancellationToken);
}
