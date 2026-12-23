using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Zelvo.Api.Identity;
using Zelvo.Connectors;
using Zelvo.Data.Connectors;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tickets;
using Zelvo.Licensing;
using Zelvo.Scripts;

namespace Zelvo.Api.Library;

/// <summary>A REST connector of a package (E7's connector builder), with <c>{{settings.key}}</c> where the administrator's values go.</summary>
internal sealed record LibraryConnector
{
    public string Key { get; init; } = string.Empty;

    public ConnectorText? Name { get; init; }

    /// <summary>The declared secret that is the connector's credential (none for <see cref="RestAuth.None"/>).</summary>
    public string? Credential { get; init; }

    public RestSettings? Rest { get; init; }
}

/// <summary>A monitoring source of a package (E7, N1): how its tool's JSON alerts are read.</summary>
internal sealed record LibraryMonitoring
{
    public string Key { get; init; } = string.Empty;

    public ConnectorText? Name { get; init; }

    /// <summary>Generic (JSON with a mapping) or Alertmanager.</summary>
    public AlertFormat Format { get; init; } = AlertFormat.Generic;

    public AlertMapping? Mapping { get; init; }
}

/// <summary>
/// A form-field lookup of a package (decision 21): a data list (K3) whose items Zelvo reads from a
/// connector operation, so dropdown and radio fields offer the other system's values, checked
/// again at submission.
/// </summary>
internal sealed record LibraryLookup
{
    public string Key { get; init; } = string.Empty;

    public ConnectorText? Name { get; init; }

    public ConnectorText? Description { get; init; }

    /// <summary>The package's connector.</summary>
    public string Connector { get; init; } = string.Empty;

    /// <summary>A GET operation of that connector.</summary>
    public string Operation { get; init; } = string.Empty;

    /// <summary>Dotted path of the list in the answer (empty: the answer is the list).</summary>
    public string? ItemsPath { get; init; }

    /// <summary>Path of each item's value.</summary>
    public string ValuePath { get; init; } = "id";

    /// <summary>Path of each item's label (English).</summary>
    public string LabelPath { get; init; } = "name";

    /// <summary>Path of each item's Arabic label, if the system has one.</summary>
    public string? LabelArPath { get; init; }

    /// <summary>How long the items are kept before they are read again (5–1,440 minutes).</summary>
    public int CacheMinutes { get; init; } = 15;
}

/// <summary>A CRM connector's case statuses per Zelvo state (E7).</summary>
internal sealed record LibraryCrmMapping
{
    public string Key { get; init; } = string.Empty;

    public ConnectorKind Kind { get; init; }

    public Dictionary<string, string> StatusMap { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>When a package's script runs on its own (X1 schedules).</summary>
internal sealed record LibrarySchedule
{
    public ScriptScheduleKind Kind { get; init; } = ScriptScheduleKind.None;

    public int? Every { get; init; }

    public string? Time { get; init; }

    public int? Day { get; init; }

    /// <summary>The run's input; <c>{{settings.key}}</c> in its texts take the administrator's values.</summary>
    public System.Text.Json.Nodes.JsonObject? Input { get; init; }
}

/// <summary>A script of a package (X1), approved with the package.</summary>
internal sealed record LibraryScript
{
    public string Key { get; init; } = string.Empty;

    public ConnectorText? Name { get; init; }

    public ConnectorText? Description { get; init; }

    /// <summary>Its code's file in the package, for example <c>scripts/sync.js</c>.</summary>
    public string File { get; init; } = string.Empty;

    /// <summary>The code (read from <see cref="File"/> at import).</summary>
    public string? Code { get; init; }

    public List<ScriptField>? Inputs { get; init; }

    public List<ScriptField>? Outputs { get; init; }

    /// <summary>Hosts it calls: exact names, or <c>{{settings.key}}</c> of a host setting.</summary>
    public List<string>? Hosts { get; init; }

    /// <summary>A built-in role it acts with (narrowed by its scopes); never the tenant administrator.</summary>
    public string Role { get; init; } = BuiltInRoles.Agent;

    public List<string>? Scopes { get; init; }

    public int? TimeoutSeconds { get; init; }

    /// <summary>Declared secrets it reads with <c>zelvo.secrets</c>.</summary>
    public List<string>? Secrets { get; init; }

    public LibrarySchedule? Schedule { get; init; }
}

/// <summary>The content of a connector package (<c>content.json</c>), all declarative except the scripts.</summary>
internal sealed record LibraryContent
{
    public List<LibraryConnector> Connectors { get; init; } = [];

    public List<LibraryMonitoring> Monitoring { get; init; } = [];

    public List<LibraryLookup> Lookups { get; init; } = [];

    public List<LibraryCrmMapping> CrmMappings { get; init; } = [];

    public List<LibraryScript> Scripts { get; init; } = [];

    /// <summary>Task R3: runbooks, installed as drafts.</summary>
    public List<LibraryRunbook> Runbooks { get; init; } = [];

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static LibraryContent? Read(string? json)
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize<LibraryContent>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string Write() => JsonSerializer.Serialize(this, Json);
}

/// <summary>A problem of a package's content or declaration.</summary>
internal sealed record LibraryProblem(string Path, string Code, string Message);

/// <summary>
/// Checks a connector package (module 27, task X3): each item with the builders' own checks (E7's
/// REST connector and alert mapping checks, X1's script checks) and against the declaration, so
/// the package needs nothing it did not declare: every host it calls, permission it acts with,
/// secret and setting it uses, script it runs and workflow action it offers.
/// </summary>
internal static partial class LibraryChecks
{
    /// <summary>Record kinds a declaration may name.</summary>
    public static IReadOnlySet<string> Resources { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "incidents", "requests", "problems", "changes", "users", "groups", "cmdb", "assets", "knowledge", "events", "proactive", "catalog", "customer-voice",
    };

    /// <summary>Built-in roles a package's script may act with.</summary>
    public static IReadOnlySet<string> ScriptRoles { get; } = new HashSet<string>(StringComparer.Ordinal) { BuiltInRoles.Agent, BuiltInRoles.TeamLead, BuiltInRoles.Requester };

    public static List<LibraryProblem> Check(ConnectorPackageManifest manifest, LibraryContent content)
    {
        var problems = new List<LibraryProblem>();
        var d = manifest.Declaration;
        void Add(string path, string code, string message) => problems.Add(new(path, code, message));

        if (manifest.Name.En is not { Length: > 0 } && manifest.Name.Ar is not { Length: > 0 })
        {
            Add("name", "name-missing", "The package needs a name in English or Arabic.");
        }

        foreach (var p in d.Permissions.Where(p => !PermissionCatalog.IsIntegrationScope(p)))
        {
            Add("declaration.permissions", "permission-not-allowed", $"{p} is not a permission an integration may hold.");
        }

        foreach (var h in d.Hosts.Where(h => !HostPattern().IsMatch(h)))
        {
            Add("declaration.hosts", "host-invalid", $"{h} is not a host name or *.domain.");
        }

        foreach (var use in d.Reads.Concat(d.Writes).Where(u => !Resources.Contains(u.Resource)))
        {
            Add("declaration.reads", "resource-unknown", $"{use.Resource} is not a kind of Zelvo record.");
        }

        Unique(d.Secrets.Select(s => s.Key), "declaration.secrets", problems);
        Unique(d.Settings.Select(s => s.Key), "declaration.settings", problems);
        foreach (var key in d.Secrets.Select(s => s.Key).Concat(d.Settings.Select(s => s.Key)).Where(k => !KeyPattern().IsMatch(k)))
        {
            Add("declaration", "key-invalid", $"{key}: keys have letters and digits, starting with a letter.");
        }

        foreach (var s in d.Settings.Where(s => s.Kind is not ("url" or "host" or "text")))
        {
            Add("declaration.settings", "setting-kind", $"{s.Key}: a setting is a url, a host or a text.");
        }

        foreach (var s in d.Settings.Where(s => s.OwnHost && s.Kind is not ("url" or "host")))
        {
            Add("declaration.settings", "setting-kind", $"{s.Key}: only an address or a host can be the customer's own.");
        }

        var secrets = d.Secrets.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var settings = d.Settings.ToDictionary(s => s.Key, StringComparer.Ordinal);
        var permissions = d.Permissions.ToHashSet(StringComparer.Ordinal);
        if (content.Connectors.Count + content.Monitoring.Count + content.Lookups.Count + content.CrmMappings.Count + content.Scripts.Count + content.Runbooks.Count == 0)
        {
            Add("content", "content-empty", "The package has nothing to install.");
        }

        Unique(content.Connectors.Select(c => c.Key), "connectors", problems);
        Unique(content.Monitoring.Select(c => c.Key), "monitoring", problems);
        Unique(content.Lookups.Select(c => c.Key), "lookups", problems);
        Unique(content.Scripts.Select(c => c.Key), "scripts", problems);
        Unique(content.CrmMappings.Select(c => c.Key), "crmMappings", problems);
        Unique(content.Runbooks.Select(r => r.Key), "runbooks", problems);

        // Stand-ins for what the administrator will enter.
        var samples = settings.Values.ToDictionary(s => s.Key, s => s.Kind is "url" ? "https://sample.example.com" : s.Kind is "host" ? "sample.example.com" : "sample", StringComparer.Ordinal);
        void Settings(string path, string? text)
        {
            foreach (var used in SettingsIn(text).Where(u => !settings.ContainsKey(u)))
            {
                Add(path, "setting-not-declared", $"{{{{settings.{used}}}}} is not a declared setting.");
            }
        }

        for (var i = 0; i < content.Connectors.Count; i++)
        {
            var c = content.Connectors[i];
            var at = $"connectors.{i}";
            ItemKey(c.Key, at, problems);
            Name(c.Name, at, problems);
            if (c.Rest is not { } rest)
            {
                Add($"{at}.rest", "connector-invalid", "A connector needs its REST settings.");
                continue;
            }

            foreach (var text in Texts(rest))
            {
                Settings(at, text);
            }

            var sample = Render(rest, samples);
            foreach (var (field, message) in sample.Problems())
            {
                Add($"{at}.{field}", "connector-invalid", message);
            }

            if (rest.Auth != RestAuth.None && (c.Credential is null || !secrets.Contains(c.Credential)))
            {
                Add($"{at}.credential", "secret-not-declared", "The connector's credential must be one of the declared secrets.");
            }

            foreach (var url in new[] { rest.BaseUrl, rest.TokenUrl })
            {
                if (url is { Length: > 0 } && SettingsIn(url).Count == 0 && Uri.TryCreate(url, UriKind.Absolute, out var parsed) && !Declared(d, parsed.Host))
                {
                    Add($"{at}.rest.baseUrl", "host-not-declared", $"{parsed.Host} is not one of the declared hosts.");
                }
            }
        }

        for (var i = 0; i < content.Monitoring.Count; i++)
        {
            var m = content.Monitoring[i];
            var at = $"monitoring.{i}";
            ItemKey(m.Key, at, problems);
            Name(m.Name, at, problems);
            if (m.Format is not (AlertFormat.Generic or AlertFormat.Alertmanager))
            {
                Add($"{at}.format", "format-invalid", "A package's monitoring source reads Generic JSON or Alertmanager.");
            }

            if (m.Format == AlertFormat.Generic)
            {
                foreach (var (field, message) in (m.Mapping ?? new AlertMapping()).Problems())
                {
                    Add($"{at}.{field}", "mapping-invalid", message);
                }
            }
        }

        for (var i = 0; i < content.Lookups.Count; i++)
        {
            var l = content.Lookups[i];
            var at = $"lookups.{i}";
            ItemKey(l.Key, at, problems);
            Name(l.Name, at, problems);
            var operation = content.Connectors.FirstOrDefault(c => c.Key == l.Connector)?.Rest?.Operations.FirstOrDefault(o => o.Key == l.Operation);
            if (operation is null)
            {
                Add($"{at}.operation", "operation-unknown", "A lookup names one of the package's connectors and its operation.");
            }
            else if (operation.Method != "GET")
            {
                Add($"{at}.operation", "operation-not-get", "A lookup reads with a GET operation.");
            }

            if (string.IsNullOrWhiteSpace(l.ValuePath) || string.IsNullOrWhiteSpace(l.LabelPath))
            {
                Add(at, "lookup-invalid", "Name the paths of each item's value and label.");
            }

            if (l.CacheMinutes is < 5 or > 1440)
            {
                Add($"{at}.cacheMinutes", "lookup-invalid", "Keep the items 5 to 1,440 minutes.");
            }
        }

        for (var i = 0; i < content.CrmMappings.Count; i++)
        {
            var m = content.CrmMappings[i];
            var at = $"crmMappings.{i}";
            ItemKey(m.Key, at, problems);
            if (!ConnectorKinds.IsCrm(m.Kind))
            {
                Add($"{at}.kind", "crm-invalid", "A CRM mapping is for Dynamics365, Salesforce, HubSpot or Zoho.");
            }

            foreach (var state in m.StatusMap.Keys.Where(k => !Enum.TryParse<TicketState>(k, out _)))
            {
                Add($"{at}.statusMap", "crm-invalid", $"{state} is not a ticket state.");
            }
        }

        var declaredScripts = d.Scripts.ToHashSet(StringComparer.Ordinal);
        foreach (var missing in declaredScripts.Except(content.Scripts.Select(s => s.Key), StringComparer.Ordinal))
        {
            Add("declaration.scripts", "script-missing", $"The declared script {missing} is not in the package.");
        }

        for (var i = 0; i < content.Scripts.Count; i++)
        {
            var s = content.Scripts[i];
            var at = $"scripts.{i}";
            ItemKey(s.Key, at, problems);
            Name(s.Name, at, problems);
            if (!declaredScripts.Contains(s.Key))
            {
                Add($"{at}.key", "script-not-declared", "Every script the package runs is declared.");
            }

            if (s.Code is not { Length: > 0 } code || code.Length > Zelvo.Scripts.Engine.ScriptLimits.MaxCodeLength)
            {
                Add($"{at}.file", "code-invalid", "Every script needs its code file (at most 200 KB).");
            }
            else if (Zelvo.Scripts.Engine.ScriptEngine.CheckSyntax(code) is { } syntax)
            {
                Add($"{at}.file", "script-syntax", syntax.Line is { } line ? $"Line {line}: {syntax.Message}" : syntax.Message);
            }

            foreach (var problem in ScriptDocuments.CheckFields(s.Inputs).Concat(ScriptDocuments.CheckFields(s.Outputs)))
            {
                Add($"{at}.fields", "fields-invalid", problem);
            }

            foreach (var host in s.Hosts ?? [])
            {
                if (SettingsIn(host) is [var setting] && host == $"{{{{settings.{setting}}}}}")
                {
                    if (!settings.TryGetValue(setting, out var declared) || declared.Kind != "host")
                    {
                        Add($"{at}.hosts", "setting-not-declared", $"{host} needs a declared setting of kind host.");
                    }
                }
                else if (!ScriptDocuments.HostName().IsMatch(host) || !Declared(d, host))
                {
                    Add($"{at}.hosts", "host-not-declared", $"{host} is not one of the declared hosts.");
                }
            }

            if ((s.Hosts ?? []).Count > ScriptVersion.MaxHosts)
            {
                Add($"{at}.hosts", "hosts-invalid", $"At most {ScriptVersion.MaxHosts} hosts.");
            }

            foreach (var scope in (s.Scopes ?? []).Where(p => !permissions.Contains(p)))
            {
                Add($"{at}.scopes", "permission-not-declared", $"{scope} is not one of the declared permissions.");
            }

            if (!ScriptRoles.Contains(s.Role))
            {
                Add($"{at}.role", "role-not-allowed", "A package's script acts as an agent, a team lead or a requester, narrowed by its scopes.");
            }

            foreach (var secret in (s.Secrets ?? []).Where(k => !secrets.Contains(k)))
            {
                Add($"{at}.secrets", "secret-not-declared", $"{secret} is not one of the declared secrets.");
            }

            if (s.TimeoutSeconds is { } timeout && timeout is < 1 or > 30)
            {
                Add($"{at}.timeoutSeconds", "timeout-invalid", "Use 1 to 30 seconds.");
            }

            if (s.Schedule is { Kind: not ScriptScheduleKind.None } schedule)
            {
                if (schedule.Kind == ScriptScheduleKind.Minutes && schedule.Every is not (>= 5 and <= 1440))
                {
                    Add($"{at}.schedule", "schedule-invalid", "Every 5 to 1,440 minutes.");
                }

                if (schedule.Kind is ScriptScheduleKind.Daily or ScriptScheduleKind.Weekly or ScriptScheduleKind.Monthly && (schedule.Time is null || !TimeOnly.TryParse(schedule.Time, System.Globalization.CultureInfo.InvariantCulture, out _)))
                {
                    Add($"{at}.schedule", "schedule-invalid", "Give the time of day as HH:mm.");
                }

                Settings($"{at}.schedule", schedule.Input?.ToJsonString());
            }
        }

        foreach (var missing in d.Runbooks.Select(r => r.Key).Except(content.Runbooks.Select(r => r.Key), StringComparer.Ordinal))
        {
            Add("declaration.runbooks", "runbook-missing", $"The declared runbook {missing} is not in the package.");
        }

        for (var i = 0; i < content.Runbooks.Count; i++)
        {
            var r = content.Runbooks[i];
            var at = $"runbooks.{i}";
            ItemKey(r.Key, at, problems);
            Name(r.Name, at, problems);
            foreach (var input in r.Inputs)
            {
                Settings($"{at}.inputs", input?.Default);
            }

            if (r.Inputs.Any(x => x is null))
            {
                Add($"{at}.inputs", "input-invalid", "An input is empty.");
                continue;
            }

            LibraryRunbooks.Check(r, at, d, content, samples, problems);
        }

        foreach (var action in d.Actions)
        {
            var parts = action.Split('/');
            if (parts.Length != 2 || content.Connectors.FirstOrDefault(c => c.Key == parts[0])?.Rest?.Operations.Any(o => o.Key == parts[1]) != true)
            {
                Add("declaration.actions", "action-unknown", $"{action} is not an operation of one of the package's connectors (connector/operation).");
            }
        }

        return problems;
    }

    /// <summary>Whether <paramref name="host"/> is one of the declared hosts (exact, or below a <c>*.domain</c>).</summary>
    public static bool Declared(ConnectorDeclaration declaration, string host) =>
        declaration.Hosts.Any(pattern => pattern.StartsWith("*.", StringComparison.Ordinal)
            ? host.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase) && host.Length > pattern.Length - 1
            : string.Equals(pattern, host, StringComparison.OrdinalIgnoreCase));

    /// <summary>The <c>{{settings.key}}</c> names in <paramref name="text"/>.</summary>
    public static List<string> SettingsIn(string? text) =>
        text is null ? [] : [.. SettingPattern().Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)];

    /// <summary>Puts the administrator's values into a text: URL-escaped in paths, JSON-escaped in bodies, as they are elsewhere.</summary>
    public static string? Fill(string? text, IReadOnlyDictionary<string, string> values, Func<string, string>? escape = null) =>
        text is null ? null : SettingPattern().Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? (escape ?? (x => x))(v) : m.Value);

    /// <summary>The connector's settings with the administrator's values in place.</summary>
    public static RestSettings Render(RestSettings rest, IReadOnlyDictionary<string, string> values) => rest with
    {
        BaseUrl = Fill(rest.BaseUrl, values) ?? string.Empty,
        Username = Fill(rest.Username, values),
        TokenUrl = Fill(rest.TokenUrl, values),
        ClientId = Fill(rest.ClientId, values),
        Scope = Fill(rest.Scope, values),
        Headers = rest.Headers.ToDictionary(h => h.Key, h => Fill(h.Value, values) ?? string.Empty, StringComparer.Ordinal),
        Operations = [.. rest.Operations.Select(o => o with
        {
            Path = Fill(o.Path, values, Uri.EscapeDataString) ?? "/",
            Body = Fill(o.Body, values, v => JsonEncodedText.Encode(v, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping).Value),
        })],
    };

    private static IEnumerable<string?> Texts(RestSettings rest) =>
        new[] { rest.BaseUrl, rest.Username, rest.TokenUrl, rest.ClientId, rest.Scope }.Concat(rest.Headers.Values).Concat(rest.Operations.SelectMany(o => new[] { o.Path, o.Body }));

    private static void Unique(IEnumerable<string> keys, string path, List<LibraryProblem> problems)
    {
        foreach (var key in keys.GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key))
        {
            problems.Add(new(path, "key-duplicate", $"{key} is used twice."));
        }
    }

    private static void ItemKey(string key, string at, List<LibraryProblem> problems)
    {
        if (!ItemKeyPattern().IsMatch(key))
        {
            problems.Add(new($"{at}.key", "key-invalid", "A key has lower-case letters, digits and hyphens, starting with a letter, up to 40 characters."));
        }
    }

    private static void Name(ConnectorText? name, string at, List<LibraryProblem> problems)
    {
        if (name is null || (string.IsNullOrWhiteSpace(name.En) && string.IsNullOrWhiteSpace(name.Ar)) || (name.En?.Length ?? 0) > 100 || (name.Ar?.Length ?? 0) > 100)
        {
            problems.Add(new($"{at}.name", "name-invalid", "Name it in English, Arabic or both, up to 100 characters."));
        }
    }

    [GeneratedRegex(@"\{\{\s*settings\.([a-zA-Z][a-zA-Z0-9]*)\s*\}\}")]
    private static partial Regex SettingPattern();

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9]{0,39}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[a-z][a-z0-9-]{0,39}$")]
    private static partial Regex ItemKeyPattern();

    [GeneratedRegex(@"^(\*\.)?([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$")]
    private static partial Regex HostPattern();
}
