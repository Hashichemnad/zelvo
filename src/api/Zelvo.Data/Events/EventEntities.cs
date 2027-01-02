using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Workflows;

namespace Zelvo.Data.Events;

/// <summary>
/// How serious an alert is, worked out from the impact and urgency its source's mapping gives
/// (task N1): impact + urgency 2 → Critical, 3 → High, 4 → Medium, 5 → Low, 6 → Info.
/// </summary>
public enum AlertSeverity
{
    /// <summary>Impact 1, urgency 1.</summary>
    Critical,

    /// <summary>Impact and urgency adding up to 3.</summary>
    High,

    /// <summary>Adding up to 4.</summary>
    Medium,

    /// <summary>Adding up to 5.</summary>
    Low,

    /// <summary>Impact 3, urgency 3.</summary>
    Info,
}

/// <summary>Whether an alert's configuration item was found by the identification rules (task N1).</summary>
public enum CiMatch
{
    /// <summary>No item has the alert's host name, address or resource id (or it named none).</summary>
    None,

    /// <summary>Exactly one item: linked.</summary>
    Linked,

    /// <summary>Several items: left unlinked.</summary>
    Ambiguous,
}

/// <summary>Where an alert group stands (task N1).</summary>
public enum AlertGroupState
{
    /// <summary>At least one of its alerts fires.</summary>
    Open,

    /// <summary>Open, and someone acknowledged it with a note.</summary>
    Acknowledged,

    /// <summary>Every alert cleared.</summary>
    Cleared,
}

/// <summary>What the event rules decided for an alert group (task N1).</summary>
public enum AlertGroupOutcome
{
    /// <summary>No rule matched: kept in the console only.</summary>
    Unmatched,

    /// <summary>An incident was raised, or the alert added to the group's incident.</summary>
    Incident,

    /// <summary>A rule adds alerts to the group's incident, and the group has none yet.</summary>
    Waiting,

    /// <summary>A rule notified people only.</summary>
    Notified,

    /// <summary>A rule ignores these alerts.</summary>
    Ignored,

    /// <summary>Task N2: every alert came in a maintenance window.</summary>
    Suppressed,

    /// <summary>Task R2: a rule runs a runbook; an incident is raised only when that does not help.</summary>
    Runbook,
}

/// <summary>
/// Related alerts (task N1, decision 10 of the Phase 3 plan): alerts within the grouping window
/// on the same configuration item, or on items within two CMDB relationship steps of each other,
/// join one group, whose root is the item furthest down the impact chain (the one the others'
/// faults come from). The event rules decide once per group; its incident takes every alert.
/// </summary>
public sealed class AlertGroup : ITenantOwned, IClientOwned
{
    /// <summary>Maximum length of <see cref="Title"/>.</summary>
    public const int TitleMaxLength = 200;

    /// <summary>Maximum length of <see cref="AcknowledgeNote"/>.</summary>
    public const int NoteMaxLength = 1000;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>The first alert's summary.</summary>
    public required string Title { get; set; }

    /// <summary>The highest severity of its alerts.</summary>
    public AlertSeverity Severity { get; set; }

    /// <summary>Open, acknowledged or cleared.</summary>
    public AlertGroupState State { get; set; }

    /// <summary>What the rules decided.</summary>
    public AlertGroupOutcome Outcome { get; set; }

    /// <summary>The item the others' faults come from (furthest down the impact chain).</summary>
    public Guid? RootConfigurationItemId { get; set; }

    /// <summary>Host name of alerts without an item (alerts on the same host group together).</summary>
    public string? Host { get; set; }

    /// <summary>The rule that matched.</summary>
    public Guid? RuleId { get; set; }

    /// <summary>The incident of the group.</summary>
    public Guid? TicketId { get; set; }

    /// <summary>Resolve the incident when every alert cleared (the rule's switch).</summary>
    public bool CloseOnClear { get; set; }

    /// <summary>When the first alert came.</summary>
    public DateTimeOffset OpenedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When the last alert came or changed.</summary>
    public DateTimeOffset LastAlertAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When every alert had cleared.</summary>
    public DateTimeOffset? ClearedAt { get; set; }

    /// <summary>When it was acknowledged.</summary>
    public DateTimeOffset? AcknowledgedAt { get; set; }

    /// <summary>Who acknowledged it.</summary>
    public Guid? AcknowledgedById { get; set; }

    /// <summary>Their note.</summary>
    public string? AcknowledgeNote { get; set; }

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>What an event rule does with the alerts it matches (task N1).</summary>
public enum EventRuleAction
{
    /// <summary>Raise an incident for the group, or add the alert to the group's incident.</summary>
    CreateIncident,

    /// <summary>Add the alert to the group's incident when it has one; otherwise keep it in the console.</summary>
    AddToIncident,

    /// <summary>Tell people only (needs recipients).</summary>
    Notify,

    /// <summary>Keep the alert in the console, no incident and no notification.</summary>
    Ignore,

    /// <summary>Task R2: run the rule's runbook; raise an incident only when the run does not fix it.</summary>
    RunRunbook,
}

/// <summary>
/// An event rule (Settings → Event rules, task N1): ordered, the first active rule whose
/// conditions match decides what a new alert group gets. Conditions in C3's style
/// (<c>source</c>, <c>severity</c>, <c>label.&lt;key&gt;</c>, <c>ciClass</c>,
/// <c>businessService</c>, <c>timeOfDay</c>, <c>title</c>); actions raise an incident, add to the
/// group's incident, notify or ignore; closing the incident when the group clears is a switch of
/// the rule (off by default; E7's per-source switch moved here).
/// </summary>
public sealed class EventRule : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 150;

    /// <summary>Most rules per tenant.</summary>
    public const int MaxRules = 200;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Name in English and Arabic.</summary>
    public required LocalizedText Name { get; set; }

    /// <summary>Order (lowest first).</summary>
    public int Position { get; set; }

    /// <summary>Whether it is used.</summary>
    public bool Active { get; set; } = true;

    /// <summary>All or any conditions.</summary>
    public ConditionMatch Match { get; set; } = ConditionMatch.All;

    /// <summary>The conditions as JSON (a list of field, op, value).</summary>
    public string Conditions { get; set; } = "[]";

    /// <summary>What it does.</summary>
    public EventRuleAction Action { get; set; }

    /// <summary>Group of the incident (else the assignment rules route it).</summary>
    public Guid? GroupId { get; set; }

    /// <summary>Category of the incident.</summary>
    public Guid? CategoryId { get; set; }

    /// <summary>Location of the incident.</summary>
    public Guid? LocationId { get; set; }

    /// <summary>A fixed priority (1–5); empty: from the alert's severity.</summary>
    public int? Priority { get; set; }

    /// <summary>Task R2: the runbook to run (with <see cref="EventRuleAction.RunRunbook"/>, or next to the incident).</summary>
    public Guid? RunbookId { get; set; }

    /// <summary>Also tell these people (B5 recipients: <c>group</c>, <c>groupLeads</c>, <c>user:&lt;id&gt;</c>, <c>group:&lt;id&gt;</c>, <c>groupLeads:&lt;id&gt;</c>, <c>role:&lt;key&gt;</c>) when a group opens.</summary>
    public string Recipients { get; set; } = "[]";

    /// <summary>Resolve the incident when every alert of the group cleared.</summary>
    public bool CloseOnClear { get; set; }

    /// <summary>When it was added.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>
/// Alerts the worker read from an email of an Alerts mailbox (task N1, decision 11), waiting for
/// the API's event job, which groups them and applies the event rules like any other intake.
/// </summary>
public sealed class AlertInboxEntry : ITenantOwned
{
    /// <summary>Sequential id.</summary>
    public long Id { get; init; }

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The monitoring source (format Email).</summary>
    public Guid SourceId { get; init; }

    /// <summary>The alerts, as JSON (a list of <c>IncomingAlert</c>).</summary>
    public required string Alerts { get; init; }

    /// <summary>When it was read.</summary>
    public DateTimeOffset ReceivedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When the event job processed it.</summary>
    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>Failed tries.</summary>
    public int Attempts { get; set; }

    /// <summary>The last failure.</summary>
    public string? Error { get; set; }
}

/// <summary>
/// One alert as an intake hands it to the event engine (task N1): webhooks, email and the API
/// all produce these.
/// </summary>
/// <param name="Key">The alert's identity at the source; empty: a fingerprint of the source's chosen fields.</param>
/// <param name="Cleared">Whether it cleared.</param>
/// <param name="Summary">Title.</param>
/// <param name="Description">Details.</param>
/// <param name="SeverityText">The source's own severity word.</param>
/// <param name="Impact">Impact 1–3 the source's mapping gives.</param>
/// <param name="Urgency">Urgency 1–3.</param>
/// <param name="Host">Host name.</param>
/// <param name="IpAddress">IP address.</param>
/// <param name="ResourceId">Cloud resource id.</param>
/// <param name="Labels">Labels (name → value).</param>
public sealed record IncomingAlert(
    string? Key, bool Cleared, string Summary, string? Description, string? SeverityText, int Impact, int Urgency,
    string? Host = null, string? IpAddress = null, string? ResourceId = null, IReadOnlyDictionary<string, string>? Labels = null)
{
    /// <summary>The severity of an impact and urgency.</summary>
    public static AlertSeverity SeverityOf(int impact, int urgency) => (Math.Clamp(impact, 1, 3) + Math.Clamp(urgency, 1, 3)) switch
    {
        2 => AlertSeverity.Critical,
        3 => AlertSeverity.High,
        4 => AlertSeverity.Medium,
        5 => AlertSeverity.Low,
        _ => AlertSeverity.Info,
    };
}

/// <summary>
/// A manual maintenance window (module 22, task N2; decision 12 of the Phase 3 plan): alerts on its
/// configuration items (and what runs on them), on items of its classes or on what its business
/// services run on, from its start to its end, are kept as Suppressed: no incident, no
/// notification. H3 changes in Scheduled or Implementation open windows of their own without a row.
/// </summary>
public sealed class MaintenanceWindow : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Reason"/>.</summary>
    public const int ReasonMaxLength = 1000;

    /// <summary>Maximum length of each language of <see cref="Title"/>.</summary>
    public const int TitleMaxLength = 150;

    /// <summary>Most items and classes per window.</summary>
    public const int MaxTargets = 50;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>Title in English and Arabic.</summary>
    public required LocalizedText Title { get; set; }

    /// <summary>Why.</summary>
    public string? Reason { get; set; }

    /// <summary>When it starts.</summary>
    public DateTimeOffset StartsAt { get; set; }

    /// <summary>When it ends.</summary>
    public DateTimeOffset EndsAt { get; set; }

    /// <summary>Configuration items (business services among them) as a JSON list of ids.</summary>
    public string ConfigurationItemIds { get; set; } = "[]";

    /// <summary>Configuration item classes as a JSON list of ids (each with the classes below it).</summary>
    public string ClassIds { get; set; } = "[]";

    /// <summary>Who added it.</summary>
    public Guid? CreatedById { get; set; }

    /// <summary>When it was added.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}
