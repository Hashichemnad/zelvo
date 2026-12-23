using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Improvement;

/// <summary>Where a customer voice theme stands (module 25, task P2).</summary>
public enum VoiceThemeStatus
{
    /// <summary>Shown to the improvement team; new records join it.</summary>
    Open,

    /// <summary>A person dismissed it with a reason; its records are not grouped into a theme again.</summary>
    Dismissed,

    /// <summary>A person merged it into another theme (<see cref="VoiceTheme.MergedIntoId"/>); its records moved there.</summary>
    Merged,

    /// <summary>The AI found no shared subject; never shown, kept so the same group is not sent again.</summary>
    NotConfirmed,
}

/// <summary>
/// A theme of complaints and suggestions (module 25, task P2; product owner decision 17): grouped
/// on Zelvo's side by their English and Arabic word forms, then named and described by the AI in
/// both languages (feature <c>voiceThemes</c>). People rename, merge, split and dismiss themes; a
/// theme a person renamed is never renamed by the AI again.
/// </summary>
public sealed class VoiceTheme : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Maximum length of a title in each language.</summary>
    public const int TitleMaxLength = 300;

    /// <summary>Maximum length of a description in each language and of <see cref="DismissReason"/>.</summary>
    public const int TextMaxLength = 2000;

    /// <summary>Most records kept with one theme.</summary>
    public const int MaxRecords = 500;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>Where it stands.</summary>
    public VoiceThemeStatus Status { get; set; } = VoiceThemeStatus.Open;

    /// <summary>Title in English and Arabic.</summary>
    public LocalizedText Title { get; set; } = new(null, null);

    /// <summary>What the records share, in English and Arabic.</summary>
    public LocalizedText Description { get; set; } = new(null, null);

    /// <summary>How sure the AI was, 0–100; null for themes people made by splitting.</summary>
    public int? Confidence { get; set; }

    /// <summary>The AI call that named it, in the AI log.</summary>
    public long? AiCallId { get; set; }

    /// <summary>Records in the theme.</summary>
    public int RecordCount { get; set; }

    /// <summary>When the earliest record was sent.</summary>
    public DateTimeOffset WindowStart { get; set; }

    /// <summary>When the latest record was sent.</summary>
    public DateTimeOffset WindowEnd { get; set; }

    /// <summary>Who last renamed it (the AI no longer names it once a person did).</summary>
    public Guid? EditedById { get; set; }

    /// <summary>The theme it was merged into.</summary>
    public Guid? MergedIntoId { get; set; }

    /// <summary>Why it was dismissed.</summary>
    public string? DismissReason { get; set; }

    /// <summary>Who dismissed or merged it.</summary>
    public Guid? DecidedById { get; set; }

    /// <summary>When it was dismissed or merged.</summary>
    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>A complaint or suggestion in a theme (task P2). A record is in one theme at most.</summary>
public sealed class VoiceThemeRecord : ITenantOwned
{
    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The theme.</summary>
    public Guid ThemeId { get; set; }

    /// <summary>The complaint's or suggestion's ticket.</summary>
    public Guid TicketId { get; init; }

    /// <summary>When it joined the theme.</summary>
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Statuses of an improvement item (module 25, task P2; decision 18).</summary>
public enum ImprovementStatus
{
    /// <summary>Proposed; waiting for a decision.</summary>
    Proposed,

    /// <summary>Approved; to be worked on.</summary>
    Approved,

    /// <summary>Being worked on.</summary>
    InProgress,

    /// <summary>Done; the suggestions linked to it are implemented and their submitters told.</summary>
    Done,

    /// <summary>Rejected, with a reason.</summary>
    Rejected,
}

/// <summary>Where an improvement item came from (decision 18).</summary>
public enum ImprovementSource
{
    /// <summary>A customer voice theme.</summary>
    Theme,

    /// <summary>One or more suggestions.</summary>
    Suggestion,

    /// <summary>A complaint.</summary>
    Complaint,

    /// <summary>A problem (module 16).</summary>
    Problem,

    /// <summary>An action of a post-incident review (module 24).</summary>
    Review,

    /// <summary>A survey result (task P3).</summary>
    Survey,

    /// <summary>Entered by hand.</summary>
    Manual,
}

/// <summary>
/// An item of the continual improvement register (module 25, task P2; ISO/IEC 20000-1 clause 10;
/// product owner decision 18), numbered <c>CSI-000123</c>. When it is done, or a change linked to it
/// closes as successful, the suggestions linked to it are implemented and their submitters told
/// through customer voice's own <c>suggestion.reviewed</c>.
/// </summary>
public sealed class ImprovementItem : ITenantOwned, IClientOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Number"/>.</summary>
    public const int NumberMaxLength = 20;

    /// <summary>Maximum length of a title in each language.</summary>
    public const int TitleMaxLength = 300;

    /// <summary>Maximum length of a description in each language.</summary>
    public const int DescriptionMaxLength = 4000;

    /// <summary>Maximum length of a benefit in each language and of <see cref="RejectionReason"/>.</summary>
    public const int TextMaxLength = 2000;

    /// <summary>Most tickets linked to one item.</summary>
    public const int MaxLinks = 200;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>The number, for example <c>CSI-000123</c>; never reused.</summary>
    public string Number { get; init; } = string.Empty;

    /// <summary>The number's sequence value.</summary>
    public long Sequence { get; init; }

    /// <summary>Title in English and Arabic (at least one).</summary>
    public LocalizedText Title { get; set; } = new(null, null);

    /// <summary>What is to be improved and how, in English and Arabic.</summary>
    public LocalizedText Description { get; set; } = new(null, null);

    /// <summary>Where it came from.</summary>
    public ImprovementSource Source { get; init; }

    /// <summary>The theme it came from.</summary>
    public Guid? ThemeId { get; set; }

    /// <summary>The person who owns it.</summary>
    public Guid? OwnerId { get; set; }

    /// <summary>The group that owns it.</summary>
    public Guid? OwnerGroupId { get; set; }

    /// <summary>When it should be done.</summary>
    public DateOnly? TargetDate { get; set; }

    /// <summary>Where it stands.</summary>
    public ImprovementStatus Status { get; set; } = ImprovementStatus.Proposed;

    /// <summary>Why it was rejected.</summary>
    public string? RejectionReason { get; set; }

    /// <summary>The benefit expected, in English and Arabic.</summary>
    public LocalizedText BenefitExpected { get; set; } = new(null, null);

    /// <summary>The benefit achieved, in English and Arabic; told to the submitters of linked suggestions.</summary>
    public LocalizedText BenefitAchieved { get; set; } = new(null, null);

    /// <summary>Who entered it.</summary>
    public Guid? CreatedById { get; init; }

    /// <summary>When it was entered.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When it was done.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>The target date the owner was told is coming (task M4, <c>improvement.due</c>); once per target date.</summary>
    public DateOnly? DueAlertedFor { get; set; }

    /// <summary>The target date the owner was told has passed (task M4, <c>improvement.overdue</c>); once per target date.</summary>
    public DateOnly? OverdueAlertedFor { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>
/// A ticket linked to an improvement item (task P2): the suggestions and complaints it answers, the
/// problems it relates to and the changes that deliver it.
/// </summary>
public sealed class ImprovementItemTicket : ITenantOwned, IAuditedEntity
{
    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The item.</summary>
    public Guid ItemId { get; init; }

    /// <summary>The linked ticket.</summary>
    public Guid TicketId { get; init; }

    /// <summary>Who linked it.</summary>
    public Guid? LinkedById { get; init; }

    /// <summary>When.</summary>
    public DateTimeOffset LinkedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>Last improvement item number per tenant (task P2).</summary>
public sealed class ImprovementNumberSequence : ITenantOwned
{
    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Last number given.</summary>
    public long LastValue { get; set; }
}
