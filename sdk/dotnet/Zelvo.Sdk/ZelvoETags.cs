using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Http.HttpClientLibrary.Middleware.Options;

namespace Zelvo.Sdk;

/// <summary>
/// Reads a record's ETag, to send back as If-Match with a change so another person's change is not
/// overwritten (the API answers 412 <c>version-mismatch</c>).
/// </summary>
/// <example>
/// <code>
/// var etag = new ZelvoETag();
/// var incident = await zelvo.V1.Incidents[id].GetAsync(r => r.CaptureETag(etag));
/// await zelvo.V1.Incidents[id].PatchAsync(change, r => r.IfMatch(etag));
/// </code>
/// </example>
public sealed class ZelvoETag
{
    internal HeadersInspectionHandlerOption Inspection { get; } = new() { InspectResponseHeaders = true };

    /// <summary>The ETag of the last answer read with it, for example <c>"42"</c>.</summary>
    public string? Value => Inspection.ResponseHeaders.TryGetValue("ETag", out var values) ? values.FirstOrDefault() : null;
}

/// <summary>Request options for ETags.</summary>
public static class ZelvoRequestConfigurationExtensions
{
    /// <summary>Keeps the answer's ETag in <paramref name="etag"/>.</summary>
    public static RequestConfiguration<T> CaptureETag<T>(this RequestConfiguration<T> configuration, ZelvoETag etag)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(etag);
        configuration.Options.Add(etag.Inspection);
        return configuration;
    }

    /// <summary>Sends <c>If-Match</c> with <paramref name="etag"/>.</summary>
    public static RequestConfiguration<T> IfMatch<T>(this RequestConfiguration<T> configuration, string? etag)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (etag is { Length: > 0 })
        {
            configuration.Headers.Add("If-Match", etag);
        }

        return configuration;
    }

    /// <summary>Sends <c>If-Match</c> with the ETag read into <paramref name="etag"/>.</summary>
    public static RequestConfiguration<T> IfMatch<T>(this RequestConfiguration<T> configuration, ZelvoETag etag)
        where T : class, new() => configuration.IfMatch(etag?.Value);
}
