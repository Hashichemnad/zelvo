using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Events;
using Zelvo.Api.Identity;
using Zelvo.Data;
using Zelvo.Data.Clients;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Integrations;
using Zelvo.Scripts;

namespace Zelvo.Api.Runbooks;

/// <summary>Who may do what with runbooks (module 29).</summary>
internal static class RunbookAccess
{
    /// <summary>Runbooks and their runs are staff records: holders of any runbook permission read them, never requesters.</summary>
    public static bool MaySee(CurrentUser user) =>
        user.Has(Permissions.RunbooksRun) || user.Has(Permissions.RunbooksManage) || user.Has(Permissions.RunbooksApprove);
}

/// <summary>What a run is for: the incident, the alert group and the configuration item it acts on.</summary>
internal sealed record RunbookTarget(Ticket? Ticket, AlertGroup? AlertGroup, ConfigurationItem? Item)
{
    private IEnumerable<Guid> Clients => new[] { Ticket?.ClientId, AlertGroup?.ClientId, Item?.ClientId }.OfType<Guid>().Distinct();

    /// <summary>The client the run works for (module 30); null for the organisation itself.</summary>
    public Guid? Client => Clients.Select(c => (Guid?)c).FirstOrDefault();

    /// <summary>Its parts belong to different clients: no run may mix them.</summary>
    public bool OfSeveralClients => Clients.Skip(1).Any();
}

/// <summary>Finds a run's target, checks it against what the runbook may act on, and reads the values templates use.</summary>
internal static class RunbookTargets
{
    /// <summary>
    /// The target named by ids: an incident brings its open alert group, an alert group its
    /// incident, and either the configuration item <paramref name="version"/> may act on when there
    /// is exactly one. Null parts were not found or not named.
    /// </summary>
    public static async Task<RunbookTarget> FindAsync(ZelvoDbContext db, RunbookVersion version, Guid? ticketId, Guid? alertGroupId, Guid? itemId, CancellationToken cancellationToken)
    {
        var alerts = alertGroupId is { } g ? await db.AlertGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == g, cancellationToken)
            : ticketId is { } t ? await db.AlertGroups.AsNoTracking().Where(x => x.TicketId == t).OrderBy(x => x.State == AlertGroupState.Cleared).ThenByDescending(x => x.LastAlertAt).FirstOrDefaultAsync(cancellationToken)
            : null;
        var incidentId = ticketId ?? alerts?.TicketId;
        var ticket = incidentId is { } i ? await db.Tickets.AsNoTracking().Include(x => x.Incident).FirstOrDefaultAsync(x => x.Id == i && x.Type == TicketType.Incident, cancellationToken) : null;
        ConfigurationItem? item = null;
        if (itemId is { } named)
        {
            item = await db.ConfigurationItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == named && x.Status != CiStatus.Retired, cancellationToken);
        }
        else
        {
            var candidates = await CandidatesAsync(db, version, ticket, alerts, cancellationToken);
            // The alert's root item first; otherwise only an unambiguous one.
            item = candidates.FirstOrDefault(c => c.Id == alerts?.RootConfigurationItemId) ?? (candidates.Count == 1 ? candidates[0] : null);
        }

        return new RunbookTarget(ticket, alerts, item);
    }

    /// <summary>The configuration items of the incident and alert group that <paramref name="version"/> may act on.</summary>
    public static async Task<List<ConfigurationItem>> CandidatesAsync(ZelvoDbContext db, RunbookVersion version, Ticket? ticket, AlertGroup? alerts, CancellationToken cancellationToken)
    {
        var ids = ticket is null ? [] : await db.TicketConfigurationItems.AsNoTracking().Where(l => l.TicketId == ticket.Id).Select(l => l.ConfigurationItemId).ToListAsync(cancellationToken);
        if (alerts?.RootConfigurationItemId is { } root)
        {
            ids.Add(root);
        }

        if (ids.Count == 0)
        {
            return [];
        }

        var items = await db.ConfigurationItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.Status != CiStatus.Retired).OrderBy(i => i.Number).ToListAsync(cancellationToken);
        var classes = await CiClassIndex.LoadAsync(db, cancellationToken);
        return [.. items.Where(i => ItemAllowed(version, i, classes))];
    }

    /// <summary>
    /// Whether <paramref name="version"/> keeps to one client on <paramref name="target"/>: the
    /// target is of one client at most, and no step calls a connector of another client.
    /// </summary>
    public static async Task<bool> KeepsToClientAsync(ZelvoDbContext db, ITenantContext tenant, RunbookVersion version, RunbookTarget target, CancellationToken cancellationToken)
    {
        if (target.OfSeveralClients)
        {
            return false;
        }

        var connectors = RunbookParts.All(RunbookDocuments.ReadSteps(version.Steps)).Select(s => s.Connector?.ConnectorId ?? s.Automation?.ConnectorId).OfType<Guid>().Distinct().ToList();
        if (connectors.Count == 0 || !await tenant.HasClientsAsync(db, cancellationToken))
        {
            return true;
        }

        // The caller may not see another client's connector, so it is looked for among every client's.
        await using var all = await tenant.UseClientsAsync(db, ClientScope.All, cancellationToken);
        return !await db.Connectors.AnyAsync(c => connectors.Contains(c.Id) && c.ClientId != null && c.ClientId != target.Client, cancellationToken);
    }

    /// <summary>Whether <paramref name="version"/> may act on <paramref name="item"/>: one of its items, or of its classes or those below; any item when it names neither.</summary>
    public static bool ItemAllowed(RunbookVersion version, ConfigurationItem item, CiClassIndex classes) =>
        (version.ItemIds.Length == 0 && version.ClassIds.Length == 0) || version.ItemIds.Contains(item.Id)
        || classes.Lineage(item.ClassId).Any(c => version.ClassIds.Contains(c.Id));

    /// <summary>Whether the target's team is one the version may act for: the incident's group, else the item's owner group.</summary>
    public static bool GroupAllowed(RunbookVersion version, RunbookTarget target) =>
        version.GroupIds.Length == 0 || (target.Ticket?.GroupId is { } g && version.GroupIds.Contains(g)) || (target.Item?.OwnerGroupId is { } o && version.GroupIds.Contains(o));

    /// <summary>The values <c>alert.*</c>, <c>incident.*</c>, <c>item.*</c>, <c>person.*</c> and <c>runbook.number</c> of a run.</summary>
    public static async Task<Dictionary<string, string?>> ValuesAsync(ZelvoDbContext db, Runbook runbook, RunbookTarget target, UserAccount? person, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal) { ["runbook.number"] = runbook.Number, ["person.name"] = person?.DisplayName, ["person.email"] = person?.Email };
        if (target.AlertGroup is { } group)
        {
            var alerts = await db.MonitoringAlerts.AsNoTracking().Where(a => a.GroupId == group.Id).OrderByDescending(a => a.ConfigurationItemId == group.RootConfigurationItemId)
                .ThenBy(a => a.Id).Take(20).ToListAsync(cancellationToken);
            values["alert.id"] = group.Id.ToString();
            values["alert.title"] = group.Title;
            values["alert.severity"] = group.Severity.ToString();
            values["alert.state"] = group.State.ToString();
            values["alert.host"] = group.Host ?? alerts.Select(a => a.Host).FirstOrDefault(h => h is not null);
            foreach (var (name, value) in alerts.SelectMany(EventEngine.LabelsOf))
            {
                values.TryAdd($"alert.label.{name}", value);
            }
        }

        if (target.Ticket is { } ticket)
        {
            values["incident.id"] = ticket.Id.ToString();
            values["incident.number"] = ticket.Number;
            values["incident.title"] = ticket.Title;
            values["incident.priority"] = ticket.Incident is { } incident ? $"P{incident.Priority}" : null;
            values["incident.state"] = ticket.State.ToString();
        }

        if (target.Item is { } item)
        {
            if (JsonNode.Parse(item.Attributes) is JsonObject attributes)
            {
                foreach (var (key, value) in attributes)
                {
                    values[$"item.{key}"] = ScriptDocuments.Text(value);
                }
            }

            values["item.id"] = item.Id.ToString();
            values["item.number"] = item.Number;
            values["item.name"] = item.Name;
        }

        return values;
    }

    /// <summary>
    /// The run's inputs: what was given, else each input's default filled in from
    /// <paramref name="values"/>. Problems name the input.
    /// </summary>
    public static (JsonObject Input, List<string> Problems) Inputs(IReadOnlyList<RunbookInput> inputs, JsonObject? given, IReadOnlyDictionary<string, string?> values)
    {
        var result = new JsonObject();
        foreach (var input in inputs)
        {
            if (given is not null && given.TryGetPropertyValue(input.Key, out var value) && value is not null && ScriptDocuments.Text(value) is { Length: > 0 } text)
            {
                // Forms send text: numbers and yes/no are read as the input's type.
                result[input.Key] = value.GetValueKind() == JsonValueKind.String ? ScriptDocuments.Typed(input.Type, text) ?? JsonValue.Create(text) : value.DeepClone();
            }
            else if (input.Default is { Length: > 0 } template && RunbookDocuments.Fill(template, values) is { Length: > 0 } filled)
            {
                result[input.Key] = ScriptDocuments.Typed(input.Type, filled);
            }
        }

        foreach (var (key, _) in given ?? [])
        {
            if (inputs.All(i => i.Key != key))
            {
                result[key] = null;
            }
        }

        var fields = inputs.Select(i => new ScriptField { Key = i.Key, Type = i.Type, Required = i.Required }).ToList();
        return (result, ScriptDocuments.CheckInput(fields, result));
    }

    /// <summary><paramref name="values"/> as JSON to show and keep: personal data masked.</summary>
    public static string Masked(IEnumerable<KeyValuePair<string, string?>> values)
    {
        var node = new JsonObject(values.Select(v => new KeyValuePair<string, JsonNode?>(v.Key, v.Value is null ? null : JsonValue.Create(v.Value))));
        return PersonalDataMasker.MaskNode(node)?.ToJsonString(RunbookDocuments.Json) ?? "{}";
    }

    /// <summary><paramref name="input"/> as JSON to show and keep: personal data masked.</summary>
    public static string Masked(JsonObject input) => PersonalDataMasker.MaskNode(input.DeepClone())?.ToJsonString(RunbookDocuments.Json) ?? "{}";
}
