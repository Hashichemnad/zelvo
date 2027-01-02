using Zelvo.Data.Auditing;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Connectors;

/// <summary>What a connector connects to (module 14, task E7).</summary>
public enum ConnectorKind
{
    /// <summary>Microsoft Entra ID (Microsoft Graph): users, departments, managers, groups; sign-in through Keycloak.</summary>
    EntraId,

    /// <summary>Active Directory or another LDAP directory; sign-in through Keycloak's LDAP federation.</summary>
    Ldap,

    /// <summary>Microsoft Dynamics 365 (Dataverse Web API).</summary>
    Dynamics365,

    /// <summary>Salesforce (REST API).</summary>
    Salesforce,

    /// <summary>HubSpot (CRM API v3).</summary>
    HubSpot,

    /// <summary>Zoho CRM (API v6).</summary>
    Zoho,

    /// <summary>Any other system with a REST API, set up on screen and called from workflow rules.</summary>
    Rest,
}

/// <summary>
/// A connector of a tenant (module 14, task E7): an identity directory or CRM that Zelvo syncs on
/// a schedule, or a REST API that workflow rules call. Settings that are not secret are JSON; the
/// credential is encrypted with the tenant's data key (<c>Zelvo.Secrets</c>) and never returned.
/// </summary>
public sealed class Connector : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 100;

    /// <summary>Maximum length of <see cref="LastError"/>.</summary>
    public const int ErrorMaxLength = 1000;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>Name shown to administrators.</summary>
    public required string Name { get; set; }

    /// <summary>What it connects to.</summary>
    public ConnectorKind Kind { get; init; }

    /// <summary>Settings as JSON (addresses, ids, mappings, REST operations).</summary>
    public string Settings { get; set; } = "{}";

    /// <summary>The credential, encrypted (client secret, password, token, or a JSON object of several).</summary>
    [SensitiveData]
    public string? CredentialCiphertext { get; set; }

    /// <summary>When the credential was last set.</summary>
    public DateTimeOffset? CredentialSetAt { get; set; }

    /// <summary>Whether it syncs and can be called.</summary>
    public bool Active { get; set; } = true;

    /// <summary>Minutes between syncs (directories and CRMs).</summary>
    public int SyncMinutes { get; set; } = 60;

    /// <summary>The account its notes and the people it creates are attributed to (disabled; never signs in).</summary>
    public Guid? SystemUserId { get; set; }

    /// <summary>When it syncs next.</summary>
    public DateTimeOffset? NextSyncAt { get; set; }

    /// <summary>The worker holding it until then.</summary>
    public DateTimeOffset? LeaseUntil { get; set; }

    /// <summary>When the last sync started.</summary>
    public DateTimeOffset? LastSyncAt { get; set; }

    /// <summary>Whether it worked.</summary>
    public bool? LastSyncSucceeded { get; set; }

    /// <summary>What the last sync did, as JSON counts.</summary>
    public string? LastSyncStats { get; set; }

    /// <summary>Where Zelvo continues reading (a delta link or the last change time), as the source gives it.</summary>
    public string? SyncCursor { get; set; }

    /// <summary>The last error.</summary>
    public string? LastError { get; set; }

    /// <summary>When it was added.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>What a connector link joins.</summary>
public enum ConnectorEntity
{
    /// <summary>A person (user account).</summary>
    User,

    /// <summary>A department.</summary>
    Department,

    /// <summary>A company or account of a CRM, as a customer group.</summary>
    CustomerGroup,

    /// <summary>A ticket and the CRM case or record of another system.</summary>
    Ticket,
}

/// <summary>
/// A Zelvo record and its counterpart in the connected system: who a synced person is there, which
/// CRM case a ticket is. Links stay when a record disappears from the source, so the person is
/// disabled rather than deleted.
/// </summary>
public sealed class ConnectorLink : ITenantOwned
{
    /// <summary>Maximum length of <see cref="ExternalId"/>.</summary>
    public const int ExternalIdMaxLength = 500;

    /// <summary>Sequential id.</summary>
    public long Id { get; init; }

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The connector.</summary>
    public Guid ConnectorId { get; init; }

    /// <summary>What it joins.</summary>
    public ConnectorEntity Entity { get; init; }

    /// <summary>The Zelvo record.</summary>
    public Guid ZelvoId { get; init; }

    /// <summary>Its id in the connected system (object id, GUID, DN, record id).</summary>
    public required string ExternalId { get; init; }

    /// <summary>When the source last had it.</summary>
    public DateTimeOffset SeenAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Whether the sync disabled it because the source no longer has it.</summary>
    public bool Gone { get; set; }
}

/// <summary>What an outgoing connector call does.</summary>
public enum ConnectorCallKind
{
    /// <summary>Creates or updates the ticket's case in a CRM, with a note of the change.</summary>
    CrmCase,

    /// <summary>A REST connector's operation, asked for by a workflow rule.</summary>
    Rest,
}

/// <summary>Where an outgoing connector call stands.</summary>
public enum ConnectorCallStatus
{
    /// <summary>Waits to be sent (or to be tried again).</summary>
    Pending,

    /// <summary>Sent and accepted.</summary>
    Succeeded,

    /// <summary>Given up.</summary>
    Failed,
}

/// <summary>
/// The outbox of connector calls (task E7): queued with the change that asks for them (a ticket of
/// a CRM contact changed, a workflow rule's action) and sent by the worker with retries, never
/// inside the save. Kept 30 days; bodies are in the integration log, masked.
/// </summary>
public sealed class ConnectorCall : ITenantOwned
{
    /// <summary>Maximum length of <see cref="Operation"/>.</summary>
    public const int OperationMaxLength = 60;

    /// <summary>Maximum length of <see cref="Error"/>.</summary>
    public const int ErrorMaxLength = 1000;

    /// <summary>Sequential id.</summary>
    public long Id { get; init; }

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The connector.</summary>
    public Guid ConnectorId { get; init; }

    /// <summary>What it does.</summary>
    public ConnectorCallKind Kind { get; init; }

    /// <summary>A REST connector's operation key, or the CRM change (<c>created</c>, <c>state</c>).</summary>
    public required string Operation { get; init; }

    /// <summary>The ticket.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>The workflow rule that asked for it.</summary>
    public Guid? RuleId { get; init; }

    /// <summary>Where it stands.</summary>
    public ConnectorCallStatus Status { get; set; } = ConnectorCallStatus.Pending;

    /// <summary>Attempts so far.</summary>
    public int Attempts { get; set; }

    /// <summary>When it is sent (again).</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>The worker holding it until then.</summary>
    public DateTimeOffset? LeaseUntil { get; set; }

    /// <summary>HTTP status of the last answer.</summary>
    public int? StatusCode { get; set; }

    /// <summary>Duration of the last attempt.</summary>
    public int? DurationMs { get; set; }

    /// <summary>Why it failed.</summary>
    public string? Error { get; set; }

    /// <summary>When it was queued.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it finished.</summary>
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>How a monitoring tool posts alerts.</summary>
public enum AlertFormat
{
    /// <summary>Prometheus Alertmanager's webhook (several alerts with fingerprints, firing or resolved).</summary>
    Alertmanager,

    /// <summary>Any JSON, read with the source's field mapping (presets for Zabbix and Datadog).</summary>
    Generic,

    /// <summary>Task N1: emails to a mailbox of purpose Alerts, read with the source's parsing rules per sender.</summary>
    Email,

    /// <summary>Task N1: Zelvo's own alert format through <c>POST /events/alerts</c> (permission <c>events.write</c>).</summary>
    Api,
}

/// <summary>
/// A monitoring tool that sends alerts to Zelvo (module 14, task E7; module 22, task N1): Zabbix,
/// Prometheus, Datadog and others post to the source's webhook address with its token (only its
/// SHA-256 is stored), emails arrive through a mailbox of purpose Alerts, and integrations post
/// through the events API. Its alerts are grouped and the event rules decide what they raise.
/// </summary>
public sealed class MonitoringSource : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 100;

    /// <summary>Unique id; part of the webhook address.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>Name shown to administrators and as the incidents' requester.</summary>
    public required string Name { get; set; }

    /// <summary>How alerts arrive.</summary>
    public AlertFormat Format { get; set; }

    /// <summary>The field mapping and severity levels, as JSON.</summary>
    public string Mapping { get; set; } = "{}";

    /// <summary>SHA-256 of the token (hex); the token is shown once.</summary>
    [SensitiveData]
    public required string TokenHash { get; set; }

    /// <summary>
    /// Task N1: the mailbox of purpose Alerts whose emails this source reads (format Email). What
    /// becomes of alerts (incident, group, category, closing on clear) is decided by the event
    /// rules; E7's per-source settings were moved into a rule per source.
    /// </summary>
    public Guid? MailboxId { get; set; }

    /// <summary>Whether alerts are taken.</summary>
    public bool Active { get; set; } = true;

    /// <summary>The source's own account, the requester and author of its incidents and notes (disabled; never signs in).</summary>
    public Guid SystemUserId { get; set; }

    /// <summary>When the last alert came.</summary>
    public DateTimeOffset? LastAlertAt { get; set; }

    /// <summary>When it was added.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>Where a monitoring alert stands (task N1).</summary>
public enum AlertState
{
    /// <summary>Firing.</summary>
    Firing,

    /// <summary>Firing, and its group was acknowledged.</summary>
    Acknowledged,

    /// <summary>Cleared (kept 90 days, longer while its group has an incident).</summary>
    Cleared,

    /// <summary>Task N2: fired in a maintenance window; no incident and no notification.</summary>
    Suppressed,
}

/// <summary>
/// One alert of a source (task E7; a record of its own since task N1): deduplicated by the
/// source's key or a fingerprint, linked to the configuration item the identification rules find,
/// in an alert group whose incident it adds to. The same key again while it is open counts up;
/// clearing and firing again within the flapping period counts as the same alert.
/// </summary>
public sealed class MonitoringAlert : ITenantOwned
{
    /// <summary>Maximum length of <see cref="Key"/>.</summary>
    public const int KeyMaxLength = 300;

    /// <summary>Maximum length of <see cref="Summary"/>.</summary>
    public const int SummaryMaxLength = 200;

    /// <summary>Maximum length of <see cref="Description"/>.</summary>
    public const int DescriptionMaxLength = 4000;

    /// <summary>Maximum length of <see cref="Host"/>, <see cref="IpAddress"/> and <see cref="ResourceId"/>.</summary>
    public const int HostMaxLength = 300;

    /// <summary>Sequential id.</summary>
    public long Id { get; init; }

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The source.</summary>
    public Guid SourceId { get; init; }

    /// <summary>The alert's identity at the source (Alertmanager fingerprint, Zabbix event id, Datadog alert id, or a fingerprint of chosen fields).</summary>
    public required string Key { get; init; }

    /// <summary>The incident it raised or was added to.</summary>
    public Guid? TicketId { get; set; }

    /// <summary>Its group.</summary>
    public Guid? GroupId { get; set; }

    /// <summary>Firing, acknowledged, cleared or suppressed.</summary>
    public AlertState State { get; set; }

    /// <summary>Severity from the source's mapping.</summary>
    public Events.AlertSeverity Severity { get; set; } = Events.AlertSeverity.Medium;

    /// <summary>The source's own severity word.</summary>
    public string? SeverityText { get; set; }

    /// <summary>Impact 1–3 the source's mapping gives (the incident's impact when a rule takes the priority from the severity).</summary>
    public int Impact { get; set; } = 2;

    /// <summary>Urgency 1–3 the source's mapping gives.</summary>
    public int Urgency { get; set; } = 2;

    /// <summary>Title.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Details.</summary>
    public string? Description { get; set; }

    /// <summary>Labels (name → value) as JSON.</summary>
    public string Labels { get; set; } = "{}";

    /// <summary>Host name it named.</summary>
    public string? Host { get; set; }

    /// <summary>IP address it named.</summary>
    public string? IpAddress { get; set; }

    /// <summary>Resource id it named.</summary>
    public string? ResourceId { get; set; }

    /// <summary>The configuration item the identification rules found.</summary>
    public Guid? ConfigurationItemId { get; set; }

    /// <summary>Whether the item was found, not found or ambiguous.</summary>
    public Events.CiMatch CiMatch { get; set; }

    /// <summary>Times it fired.</summary>
    public int Count { get; set; } = 1;

    /// <summary>Times it cleared and fired again within the flapping period.</summary>
    public int FlapCount { get; set; }

    /// <summary>When it first fired.</summary>
    public DateTimeOffset FirstSeenAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last fired or cleared.</summary>
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When it cleared.</summary>
    public DateTimeOffset? ClearedAt { get; set; }

    /// <summary>Task N2: the change whose maintenance window it fired in (while suppressed).</summary>
    public Guid? SuppressedByChangeId { get; set; }

    /// <summary>Task N2: the manual maintenance window it fired in (while suppressed).</summary>
    public Guid? SuppressedByWindowId { get; set; }
}
