using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.StatusPage;

/// <summary>The status a component shows on the public status page (module 26, task N3).</summary>
public enum ComponentStatus
{
    /// <summary>Working as usual.</summary>
    Operational,

    /// <summary>Slower or partly failing for some people.</summary>
    Degraded,

    /// <summary>Unavailable for part of its users or functions.</summary>
    PartialOutage,

    /// <summary>Unavailable.</summary>
    MajorOutage,

    /// <summary>Under planned maintenance.</summary>
    Maintenance,
}

/// <summary>What a status page notice is.</summary>
public enum StatusIncidentKind
{
    /// <summary>Something went wrong.</summary>
    Incident,

    /// <summary>Planned maintenance.</summary>
    Maintenance,
}

/// <summary>Where a status incident or maintenance notice is.</summary>
public enum StatusIncidentState
{
    /// <summary>Incident: being looked into.</summary>
    Investigating,

    /// <summary>Incident: the cause is known.</summary>
    Identified,

    /// <summary>Incident: fixed, being watched.</summary>
    Monitoring,

    /// <summary>Incident: over.</summary>
    Resolved,

    /// <summary>Maintenance: planned.</summary>
    Scheduled,

    /// <summary>Maintenance: under way.</summary>
    InProgress,

    /// <summary>Maintenance: done.</summary>
    Completed,
}

/// <summary>
/// A component of the public status page (module 26, task N3; decision 7 of the Phase 3 plan): a G1
/// business service or application marked "on the status page", with a public name and description
/// in English and Arabic, a group and its place. Its <see cref="Status"/> is what visitors see; Zelvo
/// suggests a status from open major incidents on it or on what it runs on (and, from task N4,
/// from alert groups), and a person publishes it unless the tenant publishes automatically.
/// </summary>
public sealed class StatusComponent : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Maximum length of each language of <see cref="Name"/> and <see cref="Group"/>.</summary>
    public const int NameMaxLength = 120;

    /// <summary>Maximum length of each language of <see cref="Description"/>.</summary>
    public const int DescriptionMaxLength = 500;

    /// <summary>Most components per tenant.</summary>
    public const int MaxPerTenant = 100;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>The business service or application (once per tenant).</summary>
    public Guid ConfigurationItemId { get; init; }

    /// <summary>Public name in English and Arabic.</summary>
    public required LocalizedText Name { get; set; }

    /// <summary>Public description.</summary>
    public LocalizedText Description { get; set; } = new(null, null);

    /// <summary>The group it is shown under (none: ungrouped).</summary>
    public LocalizedText Group { get; set; } = new(null, null);

    /// <summary>Place on the page (lowest first).</summary>
    public int SortOrder { get; set; }

    /// <summary>The published status.</summary>
    public ComponentStatus Status { get; set; } = ComponentStatus.Operational;

    /// <summary>When the published status last changed.</summary>
    public DateTimeOffset StatusChangedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Who published it (none: Zelvo, by automatic publishing or a status incident).</summary>
    public Guid? StatusChangedById { get; set; }

    /// <summary>The status Zelvo suggests, waiting for a person; none when it matches the published one.</summary>
    public ComponentStatus? SuggestedStatus { get; set; }

    /// <summary>The major incident the suggestion comes from.</summary>
    public Guid? SuggestedByTicketId { get; set; }

    /// <summary>The alert group the suggestion comes from (task N4).</summary>
    public Guid? SuggestedByAlertGroupId { get; set; }

    /// <summary>When the suggestion was made.</summary>
    public DateTimeOffset? SuggestedAt { get; set; }

    /// <summary>A suggestion a person dismissed: not suggested again until Zelvo's suggestion changes.</summary>
    public ComponentStatus? DismissedStatus { get; set; }

    /// <summary>Shown on the page.</summary>
    public bool Active { get; set; } = true;

    /// <summary>When it was added.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>
/// A status incident or maintenance notice of the public page (task N3): a bilingual title, the
/// components it touches with the status it gives them, its state and its updates. Started from a
/// major incident (B1) or by hand. Written by staff for the public: it holds no personal data.
/// </summary>
public sealed class StatusIncident : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Maximum length of each language of <see cref="Title"/>.</summary>
    public const int TitleMaxLength = 200;

    /// <summary>Most components per notice.</summary>
    public const int MaxComponents = 50;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>Incident or maintenance.</summary>
    public StatusIncidentKind Kind { get; init; }

    /// <summary>Public title in English and Arabic.</summary>
    public required LocalizedText Title { get; set; }

    /// <summary>Where it is.</summary>
    public StatusIncidentState State { get; set; }

    /// <summary>The status it gives its components while open (Maintenance for maintenance notices).</summary>
    public ComponentStatus Impact { get; set; }

    /// <summary>Components as a JSON list of ids.</summary>
    public string ComponentIds { get; set; } = "[]";

    /// <summary>The major incident it was started from.</summary>
    public Guid? TicketId { get; set; }

    /// <summary>Maintenance: when it is planned to start.</summary>
    public DateTimeOffset? ScheduledStart { get; set; }

    /// <summary>Maintenance: when it is planned to end.</summary>
    public DateTimeOffset? ScheduledEnd { get; set; }

    /// <summary>When it started (incidents: when it was posted; maintenance: when work began).</summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When it was resolved or completed.</summary>
    public DateTimeOffset? ResolvedAt { get; set; }

    /// <summary>Who posted it.</summary>
    public Guid? CreatedById { get; set; }

    /// <summary>When it was posted.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }

    /// <summary>Whether it is over.</summary>
    public bool IsOver => State is StatusIncidentState.Resolved or StatusIncidentState.Completed;
}

/// <summary>An update of a status incident or maintenance notice, in English and Arabic.</summary>
public sealed class StatusIncidentUpdate : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of each language of <see cref="Body"/>.</summary>
    public const int BodyMaxLength = 4000;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The status incident.</summary>
    public Guid StatusIncidentId { get; init; }

    /// <summary>The state it moved the notice to.</summary>
    public StatusIncidentState State { get; init; }

    /// <summary>The update.</summary>
    public required LocalizedText Body { get; init; }

    /// <summary>The major incident timeline update it was posted with (B1's "also requesters").</summary>
    public Guid? MajorIncidentUpdateId { get; init; }

    /// <summary>Who posted it.</summary>
    public Guid? PostedById { get; init; }

    /// <summary>When it was posted.</summary>
    public DateTimeOffset PostedAt { get; init; } = DateTimeOffset.UtcNow;
}
