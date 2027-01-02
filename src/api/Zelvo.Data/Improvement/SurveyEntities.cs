using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Data.Improvement;

/// <summary>When a survey is sent (module 25, task P3; product owner decision 19).</summary>
public enum SurveyTrigger
{
    /// <summary>To the requester of a share of resolved tickets of chosen record types, services or groups.</summary>
    AfterResolution,

    /// <summary>To an audience (groups, roles, departments, customer groups), once or on a schedule.</summary>
    Audience,
}

/// <summary>How often an audience survey is sent.</summary>
public enum SurveyFrequency
{
    /// <summary>Once, at its start.</summary>
    Once,

    /// <summary>Every N days.</summary>
    Days,

    /// <summary>Every N weeks.</summary>
    Weeks,

    /// <summary>Every N months.</summary>
    Months,
}

/// <summary>
/// An experience survey (module 25, task P3; decision 19): a C1 form of kind Survey sent after
/// resolution or to an audience, by email, in the app and by WhatsApp or SMS where the person
/// turned them on. Anonymous surveys never link an answer to a person. At most one survey per
/// person per period (Settings → Surveys, 30 days by default).
/// </summary>
public sealed class Survey : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of each language of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 150;

    /// <summary>Maximum length of each language of <see cref="Intro"/>.</summary>
    public const int IntroMaxLength = 2000;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Name in English and Arabic.</summary>
    public LocalizedText Name { get; set; } = new(null, null);

    /// <summary>What the survey is for, shown above the questions.</summary>
    public LocalizedText Intro { get; set; } = new(null, null);

    /// <summary>The survey form (a C1 form of kind Survey); its published version is answered.</summary>
    public Guid FormId { get; set; }

    /// <summary>When it is sent.</summary>
    public SurveyTrigger Trigger { get; set; }

    /// <summary>Whether it is being sent.</summary>
    public bool Active { get; set; }

    /// <summary>Answers are never linked to a person (only the record type, service and group of the ticket are kept).</summary>
    public bool Anonymous { get; set; }

    /// <summary>After resolution: the share of resolved tickets sampled, 1–100 %.</summary>
    public int SamplePercent { get; set; } = 100;

    /// <summary>
    /// After resolution: which tickets, as JSON <c>{"recordTypes":[],"serviceIds":[],"groupIds":[]}</c>;
    /// empty lists match every ticket.
    /// </summary>
    public string Filters { get; set; } = "{}";

    /// <summary>Audience: who, as JSON <c>{"groupIds":[],"roleKeys":[],"departmentIds":[],"customerGroupIds":[]}</c>.</summary>
    public string Audience { get; set; } = "{}";

    /// <summary>Audience: how often.</summary>
    public SurveyFrequency Frequency { get; set; } = SurveyFrequency.Once;

    /// <summary>Audience: every how many days, weeks or months (1–12).</summary>
    public int Interval { get; set; } = 1;

    /// <summary>Audience: when it is sent next; null when done.</summary>
    public DateTimeOffset? NextRunAt { get; set; }

    /// <summary>After resolution: tickets resolved up to this moment were looked at.</summary>
    public DateTimeOffset? CheckedUntil { get; set; }

    /// <summary>Days an invitation can be answered, 1–60.</summary>
    public int ExpiryDays { get; set; } = 14;

    /// <summary>The 0–10 question whose answer is the survey's score.</summary>
    public string? ScoreField { get; set; }

    /// <summary>The 1–5 question whose answer is the effort.</summary>
    public string? EffortField { get; set; }

    /// <summary>A score at or below which a named answer about a ticket raises a complaint for the ticket's group (null: never).</summary>
    public int? FollowUpBelow { get; set; }

    /// <summary>Who made it.</summary>
    public Guid? CreatedById { get; init; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>
/// An invitation to answer a survey (task P3), for one person: after a ticket was resolved, or one
/// occurrence of an audience survey. It records that the person was asked and answered (for the
/// frequency limit and one answer each); for anonymous surveys the answer is not linked to it.
/// </summary>
public sealed class SurveyInvitation : ITenantOwned
{
    /// <summary>Maximum length of <see cref="Occurrence"/>.</summary>
    public const int OccurrenceMaxLength = 60;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The survey.</summary>
    public Guid SurveyId { get; init; }

    /// <summary>The person asked.</summary>
    public Guid UserId { get; init; }

    /// <summary>The resolved ticket it is about.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>What it is one of: the ticket's id, or the audience run's date; unique per survey and person.</summary>
    public string Occurrence { get; init; } = string.Empty;

    /// <summary>When it was sent.</summary>
    public DateTimeOffset SentAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Until when it can be answered.</summary>
    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>When it was answered.</summary>
    public DateTimeOffset? AnsweredAt { get; set; }
}

/// <summary>
/// An answer to a survey (task P3). Anonymous answers have no person, invitation or ticket, only the
/// record type, service and group, and their day.
/// </summary>
public sealed class SurveyResponse : ITenantOwned, IClientOwned
{
    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Client of a multi-client tenant the row belongs to (module 30); null for the organisation's own.</summary>
    public Guid? ClientId { get; set; }

    /// <summary>The survey.</summary>
    public Guid SurveyId { get; init; }

    /// <summary>The form version answered.</summary>
    public Guid FormVersionId { get; init; }

    /// <summary>The invitation (named surveys only).</summary>
    public Guid? InvitationId { get; init; }

    /// <summary>Who answered (named surveys only).</summary>
    public Guid? UserId { get; init; }

    /// <summary>The ticket it is about (named surveys only).</summary>
    public Guid? TicketId { get; init; }

    /// <summary>The ticket's record type.</summary>
    public TicketType? RecordType { get; init; }

    /// <summary>The ticket's catalog service.</summary>
    public Guid? ServiceId { get; init; }

    /// <summary>The ticket's group.</summary>
    public Guid? GroupId { get; init; }

    /// <summary>The answers, as C1 stores them.</summary>
    public string Answers { get; init; } = "{}";

    /// <summary>The score question's answer, 0–10.</summary>
    public int? Score { get; init; }

    /// <summary>The effort question's answer, 1–5.</summary>
    public int? Effort { get; init; }

    /// <summary>When it was sent (the day only for anonymous answers).</summary>
    public DateTimeOffset SubmittedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>The complaint raised for a low score.</summary>
    public Guid? FollowUpTicketId { get; set; }
}

/// <summary>What an experience target measures (module 25, task P3; decision 19).</summary>
public enum ExperienceMetric
{
    /// <summary>Happiness meter ratings (C6), as a percentage of the scale; higher is better.</summary>
    Happiness,

    /// <summary>A survey's average 0–10 score; higher is better.</summary>
    SurveyScore,

    /// <summary>A survey's average 1–5 effort (1 very easy, 5 very hard); lower is better.</summary>
    Effort,

    /// <summary>The share of resolved tickets that were reopened, in %; lower is better.</summary>
    ReopenRate,

    /// <summary>The share of resolved tickets resolved at the first contact (at most one staff reply, never reopened), in %; higher is better.</summary>
    FirstContactRate,
}

/// <summary>The period an experience target is judged over.</summary>
public enum ExperiencePeriod
{
    /// <summary>Each calendar month.</summary>
    Month,

    /// <summary>Each calendar quarter.</summary>
    Quarter,
}

/// <summary>
/// An experience target, an XLA (module 25, task P3; decision 19): a target on happiness, a survey's
/// score or effort, or the reopen or first-contact rate, for one service or record type or all,
/// met or missed per period, shown beside SLAs in F2.
/// </summary>
public sealed class ExperienceTarget : ITenantOwned, IAuditedEntity
{
    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Name in English and Arabic.</summary>
    public LocalizedText Name { get; set; } = new(null, null);

    /// <summary>What it measures.</summary>
    public ExperienceMetric Metric { get; set; }

    /// <summary>The survey of a score or effort target.</summary>
    public Guid? SurveyId { get; set; }

    /// <summary>Only tickets of this record type (null: all).</summary>
    public TicketType? RecordType { get; set; }

    /// <summary>Only tickets of this catalog service (null: all).</summary>
    public Guid? ServiceId { get; set; }

    /// <summary>The target: at least it for higher-is-better metrics, at most it for effort and the reopen rate.</summary>
    public decimal Target { get; set; }

    /// <summary>The period it is judged over.</summary>
    public ExperiencePeriod Period { get; set; } = ExperiencePeriod.Month;

    /// <summary>Whether it is shown.</summary>
    public bool Active { get; set; } = true;

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}
