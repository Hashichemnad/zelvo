using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Reviews;

/// <summary>Where a post-incident review stands (module 24, task P1; product owner decision 16).</summary>
public enum ReviewStatus
{
    /// <summary>Being written by the incident manager (with the AI draft, when the feature is on).</summary>
    Draft,

    /// <summary>Sent for approval; an incident manager approves it or sends it back.</summary>
    InApproval,

    /// <summary>Approved; its texts no longer change, its action items are followed up.</summary>
    Approved,
}

/// <summary>What an action item of a review becomes (decision 16).</summary>
public enum ReviewActionKind
{
    /// <summary>A tracked task (H3's generalised fulfilment tasks, attached to the review).</summary>
    Task,

    /// <summary>A problem (module 16).</summary>
    Problem,

    /// <summary>A change (module 17).</summary>
    Change,

    /// <summary>An item of the continual improvement register (module 25).</summary>
    Improvement,
}

/// <summary>Where an action item is.</summary>
public enum ReviewActionState
{
    /// <summary>Proposed in the review (by the AI or a person); not yet raised.</summary>
    Proposed,

    /// <summary>Raised as its task, problem, change or improvement item.</summary>
    Raised,

    /// <summary>Left out by the incident manager.</summary>
    Dismissed,
}

/// <summary>
/// A post-incident review of a major incident or a P1 (module 24, task P1; decision 16), numbered
/// <c>PIR-000123</c>, one per incident. Zelvo builds the timeline and the impact from the incident's
/// own records (audit history, major-incident updates, conversation, chats, alerts, changes and
/// child incidents); the AI feature <c>incidentReview</c>, when set up, drafts the summary, the
/// impact, the root cause and action items, each statement pointing to the timeline entries it
/// rests on. The incident manager (holders of <c>incidents.major</c>) edits it in both languages,
/// sends it for approval and another holder approves it (or the author, when the tenant allows).
/// Staff only (<c>reviews.read</c>); never shown to requesters.
/// </summary>
public sealed class IncidentReview : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Number"/>.</summary>
    public const int NumberMaxLength = 20;

    /// <summary>Maximum length of each language of <see cref="Title"/>.</summary>
    public const int TitleMaxLength = 300;

    /// <summary>Maximum length of each language of the texts (summary, impact, root cause, lessons).</summary>
    public const int TextMaxLength = 10_000;

    /// <summary>Maximum length of <see cref="ReturnReason"/>.</summary>
    public const int ReasonMaxLength = 2000;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Its number, for example PIR-000123.</summary>
    public required string Number { get; init; }

    /// <summary>The number's value in the tenant's series.</summary>
    public long Sequence { get; init; }

    /// <summary>The incident reviewed.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Where it stands.</summary>
    public ReviewStatus Status { get; set; } = ReviewStatus.Draft;

    /// <summary>The incident's language (<c>en</c> or <c>ar</c>): the AI drafts in it first, the other on request.</summary>
    public required string Language { get; init; }

    /// <summary>Title in English and Arabic.</summary>
    public LocalizedText Title { get; set; } = new(null, null);

    /// <summary>What happened, in short.</summary>
    public LocalizedText Summary { get; set; } = new(null, null);

    /// <summary>The impact in words (the figures are in <see cref="ImpactFacts"/>).</summary>
    public LocalizedText Impact { get; set; } = new(null, null);

    /// <summary>The root cause as understood.</summary>
    public LocalizedText RootCause { get; set; } = new(null, null);

    /// <summary>What went well and what to do better.</summary>
    public LocalizedText Lessons { get; set; } = new(null, null);

    /// <summary>
    /// The timeline (JSON array) built from the incident's records: each entry with its reference
    /// (<c>e1</c>, …), time, kind, source (kind, id and label), text and whether the incident manager
    /// hid it or added a note.
    /// </summary>
    public string Timeline { get; set; } = "[]";

    /// <summary>The impact figures (JSON object): duration, priority, child incidents, requesters, services, people and SLA results.</summary>
    public string ImpactFacts { get; set; } = "{}";

    /// <summary>The timeline entries each section rests on (JSON object: section → references such as <c>["e3","e7"]</c>).</summary>
    public string Sources { get; set; } = "{}";

    /// <summary>The last AI call that drafted it, in the AI log.</summary>
    public long? AiCallId { get; set; }

    /// <summary>When the AI last drafted it.</summary>
    public DateTimeOffset? DraftedAt { get; set; }

    /// <summary>The languages the AI drafted, for example <c>en</c> or <c>en,ar</c>.</summary>
    public string? DraftedLanguages { get; set; }

    /// <summary>Who started it (null when Zelvo did, for a tenant that requires reviews).</summary>
    public Guid? CreatedById { get; init; }

    /// <summary>Who sent it for approval.</summary>
    public Guid? SubmittedById { get; set; }

    /// <summary>When it was sent for approval.</summary>
    public DateTimeOffset? SubmittedAt { get; set; }

    /// <summary>Why the approver sent it back.</summary>
    public string? ReturnReason { get; set; }

    /// <summary>Who approved it.</summary>
    public Guid? ApprovedById { get; set; }

    /// <summary>When it was approved.</summary>
    public DateTimeOffset? ApprovedAt { get; set; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>
/// An action item of a review (task P1): proposed by the AI or a person, then raised as a tracked
/// task (owner group or person, due date), a problem, a change or an improvement item, or dismissed.
/// </summary>
public sealed class ReviewAction : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of each language of <see cref="Title"/>.</summary>
    public const int TitleMaxLength = 300;

    /// <summary>Maximum length of each language of <see cref="Description"/>.</summary>
    public const int DescriptionMaxLength = 4000;

    /// <summary>Most action items of one review.</summary>
    public const int MaxPerReview = 30;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The review.</summary>
    public Guid ReviewId { get; init; }

    /// <summary>Order in the review.</summary>
    public int Position { get; set; }

    /// <summary>What to do, in English and Arabic.</summary>
    public LocalizedText Title { get; set; } = new(null, null);

    /// <summary>More detail.</summary>
    public LocalizedText Description { get; set; } = new(null, null);

    /// <summary>What it becomes.</summary>
    public ReviewActionKind Kind { get; set; } = ReviewActionKind.Task;

    /// <summary>Where it is.</summary>
    public ReviewActionState State { get; set; } = ReviewActionState.Proposed;

    /// <summary>The group that owns it.</summary>
    public Guid? OwnerGroupId { get; set; }

    /// <summary>The person who owns it.</summary>
    public Guid? OwnerId { get; set; }

    /// <summary>When it is due.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>The timeline entries it rests on (JSON array of references).</summary>
    public string Sources { get; set; } = "[]";

    /// <summary>Proposed by the AI (rather than a person).</summary>
    public bool ProposedByAi { get; init; }

    /// <summary>The task it was raised as.</summary>
    public Guid? TaskId { get; set; }

    /// <summary>The problem or change it was raised as.</summary>
    public Guid? TicketId { get; set; }

    /// <summary>The improvement item it was raised as.</summary>
    public Guid? ImprovementItemId { get; set; }

    /// <summary>Who raised or dismissed it.</summary>
    public Guid? DecidedById { get; set; }

    /// <summary>When it was raised or dismissed.</summary>
    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>The last review number of a tenant.</summary>
public sealed class ReviewNumberSequence : ITenantOwned
{
    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The last number given.</summary>
    public long LastValue { get; set; }
}
