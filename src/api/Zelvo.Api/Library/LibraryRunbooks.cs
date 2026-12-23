using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zelvo.Api.Events;
using Zelvo.Api.Runbooks;
using Zelvo.Connectors;
using Zelvo.Data.Connectors;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Scripts;
using Zelvo.Licensing;
using Zelvo.Scripts;

namespace Zelvo.Api.Library;

/// <summary>
/// A runbook of a package (module 29, task R3). It is installed as a <b>draft</b>: like any other it
/// needs a dry run and a person's approval before it runs. Steps name the package's own connectors
/// and scripts by key (<c>"automation": { "connector": "awx", … }</c>); input defaults may use
/// <c>{{settings.key}}</c>.
/// </summary>
internal sealed record LibraryRunbook
{
    public string Key { get; init; } = string.Empty;

    public ConnectorText? Name { get; init; }

    public ConnectorText? Description { get; init; }

    public List<RunbookInput> Inputs { get; init; } = [];

    /// <summary>The steps, in the shape of module 29 with package keys instead of ids.</summary>
    public JsonArray Steps { get; init; } = [];

    /// <summary>Its runs change systems, so each is a standard change; the administrator picks the template on the draft.</summary>
    public bool ChangesSystems { get; init; }

    public RunbookRisk ProposedRisk { get; init; } = RunbookRisk.Medium;

    /// <summary>Triggers and limits it proposes; a package never lets a runbook start by itself.</summary>
    public RunbookAutomatic? Automatic { get; init; }
}

/// <summary>Reads, checks and resolves the runbooks of packages.</summary>
internal static class LibraryRunbooks
{
    /// <summary>What triggers of a package may look at: nothing that is one organisation's own record.</summary>
    private static readonly HashSet<string> TriggerFields = new(StringComparer.Ordinal) { EventConditions.Severity, EventConditions.Title, EventConditions.Host, "priority" };

    /// <summary>
    /// The steps with <paramref name="connector"/> and <paramref name="script"/> ids for the package's
    /// keys, or null when they are not steps; <paramref name="unknown"/> gets the keys that are not in the package.
    /// </summary>
    public static List<RunbookStep>? Steps(LibraryRunbook runbook, Func<string, Guid?> connector, Func<string, Guid?> script, List<string>? unknown = null)
    {
        var steps = (JsonArray)runbook.Steps.DeepClone();
        foreach (var step in steps.OfType<JsonObject>())
        {
            Resolve(step);
            if (step["rollback"] is JsonObject undo)
            {
                Resolve(undo);
            }
        }

        try
        {
            var read = steps.Deserialize<List<RunbookStep>>(LibraryContent.Json);
            return read is null || read.Any(s => s is null) ? null : read;
        }
        catch (JsonException)
        {
            return null;
        }

        void Resolve(JsonObject step)
        {
            Replace(step["connector"], "connector", "connectorId", connector);
            Replace(step["automation"], "connector", "connectorId", connector);
            Replace(step["script"], "script", "scriptId", script);
        }

        void Replace(JsonNode? part, string name, string id, Func<string, Guid?> of)
        {
            if (part is not JsonObject o)
            {
                return;
            }

            var key = o[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : string.Empty;
            var found = of(key);
            if (found is null)
            {
                unknown?.Add(key);
            }

            o.Remove(name);
            o.Remove("pin");
            o.Remove("versionId");
            o[id] = (found ?? Guid.Empty).ToString();
        }
    }

    /// <summary>What <paramref name="runbook"/> does, as its declaration must say it.</summary>
    public static ConnectorRunbookUse? Uses(LibraryRunbook runbook, LibraryContent content)
    {
        if (Steps(runbook, k => IdOf(k), k => IdOf(k)) is not { } steps)
        {
            return null;
        }

        var connectors = content.Connectors.ToLookup(c => IdOf(c.Key));
        var scripts = content.Scripts.ToLookup(s => IdOf(s.Key));
        var (uses, hosts, permissions) = (new List<string>(), new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        string Connector(Guid id, string operation)
        {
            var c = connectors[id].FirstOrDefault();
            foreach (var url in new[] { c?.Rest?.BaseUrl, c?.Rest?.TokenUrl }.OfType<string>().Where(u => u.Length > 0))
            {
                hosts.Add(HostOf(url));
            }

            return $"{c?.Key}/{operation}";
        }

        string Use(RunbookStep step)
        {
            switch (step.Type)
            {
                case RunbookStepType.Script when step.Script is { } s:
                    var script = scripts[s.ScriptId].FirstOrDefault();
                    hosts.UnionWith(script?.Hosts ?? []);
                    permissions.UnionWith(script?.Scopes ?? []);
                    return $"script:{script?.Key}";
                case RunbookStepType.Connector when step.Connector is { } c:
                    return $"connector:{Connector(c.ConnectorId, c.Operation)}";
                case RunbookStepType.Automation when step.Automation is { } a:
                    return $"automation:{Connector(a.ConnectorId, a.Start)}";
                default:
#pragma warning disable CA1308 // Lower case is the package format's.
                    return step.Type.ToString().ToLowerInvariant();
#pragma warning restore CA1308
            }
        }

        foreach (var step in steps)
        {
            uses.Add(Use(step));
            if (step.Rollback is { } undo)
            {
                uses.Add($"rollback:{Use(undo)}");
            }
        }

        return new ConnectorRunbookUse { Key = runbook.Key, Steps = uses, Hosts = [.. hosts], Permissions = [.. permissions], Risk = runbook.ProposedRisk.ToString(), ChangesSystems = runbook.ChangesSystems };
    }

    /// <summary>The checks of module 29's drafts and the declaration, on a runbook of a package.</summary>
    public static void Check(LibraryRunbook runbook, string at, ConnectorDeclaration declaration, LibraryContent content, IReadOnlyDictionary<string, string> sample, List<LibraryProblem> problems)
    {
        void Add(string path, string code, string message) => problems.Add(new($"{at}.{path}", code, message));
        var unknown = new List<string>();
        Guid? Known(IEnumerable<string> keys, string key) => keys.Contains(key, StringComparer.Ordinal) ? IdOf(key) : null;
        if (Steps(runbook, k => Known(content.Connectors.Select(c => c.Key), k), k => Known(content.Scripts.Select(s => s.Key), k), unknown) is not { } steps)
        {
            Add("steps", "steps-invalid", "The steps are not in the shape of a runbook's.");
            return;
        }

        foreach (var key in unknown)
        {
            Add("steps", "step-unknown", $"'{key}' is not one of the package's connectors or scripts.");
        }

        if (RunbookParts.All(steps).Any(s => s.Type == RunbookStepType.Mcp || s.Mcp is not null))
        {
            Add("steps", "step-not-allowed", "A package's runbook uses the package's own connectors and scripts, not the tools of an MCP server.");
        }

        var inputs = runbook.Inputs.Select(i => i with { Default = LibraryChecks.Fill(i.Default, sample) }).ToList();
        var found = RunbookDocuments.Check(inputs, steps);
        if (unknown.Count == 0)
        {
            var parts = Parts(content, sample);
            found.AddRange(parts.Check(steps.Select(parts.Pin)));
        }

        foreach (var problem in found)
        {
            Add(problem.Step is null ? "steps" : $"steps.{problem.Step}", problem.Code, problem.Detail ?? problem.Code);
        }

        if (runbook.Automatic is { } automatic)
        {
            foreach (var problem in automatic.Problems())
            {
                Add("automatic", problem.Code, problem.Detail ?? problem.Code);
            }

            if (automatic.StartItself)
            {
                Add("automatic", "automatic-not-allowed", "A package cannot let a runbook start by itself: the administrator turns that on.");
            }

            foreach (var field in (automatic.Triggers ?? []).SelectMany(t => t.Conditions ?? []).Select(c => c.Field).Where(f => !TriggerFields.Contains(f) && !f.StartsWith(EventConditions.LabelPrefix, StringComparison.Ordinal)))
            {
                Add("automatic", "automatic-not-allowed", $"A package's trigger looks at severity, title, host, labels or priority, not at {field}.");
            }
        }

        // What it declares is exactly what it does.
        var (declared, uses) = (declaration.Runbooks.FirstOrDefault(r => r.Key == runbook.Key), Uses(runbook, content));
        if (declared is null || uses is null)
        {
            Add("key", "runbook-not-declared", "Every runbook of the package is declared.");
        }
        else if (!declared.Steps.SequenceEqual(uses.Steps, StringComparer.Ordinal) || !declared.Hosts.ToHashSet(StringComparer.Ordinal).SetEquals(uses.Hosts)
            || !declared.Permissions.ToHashSet(StringComparer.Ordinal).SetEquals(uses.Permissions) || declared.Risk != uses.Risk || declared.ChangesSystems != uses.ChangesSystems)
        {
            Add("key", "runbook-not-declared", $"The declaration of {runbook.Key} must say what it does: {string.Join(", ", uses.Steps)}; hosts {string.Join(", ", uses.Hosts)}; permissions {string.Join(", ", uses.Permissions)}; risk {uses.Risk}.");
        }
    }

    // The package's connectors and scripts as if they were installed, with sample settings.
    private static RunbookParts Parts(LibraryContent content, IReadOnlyDictionary<string, string> sample) => RunbookParts.Of(
        content.Scripts.Select(s => (
            new Script { Id = IdOf(s.Key), Key = s.Key, Name = new(s.Key, null), Active = true, CurrentVersionId = IdOf($"version:{s.Key}") },
            new ScriptVersion { Id = IdOf($"version:{s.Key}"), ScriptId = IdOf(s.Key), Number = 1, Code = string.Empty, Inputs = ScriptDocuments.WriteFields(s.Inputs ?? []) })),
        content.Connectors.Where(c => c.Rest is not null).Select(c => new Connector
        {
            Id = IdOf(c.Key), Name = c.Key, Kind = ConnectorKind.Rest, Active = true, Settings = new ConnectorSettings { Rest = LibraryChecks.Render(c.Rest!, sample) }.Write(),
        }));

    /// <summary>The host of an address, or its setting (<c>{{settings.address}}</c>) when the administrator names it.</summary>
    private static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var parsed) && !parsed.Host.Contains('{', StringComparison.Ordinal) ? parsed.Host
            : LibraryChecks.SettingsIn(url) is [var setting, ..] ? $"{{{{settings.{setting}}}}}" : url;

    // A stand-in id for a key while nothing is installed.
    private static Guid IdOf(string key) => new(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
}
