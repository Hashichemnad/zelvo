using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Zelvo.Data.Connectors;

namespace Zelvo.Data.Events;

/// <summary>Impact and urgency (1 = highest) an alert's severity gives.</summary>
public sealed record AlertLevel(int Impact, int Urgency);

/// <summary>
/// Where a generic alert's fields are (dotted JSON paths) and what its severities mean. Presets for
/// Zabbix and Datadog fill these in; any other tool can be mapped on screen.
/// </summary>
public sealed record AlertMapping
{
    /// <summary>How mappings and incoming alerts are stored.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Path of a list of alerts in one request; empty: the request is one alert.</summary>
    public string? AlertsPath { get; init; }

    /// <summary>The alert's identity at the source.</summary>
    public string KeyPath { get; init; } = "id";

    /// <summary>Its status.</summary>
    public string StatusPath { get; init; } = "status";

    /// <summary>Statuses that mean the alert cleared (compared without case).</summary>
    public IReadOnlyList<string> ResolvedValues { get; init; } = ["resolved", "ok", "recovered"];

    /// <summary>Title.</summary>
    public string TitlePath { get; init; } = "title";

    /// <summary>Description.</summary>
    public string? DescriptionPath { get; init; } = "message";

    /// <summary>Severity.</summary>
    public string? SeverityPath { get; init; } = "severity";

    /// <summary>Impact and urgency per severity (compared without case).</summary>
    public IReadOnlyDictionary<string, AlertLevel> Severities { get; init; } = new Dictionary<string, AlertLevel>(StringComparer.OrdinalIgnoreCase);

    /// <summary>For severities not listed.</summary>
    public AlertLevel DefaultLevel { get; init; } = new(2, 2);

    /// <summary>Task N1: path of the host name.</summary>
    public string? HostPath { get; init; } = "host";

    /// <summary>Task N1: path of the IP address.</summary>
    public string? IpAddressPath { get; init; } = "ip";

    /// <summary>Task N1: path of the cloud resource id.</summary>
    public string? ResourceIdPath { get; init; } = "resourceId";

    /// <summary>Task N1: path of an object of labels (name → value).</summary>
    public string? LabelsPath { get; init; } = "labels";

    /// <summary>
    /// Task N1: when an alert has no key, the fields whose values make its fingerprint (for example
    /// <c>title</c>, <c>host</c>, <c>labels.check</c>). Empty: title and host.
    /// </summary>
    public IReadOnlyList<string> FingerprintFields { get; init; } = [];

    /// <summary>Task N1: parsing rules per sender for sources of format Email, tried in order.</summary>
    public IReadOnlyList<EmailAlertRule> EmailRules { get; init; } = [];

    /// <summary>Prometheus Alertmanager (its severity label).</summary>
    public static AlertMapping Alertmanager { get; } = new()
    {
        Severities = new Dictionary<string, AlertLevel>(StringComparer.OrdinalIgnoreCase) { ["critical"] = new(1, 1), ["warning"] = new(2, 2), ["info"] = new(3, 3) },
    };

    /// <summary>Zabbix's webhook media type with Zelvo's parameters (eventId, status, severity, subject, message).</summary>
    public static AlertMapping Zabbix { get; } = new()
    {
        KeyPath = "eventId", StatusPath = "status", ResolvedValues = ["resolved", "ok"], TitlePath = "subject", DescriptionPath = "message", SeverityPath = "severity",
        Severities = new Dictionary<string, AlertLevel>(StringComparer.OrdinalIgnoreCase)
        {
            ["disaster"] = new(1, 1), ["high"] = new(1, 2), ["average"] = new(2, 2), ["warning"] = new(2, 3), ["information"] = new(3, 3), ["not classified"] = new(3, 3),
        },
    };

    /// <summary>Datadog's webhook integration with Zelvo's payload ($ALERT_ID, $ALERT_TRANSITION, $EVENT_TITLE, $EVENT_MSG, $ALERT_PRIORITY).</summary>
    public static AlertMapping Datadog { get; } = new()
    {
        KeyPath = "alertId", StatusPath = "transition", ResolvedValues = ["recovered"], TitlePath = "title", DescriptionPath = "message", SeverityPath = "priority",
        Severities = new Dictionary<string, AlertLevel>(StringComparer.OrdinalIgnoreCase) { ["p1"] = new(1, 1), ["p2"] = new(1, 2), ["p3"] = new(2, 2), ["p4"] = new(3, 2), ["p5"] = new(3, 3) },
    };

    /// <summary>Reads a stored mapping.</summary>
    public static AlertMapping Read(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<AlertMapping>(json, JsonOptions) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    /// <summary>As stored.</summary>
    public string Write() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>What is wrong with it.</summary>
    public IEnumerable<(string Field, string Message)> Problems()
    {
        if (string.IsNullOrWhiteSpace(KeyPath) || string.IsNullOrWhiteSpace(StatusPath) || string.IsNullOrWhiteSpace(TitlePath))
        {
            yield return ("mapping", "Name the fields of the alert's id, status and title.");
        }

        if (Severities.Values.Append(DefaultLevel).Any(l => l.Impact is < 1 or > 3 || l.Urgency is < 1 or > 3))
        {
            yield return ("mapping.severities", "Impact and urgency are 1 (high) to 3 (low).");
        }

        if (FingerprintFields.Count > 10 || FingerprintFields.Any(f => string.IsNullOrWhiteSpace(f) || f.Length > 100))
        {
            yield return ("mapping.fingerprintFields", "Name up to 10 fields for the fingerprint.");
        }

        if (EmailRules.Count > EmailAlertRule.MaxRules)
        {
            yield return ("mapping.emailRules", $"Give at most {EmailAlertRule.MaxRules} parsing rules.");
        }

        for (var i = 0; i < EmailRules.Count; i++)
        {
            if (EmailRules[i].Problem() is { } problem)
            {
                yield return ($"mapping.emailRules[{i}]", problem);
            }
        }
    }

    /// <summary>The impact and urgency of a severity word.</summary>
    public AlertLevel LevelOf(string? severity) => severity is not null && Severities.TryGetValue(severity, out var level) ? level : DefaultLevel;
}

/// <summary>
/// A parsing rule of an email alert source (task N1, decision 11): emails from the sender (an
/// address, <c>@domain</c> or <c>*</c>) are read with regular expressions on the subject and the
/// body; named groups <c>summary</c>, <c>key</c>, <c>severity</c>, <c>host</c> and <c>ip</c> give
/// those values, and the clear pattern says the alert cleared. Every expression runs with a time limit.
/// </summary>
public sealed record EmailAlertRule
{
    /// <summary>Most rules per source.</summary>
    public const int MaxRules = 20;

    /// <summary>Longest expression.</summary>
    public const int MaxPatternLength = 500;

    /// <summary>Time limit of one match.</summary>
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>An address, <c>@domain</c> or <c>*</c>.</summary>
    public string Sender { get; init; } = "*";

    /// <summary>Expression on the subject (must match for the rule to apply).</summary>
    public string SubjectPattern { get; init; } = "(?<summary>.+)";

    /// <summary>Optional expression on the body, for further named groups.</summary>
    public string? BodyPattern { get; init; }

    /// <summary>Optional expression on the subject and body that says the alert cleared.</summary>
    public string? ClearPattern { get; init; }

    /// <summary>What is wrong with it.</summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Sender) || Sender.Length > 254 || (Sender != "*" && !Sender.Contains('@', StringComparison.Ordinal)))
        {
            return "Name the sender as an address, @domain or *.";
        }

        foreach (var pattern in new[] { SubjectPattern, BodyPattern, ClearPattern })
        {
            if (pattern is null)
            {
                continue;
            }

            if (pattern.Length is 0 or > MaxPatternLength)
            {
                return $"Write each expression in up to {MaxPatternLength} characters.";
            }

            try
            {
                _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
            }
            catch (ArgumentException)
            {
                return "One of the expressions is not a valid regular expression.";
            }
        }

        return null;
    }

    /// <summary>Whether it applies to <paramref name="from"/>.</summary>
    public bool Applies(string from) =>
        Sender == "*" || string.Equals(Sender, from, StringComparison.OrdinalIgnoreCase)
        || (Sender.StartsWith('@') && from.EndsWith(Sender, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Turns what monitoring tools send into <see cref="IncomingAlert"/>s for the event engine (task
/// N1): Alertmanager's webhook, any JSON through the source's mapping (also Zelvo's own API format),
/// and emails through the source's parsing rules. Alerts without a key get a fingerprint of the
/// chosen fields.
/// </summary>
public static class AlertNormaliser
{
    /// <summary>Most alerts one request may carry.</summary>
    public const int MaxAlerts = 500;

    /// <summary>The alerts of a webhook or API request.</summary>
    public static List<IncomingAlert> Read(AlertFormat format, AlertMapping mapping, JsonNode payload)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(payload);
        var result = new List<IncomingAlert>();
        if (format == AlertFormat.Alertmanager)
        {
            foreach (var a in (payload["alerts"] as JsonArray ?? []).Take(MaxAlerts))
            {
                var labels = Labels(a?["labels"]);
                var name = labels.GetValueOrDefault("alertname") ?? "alert";
                var summary = Text(a?["annotations"], "summary");
                var instance = labels.GetValueOrDefault("instance");
                var host = instance is null ? labels.GetValueOrDefault("host") : instance.Split(':')[0];
                var severity = labels.GetValueOrDefault("severity");
                var level = mapping.LevelOf(severity);
                var key = Text(a, "fingerprint")
                    ?? (labels.Count == 0 ? null : Fingerprint(string.Join('|', labels.OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => $"{l.Key}={l.Value}"))));
                result.Add(new IncomingAlert(key, string.Equals(Text(a, "status"), "resolved", StringComparison.OrdinalIgnoreCase),
                    Title(summary ?? (instance is null ? name : $"{name} ({instance})")), Description(Text(a?["annotations"], "description") ?? Text(a, "generatorURL")),
                    severity, level.Impact, level.Urgency, Limit(host), Limit(labels.GetValueOrDefault("ip")), Limit(labels.GetValueOrDefault("resourceId")), labels));
            }

            return result;
        }

        var items = mapping.AlertsPath is { Length: > 0 } listPath ? Find(payload, listPath) as JsonArray ?? [] : new JsonArray(payload.DeepClone());
        foreach (var item in items.Take(MaxAlerts))
        {
            var status = Text(Find(item, mapping.StatusPath));
            var severity = mapping.SeverityPath is { } s ? Text(Find(item, s)) : null;
            var level = mapping.LevelOf(severity);
            var title = Title(Text(Find(item, mapping.TitlePath)) ?? "alert");
            var host = Path(item, mapping.HostPath);
            var labels = mapping.LabelsPath is { } lp ? Labels(Find(item, lp)) : new Dictionary<string, string>(StringComparer.Ordinal);
            var key = Text(Find(item, mapping.KeyPath)) ?? FingerprintOf(mapping, item, title, host);
            result.Add(new IncomingAlert(key, status is not null && mapping.ResolvedValues.Contains(status, StringComparer.OrdinalIgnoreCase), title,
                Description(mapping.DescriptionPath is { } d ? Text(Find(item, d)) : null), severity, level.Impact, level.Urgency,
                host, Path(item, mapping.IpAddressPath), Path(item, mapping.ResourceIdPath), labels));
        }

        return result;
    }

    /// <summary>
    /// The alert of an email (task N1): the first rule that applies to the sender and whose subject
    /// expression matches; <see langword="null"/> when none does.
    /// </summary>
    public static IncomingAlert? ReadEmail(AlertMapping mapping, string? from, string? subject, string? body)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        foreach (var rule in mapping.EmailRules)
        {
            if (!rule.Applies(from ?? string.Empty))
            {
                continue;
            }

            try
            {
                var match = Regex.Match(subject ?? string.Empty, rule.SubjectPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, EmailAlertRule.MatchTimeout);
                if (!match.Success)
                {
                    continue;
                }

                var groups = new Dictionary<string, string>(StringComparer.Ordinal);
                Collect(match, groups);
                if (rule.BodyPattern is { } bodyPattern && body is not null)
                {
                    Collect(Regex.Match(body, bodyPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline, EmailAlertRule.MatchTimeout), groups);
                }

                var cleared = rule.ClearPattern is { } clear
                    && Regex.IsMatch($"{subject}\n{body}", clear, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, EmailAlertRule.MatchTimeout);
                var summary = Title(groups.GetValueOrDefault("summary") ?? subject ?? "alert");
                var host = Limit(groups.GetValueOrDefault("host"));
                var severity = groups.GetValueOrDefault("severity");
                var level = mapping.LevelOf(severity);
                var key = groups.GetValueOrDefault("key") is { Length: > 0 } k ? Limit(k) : Fingerprint($"{summary.ToLowerInvariant()}|{host?.ToLowerInvariant()}");
                return new IncomingAlert(key, cleared, summary, Description(body), severity, level.Impact, level.Urgency, host, Limit(groups.GetValueOrDefault("ip")), null,
                    new Dictionary<string, string>(StringComparer.Ordinal) { ["sender"] = Limit(from) ?? string.Empty });
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }
        }

        return null;
    }

    /// <summary>A short, stable fingerprint of <paramref name="text"/>.</summary>
    public static string Fingerprint(string text) => "fp:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty)))[..32];

    private static string FingerprintOf(AlertMapping mapping, JsonNode? item, string title, string? host)
    {
        var fields = mapping.FingerprintFields.Count > 0 ? mapping.FingerprintFields : ["title", "host"];
        var parts = fields.Select(f => f switch
        {
            "title" => title,
            "host" => host ?? string.Empty,
            _ => Text(Find(item, f)) ?? string.Empty,
        });
        return Fingerprint(string.Join('|', parts).ToLowerInvariant());
    }

    private static void Collect(Match match, Dictionary<string, string> groups)
    {
        if (!match.Success)
        {
            return;
        }

        foreach (Group group in match.Groups)
        {
            if (group.Success && !int.TryParse(group.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) && group.Value.Trim() is { Length: > 0 } value)
            {
                groups[group.Name] = value;
            }
        }
    }

    private static Dictionary<string, string> Labels(JsonNode? node)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node is JsonObject o)
        {
            foreach (var (name, value) in o.Take(50))
            {
                if (name.Length <= 100 && Text(value) is { } text)
                {
                    labels[name] = text.Length <= 300 ? text : text[..300];
                }
            }
        }

        return labels;
    }

    private static string? Path(JsonNode? item, string? path) => path is { Length: > 0 } ? Limit(Text(Find(item, path))) : null;

    private static string? Limit(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length <= MonitoringAlert.HostMaxLength ? value.Trim() : value.Trim()[..MonitoringAlert.HostMaxLength];

    private static string? Description(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= MonitoringAlert.DescriptionMaxLength ? value : value[..MonitoringAlert.DescriptionMaxLength];

    private static string Title(string value)
    {
        var line = value.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "alert";
        return line.Length <= MonitoringAlert.SummaryMaxLength ? line : line[..(MonitoringAlert.SummaryMaxLength - 1)] + "…";
    }

    private static JsonNode? Find(JsonNode? root, string path)
    {
        var node = root;
        foreach (var part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node switch
            {
                JsonObject o => o.TryGetPropertyValue(part, out var child) ? child : null,
                JsonArray a when int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < a.Count => a[i],
                _ => null,
            };
        }

        return node;
    }

    private static string? Text(JsonNode? node, string name) => Text(node?[name]);

    private static string? Text(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0 ? s : null,
        JsonValue v => v.ToJsonString(),
        _ => null,
    };
}
