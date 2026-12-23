using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;
using Zelvo.Data.Workflows;
using Zelvo.Workflows.Rules;

namespace Zelvo.Api.Events;

/// <summary>Zelvo's own alert format for <c>POST /events/alerts</c> (task N1).</summary>
internal static class EventApi
{
    /// <summary>Most alerts per call.</summary>
    public const int MaxAlerts = AlertNormaliser.MaxAlerts;

    /// <summary>
    /// The mapping of the events API: <c>{ "alerts": [{ "key", "status": "firing" | "resolved",
    /// "summary", "description", "severity": "critical" | "high" | "medium" | "low" | "info", "host",
    /// "ip", "resourceId", "labels": { } }] }</c>.
    /// </summary>
    public static AlertMapping Mapping { get; } = new()
    {
        AlertsPath = "alerts", KeyPath = "key", StatusPath = "status", ResolvedValues = ["resolved", "cleared", "ok"], TitlePath = "summary", DescriptionPath = "description",
        SeverityPath = "severity", HostPath = "host", IpAddressPath = "ip", ResourceIdPath = "resourceId", LabelsPath = "labels",
        Severities = new Dictionary<string, AlertLevel>(StringComparer.OrdinalIgnoreCase)
        {
            ["critical"] = new(1, 1), ["high"] = new(1, 2), ["medium"] = new(2, 2), ["low"] = new(2, 3), ["info"] = new(3, 3),
        },
    };
}

/// <summary>A configuration item named in the console.</summary>
internal sealed record EventItem(Guid Id, string Number, string Name);

/// <summary>An incident named in the console.</summary>
internal sealed record EventTicket(Guid Id, string Number, string Title, TicketState State);

/// <summary>A rule named in the console.</summary>
internal sealed record EventRuleRef(Guid Id, LocalizedTextDto Name);

/// <summary>Who acknowledged a group, when, and why.</summary>
internal sealed record EventAcknowledgement(DateTimeOffset At, string? By, string? Note);

/// <summary>An alert of the console.</summary>
internal sealed record AlertResponse(
    long Id, Guid SourceId, string SourceName, string Key, AlertState State, AlertSeverity Severity, string? SeverityText, string Summary, string? Description,
    string? Host, string? IpAddress, string? ResourceId, JsonNode Labels, EventItem? Item, CiMatch CiMatch, int Count, int FlapCount,
    DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, DateTimeOffset? ClearedAt, Guid? GroupId, Guid? TicketId, MaintenanceWindowRef? SuppressedBy = null);

/// <summary>Task N2: the maintenance window an alert was suppressed in: a change or a manual window.</summary>
internal sealed record MaintenanceWindowRef(Guid? Id, Guid? ChangeId, string? ChangeNumber, string Title);

/// <summary>A group of related alerts.</summary>
internal sealed record AlertGroupResponse(
    Guid Id, string Title, AlertSeverity Severity, AlertGroupState State, AlertGroupOutcome Outcome, EventItem? Root, string? Host, EventRuleRef? Rule, EventTicket? Ticket,
    bool CloseOnClear, int AlertCount, int OpenCount, IReadOnlyList<string> Sources, IReadOnlyList<EventItem> Items, EventAcknowledgement? Acknowledged,
    DateTimeOffset OpenedAt, DateTimeOffset LastAlertAt, DateTimeOffset? ClearedAt, string Etag, IReadOnlyList<MaintenanceWindowRef> Windows);

/// <summary>A group with its alerts.</summary>
internal sealed record AlertGroupDetail(AlertGroupResponse Group, IReadOnlyList<AlertResponse> Alerts);

/// <summary>Acknowledging a group.</summary>
public sealed class AcknowledgeRequest
{
    /// <summary>Why, or what is being done (required).</summary>
    [StringLength(AlertGroup.NoteMaxLength)]
    public string? Note { get; init; }
}

/// <summary>Alerts sent through the events API.</summary>
public sealed class EventAlertsRequest
{
    /// <summary>The monitoring source (format Api) the alerts belong to.</summary>
    [Required]
    public Guid? SourceId { get; init; }

    /// <summary>Up to 500 alerts in Zelvo's format.</summary>
    [Required]
    public JsonElement? Alerts { get; init; }
}

/// <summary>An event rule as administrators see it.</summary>
internal sealed record EventRuleResponse(
    Guid Id, LocalizedTextDto Name, int Position, bool Active, ConditionMatch Match, IReadOnlyList<WorkflowCondition> Conditions, EventRuleAction Action,
    Guid? GroupId, Guid? CategoryId, Guid? LocationId, int? Priority, IReadOnlyList<string> Recipients, bool CloseOnClear, DateTimeOffset UpdatedAt, string Etag, Guid? RunbookId = null)
{
    public static EventRuleResponse From(EventRule r) => new(
        r.Id, LocalizedTextDto.From(r.Name), r.Position, r.Active, r.Match, EventConditions.Read(r.Conditions), r.Action, r.GroupId, r.CategoryId, r.LocationId, r.Priority,
        EventEngine.RecipientsOf(r), r.CloseOnClear, r.UpdatedAt, $"\"{r.Version}\"", r.RunbookId);
}

/// <summary>Adds or changes an event rule.</summary>
public sealed class EventRuleRequest
{
    /// <summary>Name in English and Arabic.</summary>
    [Required]
    public LocalizedTextInput? Name { get; init; }

    /// <summary>Whether it is used (default true).</summary>
    public bool? Active { get; init; }

    /// <summary>All or any conditions.</summary>
    public ConditionMatch? Match { get; init; }

    /// <summary>Conditions (none: every alert).</summary>
    public IReadOnlyList<WorkflowCondition>? Conditions { get; init; }

    /// <summary>What it does.</summary>
    [Required]
    public EventRuleAction? Action { get; init; }

    /// <summary>Group of the incident (empty: the assignment rules).</summary>
    public Guid? GroupId { get; init; }

    /// <summary>Category of the incident.</summary>
    public Guid? CategoryId { get; init; }

    /// <summary>Location of the incident.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>Fixed priority 1–5; empty: from the alert's severity.</summary>
    [Range(1, 5)]
    public int? Priority { get; init; }

    /// <summary>People to notify when a group opens (B5 recipients).</summary>
    public IReadOnlyList<string>? Recipients { get; init; }

    /// <summary>Resolve the incident when every alert of the group cleared.</summary>
    public bool? CloseOnClear { get; init; }

    /// <summary>Task R2: the approved runbook to run (needed with RunRunbook; optional next to an incident).</summary>
    public Guid? RunbookId { get; init; }
}

/// <summary>New order of the rules.</summary>
public sealed class EventRuleOrderRequest
{
    /// <summary>Every rule's id, first first.</summary>
    [Required]
    public IReadOnlyList<Guid>? Ids { get; init; }
}

/// <summary>The grouping and flapping settings.</summary>
public sealed record EventSettingsDto(
    [property: Range(1, 240)] int GroupingWindowMinutes,
    [property: Range(0, 240)] int FlapMinutes);

/// <summary>
/// Event management (module 22, task N1): the events API for monitoring integrations, the event
/// console (alert groups with their alerts, items, rule and incident; acknowledge), alerts on
/// incidents, Settings → Event rules and the grouping settings.
/// </summary>
internal static class EventEndpoints
{
    public static RouteGroupBuilder MapZelvoEventEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/events/alerts", ReceiveAsync).WithName("SendAlerts").WithTags("Events").RequireTenant()
            .WithSummary("Sends up to 500 alerts of a monitoring source of format Api in Zelvo's format ({ key, status: firing | resolved, summary, description, severity: critical | high | medium | low | info, host, ip, resourceId, labels }). They are deduplicated, grouped and handled by the event rules. Needs events.write; audited.")
            .RequirePermission(Permissions.EventsWrite).Produces<AlertOutcome>(StatusCodes.Status202Accepted).ProducesValidationProblem();

        var groups = group.MapGroup("/alert-groups").WithTags("Events").RequireTenant();
        groups.MapGet("/", ListAsync).WithName("ListAlertGroups")
            .WithSummary("The event console: groups of related alerts, most recently active first; state open (default: open and acknowledged), cleared or all. Needs events.read.")
            .RequirePermission(Permissions.EventsRead).Produces<PageResult<AlertGroupResponse>>();
        groups.MapGet("/{id:guid}", GetAsync).WithName("GetAlertGroup")
            .WithSummary("A group with its alerts. Needs events.read.")
            .RequirePermission(Permissions.EventsRead).Produces<AlertGroupDetail>();
        groups.MapPost("/{id:guid}/acknowledge", AcknowledgeAsync).WithName("AcknowledgeAlertGroup")
            .WithSummary("Acknowledges an open group with a note (If-Match); its open alerts show as acknowledged. Needs events.read; audited.")
            .RequirePerson().RequirePermission(Permissions.EventsRead).Produces<AlertGroupResponse>().ProducesValidationProblem();

        group.MapGet("/incidents/{id:guid}/alerts", IncidentAlertsAsync).WithName("ListIncidentAlerts").WithTags("Events").RequireTenant()
            .WithSummary("The alerts and alert groups of an incident. Needs events.read and incidents.read.")
            .RequirePermission(Permissions.EventsRead).RequirePermission(Permissions.IncidentsRead).Produces<IReadOnlyList<AlertGroupDetail>>();

        var rules = group.MapGroup("/event-rules").WithTags("Events").RequireTenant();
        rules.MapGet("/", ListRulesAsync).WithName("ListEventRules")
            .WithSummary("Event rules in order; the first active rule whose conditions match decides what a new alert group gets. Needs events.manage.")
            .RequirePermission(Permissions.EventsManage).Produces<IReadOnlyList<EventRuleResponse>>();
        rules.MapPost("/", CreateRuleAsync).WithName("CreateEventRule")
            .WithSummary("Adds a rule at the end. Needs events.manage; audited.")
            .RequirePermission(Permissions.EventsManage).Produces<EventRuleResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        rules.MapPut("/{id:guid}", UpdateRuleAsync).WithName("UpdateEventRule")
            .WithSummary("Changes a rule (If-Match). Groups already opened keep what their rule decided. Needs events.manage; audited.")
            .RequirePermission(Permissions.EventsManage).Produces<EventRuleResponse>().ProducesValidationProblem();
        rules.MapDelete("/{id:guid}", DeleteRuleAsync).WithName("DeleteEventRule")
            .WithSummary("Removes a rule. Needs events.manage; audited.")
            .RequirePermission(Permissions.EventsManage).Produces(StatusCodes.Status204NoContent);
        rules.MapPost("/order", OrderAsync).WithName("OrderEventRules")
            .WithSummary("Puts the rules in a new order. Needs events.manage; audited.")
            .RequirePermission(Permissions.EventsManage).Produces<IReadOnlyList<EventRuleResponse>>().ProducesValidationProblem();

        var settings = group.MapGroup("/settings/events").WithTags("Settings").RequireTenant();
        settings.MapGet("/", GetSettingsAsync).WithName("GetEventSettings")
            .WithSummary("The grouping window and the flapping period in minutes. Needs events.manage.")
            .RequirePermission(Permissions.EventsManage).Produces<EventSettingsDto>();
        settings.MapPut("/", PutSettingsAsync).WithName("PutEventSettings")
            .WithSummary("Changes the grouping window (1–240 minutes, default 10) and the flapping period (0–240, default 15; 0 off). Needs events.manage; audited.")
            .RequirePermission(Permissions.EventsManage).Produces<EventSettingsDto>().ProducesValidationProblem();
        return group.MapMaintenanceWindowEndpoints();
    }

    internal static async Task<IResult> ReceiveAsync(EventAlertsRequest request, ZelvoDbContext db, EventEngine engine, CancellationToken cancellationToken)
    {
        var source = await db.MonitoringSources.SingleOrDefaultAsync(s => s.Id == request.SourceId, cancellationToken);
        if (source is null || source.Format != AlertFormat.Api)
        {
            return UserEndpoints.Validation("sourceId", "Name a monitoring source of format Api.");
        }

        if ((request.Alerts is { ValueKind: JsonValueKind.Array } element ? JsonNode.Parse(element.GetRawText()) as JsonArray : null) is not { Count: > 0 and <= EventApi.MaxAlerts } alerts)
        {
            return UserEndpoints.Validation("alerts", $"Send 1 to {EventApi.MaxAlerts} alerts.");
        }

        if (!source.Active)
        {
            return TypedResults.Accepted((string?)null, new AlertOutcome(0, 0, 0, alerts.Count));
        }

        var incoming = AlertNormaliser.Read(AlertFormat.Generic, EventApi.Mapping, new JsonObject { ["alerts"] = alerts });
        return TypedResults.Accepted((string?)null, await engine.ProcessAsync(source, incoming, cancellationToken));
    }

    internal static async Task<IResult> ListAsync([AsParameters] PageQuery page, string? state, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var query = db.AlertGroups.AsNoTracking();
        query = state switch
        {
            "cleared" => query.Where(g => g.State == AlertGroupState.Cleared),
            "all" => query,
            _ => query.Where(g => g.State != AlertGroupState.Cleared),
        };
        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query.OrderByDescending(g => g.LastAlertAt).ThenBy(g => g.Id).Skip(page.Skip).Take(page.Size).ToListAsync(cancellationToken);
        return TypedResults.Ok(new PageResult<AlertGroupResponse>(await ResponsesAsync(db, rows, cancellationToken), page.Number, page.Size, total));
    }

    internal static async Task<IResult> GetAsync(Guid id, HttpContext http, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var group = await db.AlertGroups.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (group is null)
        {
            return FormsCommon.NotFound("alert-group");
        }

        FormsCommon.SetETag(http, group.Version);
        return TypedResults.Ok(await DetailAsync(db, group, cancellationToken));
    }

    internal static async Task<IResult> AcknowledgeAsync(
        Guid id, AcknowledgeRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken cancellationToken)
    {
        var group = await db.AlertGroups.SingleOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (group is null)
        {
            return FormsCommon.NotFound("alert-group");
        }

        if (!FormsCommon.Matches(http, group.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        var note = request.Note?.Trim();
        if (string.IsNullOrEmpty(note))
        {
            return UserEndpoints.Validation("note", "Say what is being done about it.");
        }

        if (group.State != AlertGroupState.Open)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "group-not-open", "Only open groups can be acknowledged.");
        }

        var now = time.GetUtcNow();
        group.State = AlertGroupState.Acknowledged;
        group.AcknowledgedAt = now;
        group.AcknowledgedById = user.Account!.Id;
        group.AcknowledgeNote = note;
        await db.MonitoringAlerts.Where(a => a.GroupId == group.Id && a.State == AlertState.Firing)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.State, AlertState.Acknowledged), cancellationToken);
        audit.Add(AuditCategory.Change, "events.group-acknowledged", "alert_group", group.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["note"] = note });
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.AlertGroups.AsNoTracking().SingleAsync(g => g.Id == id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok((await ResponsesAsync(db, [saved], cancellationToken))[0]);
    }

    internal static async Task<IResult> IncidentAlertsAsync(Guid id, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Tickets.AnyAsync(t => t.Id == id, cancellationToken))
        {
            return FormsCommon.NotFound("incident");
        }

        var groups = await db.AlertGroups.AsNoTracking().Where(g => g.TicketId == id).OrderBy(g => g.OpenedAt).ToListAsync(cancellationToken);
        var result = new List<AlertGroupDetail>();
        foreach (var group in groups.Take(20))
        {
            result.Add(await DetailAsync(db, group, cancellationToken));
        }

        return TypedResults.Ok(result);
    }

    internal static async Task<IResult> ListRulesAsync(ZelvoDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok((await db.EventRules.AsNoTracking().OrderBy(r => r.Position).ThenBy(r => r.CreatedAt).ToListAsync(cancellationToken)).Select(EventRuleResponse.From).ToList());

    internal static async Task<IResult> CreateRuleAsync(EventRuleRequest request, HttpContext http, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        if (await db.EventRules.CountAsync(cancellationToken) >= EventRule.MaxRules)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "too-many-rules", $"A tenant has at most {EventRule.MaxRules} event rules.");
        }

        var rule = new EventRule { Name = new LocalizedText(null, null) };
        if (await ApplyAsync(rule, request, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        rule.Position = (await db.EventRules.Select(r => (int?)r.Position).MaxAsync(cancellationToken) ?? 0) + 1;
        db.EventRules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.EventRules.AsNoTracking().SingleAsync(r => r.Id == rule.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/event-rules/{rule.Id}", EventRuleResponse.From(saved));
    }

    internal static async Task<IResult> UpdateRuleAsync(Guid id, EventRuleRequest request, HttpContext http, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var rule = await db.EventRules.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rule is null)
        {
            return FormsCommon.NotFound("event-rule");
        }

        if (!FormsCommon.Matches(http, rule.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        if (await ApplyAsync(rule, request, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        rule.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.EventRules.AsNoTracking().SingleAsync(r => r.Id == rule.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok(EventRuleResponse.From(saved));
    }

    internal static async Task<IResult> DeleteRuleAsync(Guid id, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var rule = await db.EventRules.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rule is null)
        {
            return FormsCommon.NotFound("event-rule");
        }

        db.EventRules.Remove(rule);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static async Task<IResult> OrderAsync(EventRuleOrderRequest request, ZelvoDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        var rules = await db.EventRules.ToListAsync(cancellationToken);
        var ids = request.Ids ?? [];
        if (ids.Count != rules.Count || ids.Distinct().Count() != ids.Count || !rules.All(r => ids.Contains(r.Id)))
        {
            return UserEndpoints.Validation("ids", "Name every rule once.");
        }

        for (var i = 0; i < ids.Count; i++)
        {
            rules.Single(r => r.Id == ids[i]).Position = i + 1;
        }

        audit.Add(AuditCategory.Admin, "events.rules-ordered", "event_rule", null, new Dictionary<string, object?>(StringComparer.Ordinal) { ["ids"] = ids });
        await db.SaveChangesAsync(cancellationToken);
        return await ListRulesAsync(db, cancellationToken);
    }

    internal static async Task<IResult> GetSettingsAsync(TenantSettingsStore settings, CancellationToken cancellationToken) =>
        TypedResults.Ok(new EventSettingsDto(await settings.GetAsync(EventSettings.GroupingWindowMinutes, cancellationToken), await settings.GetAsync(EventSettings.FlapMinutes, cancellationToken)));

    internal static async Task<IResult> PutSettingsAsync(EventSettingsDto request, TenantSettingsStore settings, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        if (!EventSettings.GroupingWindowMinutes.IsValid(request.GroupingWindowMinutes))
        {
            return UserEndpoints.Validation("groupingWindowMinutes", "Give 1 to 240 minutes.");
        }

        if (!EventSettings.FlapMinutes.IsValid(request.FlapMinutes))
        {
            return UserEndpoints.Validation("flapMinutes", "Give 0 to 240 minutes.");
        }

        await settings.SetAsync(EventSettings.GroupingWindowMinutes, request.GroupingWindowMinutes, cancellationToken);
        await settings.SetAsync(EventSettings.FlapMinutes, request.FlapMinutes, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await GetSettingsAsync(settings, cancellationToken);
    }

    private static async Task<IResult?> ApplyAsync(EventRule rule, EventRuleRequest request, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var name = FormsCommon.Clean(request.Name);
        if (name is null || !name.HasAnyValue || (name.En?.Length ?? 0) > EventRule.NameMaxLength || (name.Ar?.Length ?? 0) > EventRule.NameMaxLength)
        {
            return UserEndpoints.Validation("name", $"Give a name of at most {EventRule.NameMaxLength} characters in English or Arabic.");
        }

        var conditions = request.Conditions ?? [];
        var problems = EventConditions.Problems(conditions).ToList();
        var recipients = (request.Recipients ?? []).Select(r => r.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (recipients.Count > 20 || recipients.Any(r => r is not ("group" or "groupLeads") && (r is "requester" or "requesterManager" or "assignee" || !RuleDocuments.IsRecipient(r))))
        {
            problems.Add(("recipients", "Choose up to 20 recipients: the rule's group or its team leads, people, groups, team leads of a group or roles."));
        }

        if (request.Action == EventRuleAction.Notify && recipients.Count == 0)
        {
            problems.Add(("recipients", "Say whom to notify."));
        }

        if (recipients.Any(r => r is "group" or "groupLeads") && request.GroupId is null)
        {
            problems.Add(("recipients", "Choose the rule's group to notify its members or team leads."));
        }

        foreach (var c in conditions.Where(c => c.Field == EventConditions.Source))
        {
            var ids = EventConditions.Ids(c).ToList();
            if (await db.MonitoringSources.CountAsync(s => ids.Contains(s.Id), cancellationToken) != ids.Count)
            {
                problems.Add(("conditions", "Choose the tenant's monitoring sources."));
            }
        }

        foreach (var c in conditions.Where(c => c.Field is EventConditions.CiClass))
        {
            var ids = EventConditions.Ids(c).ToList();
            if (await db.CiClasses.CountAsync(x => ids.Contains(x.Id), cancellationToken) != ids.Count)
            {
                problems.Add(("conditions", "Choose the tenant's configuration item classes."));
            }
        }

        foreach (var c in conditions.Where(c => c.Field is EventConditions.BusinessService))
        {
            var ids = EventConditions.Ids(c).ToList();
            if (await db.ConfigurationItems.CountAsync(x => ids.Contains(x.Id), cancellationToken) != ids.Count)
            {
                problems.Add(("conditions", "Choose the tenant's business services."));
            }
        }

        if (request.GroupId is { } group && !await db.SupportGroups.AnyAsync(g => g.Id == group, cancellationToken))
        {
            problems.Add(("groupId", "Choose one of the tenant's groups."));
        }

        // Task R2: automatic runs of module 29.
        if (request.Action == EventRuleAction.RunRunbook && request.RunbookId is null)
        {
            problems.Add(("runbookId", "Choose the runbook to run."));
        }

        if (request.RunbookId is { } runbook && (request.Action is not (EventRuleAction.RunRunbook or EventRuleAction.CreateIncident)
            || !await db.Runbooks.AnyAsync(r => r.Id == runbook && r.CurrentVersionId != null, cancellationToken)))
        {
            problems.Add(("runbookId", "Choose a runbook with an approved version, to run or next to raising an incident."));
        }

        if (request.CategoryId is { } category && !await db.Categories.AnyAsync(c => c.Id == category, cancellationToken))
        {
            problems.Add(("categoryId", "Choose one of the tenant's categories."));
        }

        if (request.LocationId is { } location && !await db.Locations.AnyAsync(l => l.Id == location, cancellationToken))
        {
            problems.Add(("locationId", "Choose one of the tenant's locations."));
        }

        if (problems.Count > 0)
        {
            return TypedResults.ValidationProblem(problems.GroupBy(p => p.Field).ToDictionary(g => g.Key, g => g.Select(p => p.Message).Distinct().ToArray(), StringComparer.Ordinal),
                type: ApiProblem.TypeFor("validation-failed"), extensions: new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = "validation-failed" });
        }

        rule.Name = name;
        rule.Active = request.Active ?? true;
        rule.Match = request.Match ?? ConditionMatch.All;
        rule.Conditions = EventConditions.Write(conditions);
        rule.Action = request.Action!.Value;
        rule.GroupId = request.GroupId;
        rule.CategoryId = request.CategoryId;
        rule.LocationId = request.LocationId;
        rule.Priority = request.Priority;
        rule.Recipients = JsonSerializer.Serialize(recipients);
        rule.CloseOnClear = request.CloseOnClear ?? false;
        rule.RunbookId = request.RunbookId;
        return null;
    }

    private static async Task<AlertGroupDetail> DetailAsync(ZelvoDbContext db, AlertGroup group, CancellationToken cancellationToken)
    {
        var alerts = await db.MonitoringAlerts.AsNoTracking().Where(a => a.GroupId == group.Id).OrderBy(a => a.FirstSeenAt).ThenBy(a => a.Id).Take(500).ToListAsync(cancellationToken);
        var sources = await SourceNamesAsync(db, alerts.Select(a => a.SourceId), cancellationToken);
        var items = await ItemsAsync(db, alerts.Select(a => a.ConfigurationItemId).Append(group.RootConfigurationItemId), cancellationToken);
        var response = (await ResponsesAsync(db, [group], cancellationToken))[0];
        var windows = await WindowRefsAsync(db, alerts, cancellationToken);
        return new AlertGroupDetail(response, [.. alerts.Select(a => Alert(a, sources, items) with { SuppressedBy = RefOf(a, windows) })]);
    }

    internal static AlertResponse Alert(MonitoringAlert a, IReadOnlyDictionary<Guid, string> sources, IReadOnlyDictionary<Guid, EventItem> items) => new(
        a.Id, a.SourceId, sources.GetValueOrDefault(a.SourceId) ?? string.Empty, a.Key, a.State, a.Severity, a.SeverityText, a.Summary, a.Description, a.Host, a.IpAddress, a.ResourceId,
        JsonNode.Parse(a.Labels) ?? new JsonObject(), a.ConfigurationItemId is { } id ? items.GetValueOrDefault(id) : null, a.CiMatch, a.Count, a.FlapCount,
        a.FirstSeenAt, a.LastSeenAt, a.ClearedAt, a.GroupId, a.TicketId);

    internal static async Task<List<AlertGroupResponse>> ResponsesAsync(ZelvoDbContext db, IReadOnlyList<AlertGroup> groups, CancellationToken cancellationToken)
    {
        var ids = groups.Select(g => g.Id).ToList();
        var stats = await db.MonitoringAlerts.AsNoTracking().Where(a => a.GroupId != null && ids.Contains(a.GroupId.Value))
            .Select(a => new { Group = a.GroupId!.Value, a.SourceId, a.ConfigurationItemId, Open = a.State != AlertState.Cleared, a.SuppressedByChangeId, a.SuppressedByWindowId })
            .ToListAsync(cancellationToken);
        var refs = await WindowRefsAsync(db, stats.Select(s => (s.SuppressedByChangeId, s.SuppressedByWindowId)), cancellationToken);
        var sources = await SourceNamesAsync(db, stats.Select(s => s.SourceId), cancellationToken);
        var items = await ItemsAsync(db, stats.Select(s => s.ConfigurationItemId).Concat(groups.Select(g => g.RootConfigurationItemId)), cancellationToken);
        var ruleIds = groups.Select(g => g.RuleId).OfType<Guid>().Distinct().ToList();
        var rules = await db.EventRules.AsNoTracking().Where(r => ruleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);
        var ticketIds = groups.Select(g => g.TicketId).OfType<Guid>().Distinct().ToList();
        var tickets = await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id)).Select(t => new EventTicket(t.Id, t.Number, t.Title, t.State))
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        var people = groups.Select(g => g.AcknowledgedById).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.ErasedAt == null ? u.DisplayName : null, cancellationToken);
        return [.. groups.Select(g =>
        {
            var mine = stats.Where(s => s.Group == g.Id).ToList();
            return new AlertGroupResponse(
                g.Id, g.Title, g.Severity, g.State, g.Outcome, g.RootConfigurationItemId is { } root ? items.GetValueOrDefault(root) : null, g.Host,
                g.RuleId is { } r && rules.TryGetValue(r, out var rule) ? new EventRuleRef(rule.Id, LocalizedTextDto.From(rule.Name)) : null,
                g.TicketId is { } t ? tickets.GetValueOrDefault(t) : null, g.CloseOnClear, mine.Count, mine.Count(s => s.Open),
                [.. mine.Select(s => sources.GetValueOrDefault(s.SourceId) ?? string.Empty).Distinct(StringComparer.Ordinal)],
                [.. mine.Select(s => s.ConfigurationItemId).OfType<Guid>().Distinct().Select(i => items.GetValueOrDefault(i)).OfType<EventItem>()],
                g.AcknowledgedAt is { } at ? new EventAcknowledgement(at, g.AcknowledgedById is { } by ? names.GetValueOrDefault(by) : null, g.AcknowledgeNote) : null,
                g.OpenedAt, g.LastAlertAt, g.ClearedAt, $"\"{g.Version}\"",
                [.. mine.Select(s => RefOf(s.SuppressedByChangeId, s.SuppressedByWindowId, refs)).OfType<MaintenanceWindowRef>().Distinct()]);
        })];
    }

    private static Task<Dictionary<Guid, MaintenanceWindowRef>> WindowRefsAsync(ZelvoDbContext db, IEnumerable<MonitoringAlert> alerts, CancellationToken cancellationToken) =>
        WindowRefsAsync(db, alerts.Select(a => (a.SuppressedByChangeId, a.SuppressedByWindowId)), cancellationToken);

    /// <summary>The changes and manual windows named by suppressed alerts, by id.</summary>
    private static async Task<Dictionary<Guid, MaintenanceWindowRef>> WindowRefsAsync(
        ZelvoDbContext db, IEnumerable<(Guid? Change, Guid? Window)> ids, CancellationToken cancellationToken)
    {
        var list = ids.ToList();
        var changes = list.Select(x => x.Change).OfType<Guid>().Distinct().ToList();
        var windows = list.Select(x => x.Window).OfType<Guid>().Distinct().ToList();
        var result = new Dictionary<Guid, MaintenanceWindowRef>();
        foreach (var c in await db.Tickets.AsNoTracking().Where(t => changes.Contains(t.Id)).Select(t => new { t.Id, t.Number, t.Title }).ToListAsync(cancellationToken))
        {
            result[c.Id] = new MaintenanceWindowRef(null, c.Id, c.Number, c.Title);
        }

        foreach (var w in await db.MaintenanceWindows.AsNoTracking().Where(w => windows.Contains(w.Id)).ToListAsync(cancellationToken))
        {
            result[w.Id] = new MaintenanceWindowRef(w.Id, null, null, w.Title.En ?? w.Title.Ar ?? string.Empty);
        }

        return result;
    }

    private static MaintenanceWindowRef? RefOf(MonitoringAlert a, IReadOnlyDictionary<Guid, MaintenanceWindowRef> refs) =>
        a.State == AlertState.Suppressed ? RefOf(a.SuppressedByChangeId, a.SuppressedByWindowId, refs) : null;

    private static MaintenanceWindowRef? RefOf(Guid? change, Guid? window, IReadOnlyDictionary<Guid, MaintenanceWindowRef> refs) =>
        change is { } c && refs.TryGetValue(c, out var byChange) ? byChange : window is { } w && refs.TryGetValue(w, out var byWindow) ? byWindow : null;

    private static async Task<Dictionary<Guid, string>> SourceNamesAsync(ZelvoDbContext db, IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var list = ids.Distinct().ToList();
        return await db.MonitoringSources.AsNoTracking().Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
    }

    internal static async Task<Dictionary<Guid, EventItem>> ItemsAsync(ZelvoDbContext db, IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return await db.ConfigurationItems.AsNoTracking().Where(i => list.Contains(i.Id)).Select(i => new EventItem(i.Id, i.Number, i.Name)).ToDictionaryAsync(i => i.Id, cancellationToken);
    }
}
