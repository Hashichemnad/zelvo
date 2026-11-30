using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Integrations;

namespace Zelvo.Api.StatusPage;

/// <summary>Where the static copy goes.</summary>
public enum SnapshotTargetKind
{
    /// <summary>No static copy.</summary>
    None,

    /// <summary>An S3-compatible bucket (F6's AWSSDK.S3).</summary>
    S3,

    /// <summary>An HTTPS <c>PUT</c> of each file, for example to a web server in the DMZ.</summary>
    Http,
}

/// <summary>
/// The static copy of the status page (task N4, decision 5; configuration section
/// <c>StatusPage:Snapshot</c>, set by the installation operator): for installations the internet
/// cannot reach, the status job publishes the page outward, without personal data, to a target
/// the operator chooses. Requests go through the outgoing-request policy
/// (<c>StatusPage:AllowedPrivateNetworks</c>, <c>StatusPage:AllowInsecureHttp</c>).
/// </summary>
public sealed class StatusSnapshotOptions
{
    /// <summary>None (default), S3 or Http.</summary>
    public SnapshotTargetKind Target { get; set; }

    /// <summary>Http: the base address; <c>{tenant}</c> becomes the tenant's slug. Each file is PUT below it.</summary>
    public string? Url { get; set; }

    /// <summary>Http: a bearer token for the target (an environment value, never committed).</summary>
    public string? Token { get; set; }

    /// <summary>S3: the service address (empty for AWS).</summary>
    public string? ServiceUrl { get; set; }

    /// <summary>S3: the region.</summary>
    public string Region { get; set; } = "me-central-1";

    /// <summary>S3: the bucket.</summary>
    public string? Bucket { get; set; }

    /// <summary>S3: the key prefix; <c>{tenant}</c> becomes the tenant's slug.</summary>
    public string Prefix { get; set; } = "status/{tenant}/";

    /// <summary>S3: the access key (an environment value).</summary>
    public string? AccessKey { get; set; }

    /// <summary>S3: the secret key (an environment value).</summary>
    public string? SecretKey { get; set; }

    /// <summary>S3: path-style addresses (MinIO and most S3-compatible services).</summary>
    public bool ForcePathStyle { get; set; } = true;

    /// <summary>
    /// The portal's public address when people outside can reach it: the static copy then links
    /// "Subscribe" to it; without it the link is left out.
    /// </summary>
    public Uri? SubscribeUrl { get; set; }

    /// <summary>How often the copy is published even without a change.</summary>
    public TimeSpan RepublishEvery { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>What the requests may reach.</summary>
    public OutboundNetworkOptions Network { get; } = new();

    private static string? Value(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Reads <c>StatusPage</c>.</summary>
    public static StatusSnapshotOptions Read(IConfiguration configuration)
    {
        var options = new StatusSnapshotOptions();
        var section = configuration.GetSection("StatusPage");
        var snapshot = section.GetSection("Snapshot");
        // Compose and Helm pass empty values for settings left unset.
        options.Target = Enum.TryParse<SnapshotTargetKind>(snapshot["Target"], ignoreCase: true, out var target) ? target : SnapshotTargetKind.None;
        options.Url = Value(snapshot["Url"]);
        options.Token = Value(snapshot["Token"]);
        options.ServiceUrl = Value(snapshot["ServiceUrl"]);
        options.Region = Value(snapshot["Region"]) ?? options.Region;
        options.Bucket = Value(snapshot["Bucket"]);
        options.Prefix = Value(snapshot["Prefix"]) ?? options.Prefix;
        options.AccessKey = Value(snapshot["AccessKey"]);
        options.SecretKey = Value(snapshot["SecretKey"]);
        options.ForcePathStyle = !bool.TryParse(snapshot["ForcePathStyle"], out var pathStyle) || pathStyle;
        options.SubscribeUrl = Uri.TryCreate(Value(snapshot["SubscribeUrl"]), UriKind.Absolute, out var subscribe) && subscribe.Scheme is "https" or "http"
            ? (subscribe.AbsoluteUri.EndsWith('/') ? subscribe : new Uri(subscribe.AbsoluteUri + "/"))
            : null;
        if (TimeSpan.TryParse(snapshot["RepublishEvery"], CultureInfo.InvariantCulture, out var every) && every >= TimeSpan.FromMinutes(1))
        {
            options.RepublishEvery = every;
        }

        OutboundNetworkOptions.Read(section, options.Network);
        return options;
    }
}

/// <summary>A file of the static copy.</summary>
public sealed record SnapshotFile(string Path, string ContentType, byte[] Content);

/// <summary>Publishes the static copy's files for a tenant (tests replace it).</summary>
public interface IStatusSnapshotTarget
{
    /// <summary>Writes every file; throws on failure.</summary>
    Task PublishAsync(string tenant, IReadOnlyList<SnapshotFile> files, CancellationToken cancellationToken);
}

/// <summary>No static copy (the default).</summary>
public sealed class NoSnapshotTarget : IStatusSnapshotTarget
{
    /// <inheritdoc />
    public Task PublishAsync(string tenant, IReadOnlyList<SnapshotFile> files, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>PUTs each file below the operator's address, through the outgoing-request policy, without redirects.</summary>
public sealed class HttpSnapshotTarget : IStatusSnapshotTarget, IDisposable
{
    private readonly HttpClient _client;
    private readonly StatusSnapshotOptions _options;

    public HttpSnapshotTarget(StatusSnapshotOptions options)
        : this(options, null)
    {
    }

    /// <summary>Tests: sends through <paramref name="handler"/>.</summary>
    internal HttpSnapshotTarget(StatusSnapshotOptions options, HttpMessageHandler? handler)
    {
        _options = options;
        var policy = new OutboundAddressPolicy(options.Network);
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = (context, token) => policy.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, token),
        })
        { Timeout = TimeSpan.FromSeconds(30) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("Zelvo/1.0");
    }

    /// <inheritdoc />
    public async Task PublishAsync(string tenant, IReadOnlyList<SnapshotFile> files, CancellationToken cancellationToken)
    {
        var policy = new OutboundAddressPolicy(_options.Network);
        var url = _options.Url?.Replace("{tenant}", Uri.EscapeDataString(tenant), StringComparison.Ordinal);
        var problem = policy.CheckUrl(url, out var root);
        if (problem is not null || root is null)
        {
            throw new OutboundRequestBlockedException("snapshot-url", problem ?? "The snapshot address is not allowed.");
        }

        var baseUri = root.AbsoluteUri.EndsWith('/') ? root : new Uri(root.AbsoluteUri + "/");
        foreach (var file in files)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(baseUri, file.Path)) { Content = new ByteArrayContent(file.Content) };
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(file.ContentType);
            if (_options.Token is { Length: > 0 } token)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"The target answered {(int)response.StatusCode} for {file.Path}.");
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();
}

/// <summary>Writes each file to an S3-compatible bucket, through the outgoing-request policy.</summary>
public sealed class S3SnapshotTarget : IStatusSnapshotTarget, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly StatusSnapshotOptions _options;

    public S3SnapshotTarget(StatusSnapshotOptions options)
    {
        _options = options;
        var config = new AmazonS3Config { ForcePathStyle = options.ForcePathStyle, HttpClientFactory = new PolicyHttpClientFactory(options.Network) };
        if (!string.IsNullOrEmpty(options.ServiceUrl))
        {
            config.ServiceURL = options.ServiceUrl;
        }
        else
        {
            config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(options.Region);
        }

        _client = string.IsNullOrEmpty(options.AccessKey)
            ? new AmazonS3Client(config)
            : new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey), config);
    }

    /// <inheritdoc />
    public async Task PublishAsync(string tenant, IReadOnlyList<SnapshotFile> files, CancellationToken cancellationToken)
    {
        var prefix = _options.Prefix.Replace("{tenant}", tenant, StringComparison.Ordinal);
        foreach (var file in files)
        {
            using var content = new MemoryStream(file.Content);
            await _client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _options.Bucket, Key = prefix + file.Path, InputStream = content, ContentType = file.ContentType,
                Headers = { CacheControl = "public, max-age=60" },
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    /// <summary>The SDK's HTTP clients connect only where the policy allows.</summary>
    private sealed class PolicyHttpClientFactory(OutboundNetworkOptions network) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig)
        {
            var policy = new OutboundAddressPolicy(network);
            return new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectCallback = (context, token) => policy.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, token),
            });
        }

        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => true;

        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => false;

        public override string GetConfigUniqueString(IClientConfig clientConfig) => "zelvo-status-snapshot";
    }
}

/// <summary>
/// The static copy's files (task N4): the page in English and Arabic (plain HTML with its own
/// styles, no scripts), the Atom feeds and the JSON summary, made from the public summary, so they
/// hold no personal data.
/// </summary>
internal static class StatusSnapshotBuilder
{
    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private static string T(Conventions.LocalizedTextDto? text, string language) =>
        text is null ? string.Empty : language == LocalizedText.Arabic ? text.Ar ?? text.En ?? string.Empty : text.En ?? text.Ar ?? string.Empty;

    private static readonly Dictionary<ComponentStatus, LocalizedText> Statuses = new()
    {
        [ComponentStatus.Operational] = new("Operational", "تعمل بشكل طبيعي"),
        [ComponentStatus.Degraded] = new("Degraded performance", "أداء منخفض"),
        [ComponentStatus.PartialOutage] = new("Partial outage", "انقطاع جزئي"),
        [ComponentStatus.MajorOutage] = new("Major outage", "انقطاع كامل"),
        [ComponentStatus.Maintenance] = new("Under maintenance", "تحت الصيانة"),
    };

    private static string Of(LocalizedText text, string language) => (language == LocalizedText.Arabic ? text.Ar : text.En) ?? string.Empty;

    public static List<SnapshotFile> Build(PublicStatusResponse summary, LocalizedText organisation, string defaultLanguage, Uri page, Uri? subscribeUrl)
    {
        var html = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var files = new List<SnapshotFile>();
        foreach (var language in new[] { LocalizedText.English, LocalizedText.Arabic })
        {
            var bytes = Encoding.UTF8.GetBytes(Html(summary, Of(organisation, language) is { Length: > 0 } n ? n : organisation.En ?? organisation.Ar ?? "Zelvo", language, subscribeUrl));
            html[language] = bytes;
            files.Add(new SnapshotFile($"{language}/index.html", "text/html; charset=utf-8", bytes));
            files.Add(new SnapshotFile($"feed-{language}.atom", "application/atom+xml; charset=utf-8",
                Encoding.UTF8.GetBytes(StatusPagePublicEndpoints.Feed(summary, Of(organisation, language) is { Length: > 0 } o ? o : "Zelvo", language, page))));
        }

        files.Insert(0, new SnapshotFile("index.html", "text/html; charset=utf-8", html[defaultLanguage == LocalizedText.Arabic ? LocalizedText.Arabic : LocalizedText.English]));
        files.Add(new SnapshotFile("status.json", "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(summary, Json)));
        return files;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>The SHA-256 of the files, to publish only what changed (and every few minutes).</summary>
    public static string Hash(IEnumerable<SnapshotFile> files)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files)
        {
            sha.AppendData(Encoding.UTF8.GetBytes(file.Path));
            sha.AppendData(file.Content);
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private static string Html(PublicStatusResponse summary, string organisation, string language, Uri? subscribeUrl)
    {
        var arabic = language == LocalizedText.Arabic;
        var zone = TimeZoneInfo.Utc;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(summary.TimeZone);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
        }

        var culture = CultureInfo.GetCultureInfo(arabic ? "ar-AE" : "en-AE");
        string When(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, zone).ToString("d MMMM yyyy, HH:mm", culture);
        var b = new StringBuilder();
        b.Append(CultureInfo.InvariantCulture, $"""
            <!doctype html>
            <html lang="{language}" dir="{(arabic ? "rtl" : "ltr")}">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{E(arabic ? $"حالة خدمات {organisation}" : $"{organisation} service status")}</title>
            <link rel="alternate" type="application/atom+xml" href="../feed-{language}.atom">
            <style>
            body{"{"}font-family:system-ui,"Segoe UI",Tahoma,sans-serif;margin:0;padding:16px;background:#f7f9fb;color:#1a1f24;line-height:1.5{"}"}
            main{"{"}max-width:960px;margin:0 auto{"}"} h1{"{"}color:#0f5c8a{"}"} .box{"{"}background:#fff;border:1px solid #d5dce3;border-radius:8px;padding:12px;margin:12px 0{"}"}
            .s{"{"}font-weight:600;border:1px solid;border-radius:4px;padding:0 6px{"}"} .Operational{"{"}color:#1b7a43{"}"} .Degraded{"{"}color:#9a5b00{"}"}
            .PartialOutage,.MajorOutage{"{"}color:#b42318{"}"} .Maintenance{"{"}color:#0f5c8a{"}"} li{"{"}margin:6px 0{"}"} footer{"{"}margin-top:24px;font-size:.875rem;color:#4a5560{"}"}
            @media (prefers-color-scheme:dark){"{"}body{"{"}background:#0e1216;color:#e8edf2{"}"}.box{"{"}background:#141a20;border-color:#2f3a45{"}"}h1,.Maintenance{"{"}color:#7cc4f0{"}"}.Operational{"{"}color:#4cc47f{"}"}.Degraded{"{"}color:#f0a63a{"}"}.PartialOutage,.MajorOutage{"{"}color:#ff7b6e{"}"}{"}"}
            </style></head>
            <body><main>
            <p><a href="../{(arabic ? "en" : "ar")}/index.html" lang="{(arabic ? "en" : "ar")}">{(arabic ? "English" : "العربية")}</a></p>
            <h1>{E(arabic ? $"حالة خدمات {organisation}" : $"{organisation} service status")}</h1>
            <p class="box {summary.Overall}"><strong>{E(Of(Statuses[summary.Overall], language))}</strong></p>
            <p>{E(arabic ? "آخر تحديث" : "Last updated")} {E(When(summary.UpdatedAt))}</p>
            """);
        void Notices(string heading, IReadOnlyList<PublicStatusIncident> notices)
        {
            if (notices.Count == 0)
            {
                return;
            }

            b.Append(CultureInfo.InvariantCulture, $"<h2>{E(heading)}</h2>");
            foreach (var n in notices)
            {
                b.Append(CultureInfo.InvariantCulture, $"""<section class="box" id="notice-{n.Id}"><h3>{E(T(n.Title, language))}</h3><p><span class="s {n.Impact}">{E(Of(StatusTexts.StateName(n.State), language))}</span></p><ul>""");
                foreach (var u in n.Updates)
                {
                    b.Append(CultureInfo.InvariantCulture, $"<li><strong>{E(Of(StatusTexts.StateName(u.State), language))}</strong> · {E(When(u.PostedAt))}<br>{E(T(u.Body, language))}</li>");
                }

                b.Append("</ul></section>");
            }
        }

        Notices(arabic ? "الأعطال والصيانة الحالية" : "Current incidents and maintenance", summary.Active);
        b.Append(CultureInfo.InvariantCulture, $"<h2>{E(arabic ? "الخدمات" : "Services")}</h2>");
        foreach (var group in summary.Groups)
        {
            if (group.Name is not null)
            {
                b.Append(CultureInfo.InvariantCulture, $"<h3>{E(T(group.Name, language))}</h3>");
            }

            b.Append("<ul class=\"box\">");
            foreach (var c in group.Components)
            {
                b.Append(CultureInfo.InvariantCulture, $"""<li>{E(T(c.Name, language))} <span class="s {c.Status}">{E(Of(Statuses[c.Status], language))}</span></li>""");
            }

            b.Append("</ul>");
        }

        Notices(arabic ? "الصيانة المجدولة" : "Planned maintenance", summary.Upcoming);
        Notices(arabic ? "آخر 90 يومًا" : "Past 90 days", summary.History);
        if (subscribeUrl is not null)
        {
            var link = new Uri(subscribeUrl, $"{language}/status#subscribe");
            b.Append(CultureInfo.InvariantCulture, $"""<p><a href="{E(link.AbsoluteUri)}">{E(arabic ? "الاشتراك في التحديثات" : "Subscribe to updates")}</a></p>""");
        }

        b.Append(CultureInfo.InvariantCulture, $"""<footer><a href="../feed-{language}.atom">{E(arabic ? "موجز Atom" : "Atom feed")}</a> · {E(arabic ? "بتقنية زيلفو" : "Powered by Zelvo")}</footer></main></body></html>""");
        return b.ToString();
    }
}
