using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Runbooks;

/// <summary>
/// A runbook (module 29, task R1): approved, versioned steps that fix a known fault through what
/// Zelvo already governs (scripts, connector operations, customers' MCP tools and automation
/// platforms). Only its approved version runs; everything a run may do is in that version.
/// </summary>
public sealed class Runbook : ITenantOwned, IAuditedEntity
{
    /// <summary>Prefix of runbook numbers (<c>RBK-000123</c>).</summary>
    public const string NumberPrefix = "RBK";

    /// <summary>Maximum length of <see cref="Number"/>.</summary>
    public const int NumberMaxLength = 20;

    /// <summary>Maximum length of <see cref="Key"/>.</summary>
    public const int KeyMaxLength = 40;

    /// <summary>Maximum length of each language of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 100;

    /// <summary>Maximum length of each language of <see cref="Description"/>.</summary>
    public const int DescriptionMaxLength = 1000;

    /// <summary>Most runbooks per tenant.</summary>
    public const int MaxPerTenant = 500;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Number (<c>RBK-000123</c>), never reused.</summary>
    public required string Number { get; init; }

    /// <summary>The number as a number.</summary>
    public long Sequence { get; init; }

    /// <summary>Key (never changes).</summary>
    public required string Key { get; init; }

    /// <summary>Name in English and Arabic.</summary>
    public required LocalizedText Name { get; set; }

    /// <summary>What it fixes and when to use it.</summary>
    public LocalizedText Description { get; set; } = new(null, null);

    /// <summary>Whether it may run.</summary>
    public bool Active { get; set; } = true;

    /// <summary>The approved version.</summary>
    public Guid? CurrentVersionId { get; set; }

    /// <summary>The disabled account that writes its notes on tickets.</summary>
    public Guid? SystemUserId { get; set; }

    /// <summary>The number of its last run (<c>RBK-000123/4</c>).</summary>
    public int LastRunNumber { get; set; }

    /// <summary>When it last ran (dry runs left out).</summary>
    public DateTimeOffset? LastRunAt { get; set; }

    /// <summary>Task R2: its approved version has triggers, so new alerts and incidents are held against it.</summary>
    public bool HasTriggers { get; set; }

    /// <summary>Task R2: since when its automatic runs are paused (null: they are not).</summary>
    public DateTimeOffset? AutomaticPausedAt { get; set; }

    /// <summary>Task R2: who paused them; null when the circuit breaker did.</summary>
    public Guid? AutomaticPausedById { get; set; }

    /// <summary>Task R2: when a person let automatic runs go on again; failures before it no longer count.</summary>
    public DateTimeOffset? AutomaticResumedAt { get; set; }

    /// <summary>Who made it.</summary>
    public Guid? CreatedById { get; init; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>The last runbook number of a tenant.</summary>
public sealed class RunbookNumberSequence : ITenantOwned
{
    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The last number given.</summary>
    public long LastValue { get; set; }
}

/// <summary>State of a runbook version.</summary>
public enum RunbookVersionState
{
    /// <summary>Being written; only dry runs.</summary>
    Draft,

    /// <summary>The version that runs.</summary>
    Approved,

    /// <summary>Approved earlier, replaced by a newer one.</summary>
    Superseded,

    /// <summary>A draft thrown away.</summary>
    Discarded,
}

/// <summary>Where a runbook version came from.</summary>
public enum RunbookVersionSource
{
    /// <summary>Written in Zelvo.</summary>
    Manual,

    /// <summary>A connector package of the integration library (task R3).</summary>
    ConnectorPackage,
}

/// <summary>How risky a runbook is; set by the person who approves the version (decision 11 of the Phase 4 plan).</summary>
public enum RunbookRisk
{
    /// <summary>Safe to repeat; may run on its own where allowed.</summary>
    Low,

    /// <summary>A person approves each run (starting it by hand counts).</summary>
    Medium,

    /// <summary>Someone other than the person starting it approves each run.</summary>
    High,
}

/// <summary>A version of a runbook: what it may act on, its inputs and its steps.</summary>
public sealed class RunbookVersion : ITenantOwned, IAuditedEntity
{
    /// <summary>Most steps.</summary>
    public const int MaxSteps = 50;

    /// <summary>Most classes, items or groups each.</summary>
    public const int MaxTargets = 50;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The runbook.</summary>
    public Guid RunbookId { get; init; }

    /// <summary>1, 2, 3 …</summary>
    public int Number { get; init; }

    /// <summary>State.</summary>
    public RunbookVersionState State { get; set; } = RunbookVersionState.Draft;

    /// <summary>Source.</summary>
    public RunbookVersionSource Source { get; init; } = RunbookVersionSource.Manual;

    /// <summary>Configuration item classes it may act on (each with the classes below it).</summary>
    public Guid[] ClassIds { get; set; } = [];

    /// <summary>Configuration items it may act on.</summary>
    public Guid[] ItemIds { get; set; } = [];

    /// <summary>Support groups whose tickets and items it may act on; none: every group's.</summary>
    public Guid[] GroupIds { get; set; } = [];

    /// <summary>Its inputs as JSON.</summary>
    public string Inputs { get; set; } = "[]";

    /// <summary>Its steps as JSON.</summary>
    public string Steps { get; set; } = "[]";

    /// <summary>Task R2: when it may start by itself and within which limits (JSON <c>RunbookAutomatic</c>).</summary>
    public string Automatic { get; set; } = "{}";

    /// <summary>A run changes systems: it is recorded as a standard change (module 17).</summary>
    public bool ChangesSystems { get; set; }

    /// <summary>The standard change template of its runs.</summary>
    public Guid? ChangeTemplateId { get; set; }

    /// <summary>The risk its author (or package) proposes.</summary>
    public RunbookRisk ProposedRisk { get; set; } = RunbookRisk.Medium;

    /// <summary>The risk the approver set.</summary>
    public RunbookRisk? Risk { get; set; }

    /// <summary>SHA-256 of what the version does; a dry run counts only for the content it ran.</summary>
    public string ContentHash { get; set; } = string.Empty;

    /// <summary>Who wrote it.</summary>
    public Guid? CreatedById { get; init; }

    /// <summary>When.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Who changed it last.</summary>
    public Guid? UpdatedById { get; set; }

    /// <summary>When.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Who approved it.</summary>
    public Guid? ApprovedById { get; set; }

    /// <summary>When.</summary>
    public DateTimeOffset? ApprovedAt { get; set; }

    /// <summary>Concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>What started a run.</summary>
public enum RunbookTrigger
{
    /// <summary>A person.</summary>
    Manual,

    /// <summary>A dry run of the editor: nothing is changed.</summary>
    DryRun,

    /// <summary>Task R2: one of its triggers matched an alert group.</summary>
    Alert,

    /// <summary>Task R2: one of its triggers matched a new incident.</summary>
    Incident,

    /// <summary>Task R2: an event rule named it.</summary>
    EventRule,

    /// <summary>Task R2: a workflow rule named it.</summary>
    WorkflowRule,

    /// <summary>Task R2: the AI chose it and the tenant lets the AI start low-risk runbooks.</summary>
    Ai,
}

/// <summary>State of a run.</summary>
public enum RunbookRunStatus
{
    /// <summary>Waiting for the runbook job.</summary>
    Queued,

    /// <summary>Steps are running (or waiting for a time, a check or a job).</summary>
    Running,

    /// <summary>A step waits for a person to confirm.</summary>
    WaitingForPerson,

    /// <summary>A step failed; the steps done before it are being undone.</summary>
    RollingBack,

    /// <summary>Every step succeeded.</summary>
    Succeeded,

    /// <summary>A step failed and there was nothing to undo, or undoing failed too.</summary>
    Failed,

    /// <summary>A step failed and the steps before it were undone.</summary>
    RolledBack,

    /// <summary>A person stopped it.</summary>
    Stopped,

    /// <summary>Task R2: waits for the approval of this run.</summary>
    WaitingApproval,

    /// <summary>Task R2: every step is done; waits for the alerts to clear.</summary>
    Verifying,

    /// <summary>Task R2: an approver refused this run.</summary>
    Rejected,

    /// <summary>Task R2: nobody approved this run in time.</summary>
    Expired,
}

/// <summary>One run of a runbook version.</summary>
public sealed class RunbookRun : ITenantOwned
{
    /// <summary>Maximum length of <see cref="Number"/>.</summary>
    public const int NumberMaxLength = 30;

    /// <summary>Maximum length of <see cref="Error"/>.</summary>
    public const int ErrorMaxLength = 1000;

    /// <summary>Maximum length of <see cref="Code"/>.</summary>
    public const int CodeMaxLength = 64;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The runbook.</summary>
    public Guid RunbookId { get; init; }

    /// <summary>The version.</summary>
    public Guid VersionId { get; init; }

    /// <summary>Number (<c>RBK-000123/4</c>).</summary>
    public required string Number { get; init; }

    /// <summary>What started it.</summary>
    public RunbookTrigger Trigger { get; init; }

    /// <summary>Nothing is changed: scripts run as dry runs, other steps only show their request.</summary>
    public bool DryRun { get; init; }

    /// <summary>State.</summary>
    public RunbookRunStatus Status { get; set; } = RunbookRunStatus.Queued;

    /// <summary>The ticket it is for.</summary>
    public Guid? TicketId { get; set; }

    /// <summary>The alert group it is for.</summary>
    public Guid? AlertGroupId { get; set; }

    /// <summary>The configuration item it acts on.</summary>
    public Guid? ConfigurationItemId { get; set; }

    /// <summary>The change it is recorded as.</summary>
    public Guid? ChangeId { get; set; }

    /// <summary>Whether Zelvo made that change for this run (and closes it).</summary>
    public bool OwnsChange { get; set; }

    /// <summary>The inputs, personal data masked.</summary>
    public string Input { get; set; } = "{}";

    /// <summary>
    /// The unmasked inputs and step outputs later steps need, while the run lasts; emptied when it
    /// ends and never returned by the API.
    /// </summary>
    public string? Working { get; set; }

    /// <summary>SHA-256 of the version's content when it ran.</summary>
    public required string ContentHash { get; init; }

    /// <summary>Who started it.</summary>
    public Guid? RequestedById { get; set; }

    /// <summary>A person asked to stop it.</summary>
    public Guid? StopRequestedById { get; set; }

    /// <summary>Task R2: the event rule or workflow rule that started it.</summary>
    public Guid? RuleId { get; init; }

    /// <summary>Task R2: the dry run made for the approvers of this run.</summary>
    public Guid? PreviewRunId { get; set; }

    /// <summary>Task R2: until when the run waits for its alerts to clear.</summary>
    public DateTimeOffset? VerifyUntil { get; set; }

    /// <summary>Why it ended as it did.</summary>
    public string? Code { get; set; }

    /// <summary>Explanation (masked).</summary>
    public string? Error { get; set; }

    /// <summary>When it was asked for.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When its first step started.</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>When it ended.</summary>
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>When the job looks at it next; null once it ended.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>Until when one job instance works on it.</summary>
    public DateTimeOffset? LeaseUntil { get; set; }

    /// <summary>Whether <paramref name="status"/> is an end.</summary>
    public static bool IsOver(RunbookRunStatus status) =>
        status is RunbookRunStatus.Succeeded or RunbookRunStatus.Failed or RunbookRunStatus.RolledBack or RunbookRunStatus.Stopped
            or RunbookRunStatus.Rejected or RunbookRunStatus.Expired;

    /// <summary>Task R2: triggers that start a run without a person.</summary>
    public static bool IsAutomatic(RunbookTrigger trigger) => trigger is not (RunbookTrigger.Manual or RunbookTrigger.DryRun);
}

/// <summary>Which way a step of a run goes.</summary>
public enum RunbookPhase
{
    /// <summary>The runbook's own steps.</summary>
    Forward,

    /// <summary>Undoing a step.</summary>
    Rollback,
}

/// <summary>State of a run's step.</summary>
public enum RunbookStepStatus
{
    /// <summary>Not reached yet.</summary>
    Pending,

    /// <summary>Running now.</summary>
    Running,

    /// <summary>Waiting for a time, the next try or a job.</summary>
    Waiting,

    /// <summary>Waiting for a person.</summary>
    WaitingForPerson,

    /// <summary>Done.</summary>
    Succeeded,

    /// <summary>Failed.</summary>
    Failed,

    /// <summary>Never reached.</summary>
    Skipped,
}

/// <summary>A step of a run with what was sent and what came back (personal data masked).</summary>
public sealed class RunbookRunStep : ITenantOwned
{
    /// <summary>Maximum length of <see cref="StepKey"/>.</summary>
    public const int KeyMaxLength = 40;

    /// <summary>Maximum length of <see cref="Request"/>.</summary>
    public const int RequestMaxLength = 8000;

    /// <summary>Maximum length of <see cref="ExternalReference"/>.</summary>
    public const int ReferenceMaxLength = 500;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The run.</summary>
    public Guid RunId { get; init; }

    /// <summary>Forward or rollback.</summary>
    public RunbookPhase Phase { get; init; }

    /// <summary>Order within the phase.</summary>
    public int Position { get; init; }

    /// <summary>Key of the runbook's step (a rollback step has the key of the step it undoes).</summary>
    public required string StepKey { get; init; }

    /// <summary>State.</summary>
    public RunbookStepStatus Status { get; set; } = RunbookStepStatus.Pending;

    /// <summary>Tries (checks) and polls (jobs).</summary>
    public int Attempts { get; set; }

    /// <summary>What was sent, or would be sent by a dry run (masked).</summary>
    public string? Request { get; set; }

    /// <summary>What came back as JSON: name → value (masked).</summary>
    public string? Output { get; set; }

    /// <summary>The other system's id of the job it started.</summary>
    public string? ExternalReference { get; set; }

    /// <summary>The script run of a script step.</summary>
    public Guid? ScriptRunId { get; set; }

    /// <summary>Who confirmed or refused.</summary>
    public Guid? DecidedById { get; set; }

    /// <summary>Why it failed.</summary>
    public string? Code { get; set; }

    /// <summary>Explanation (masked).</summary>
    public string? Error { get; set; }

    /// <summary>When it started.</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>When it ended.</summary>
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>What happened that may start a runbook (task R2).</summary>
public enum RunbookSignalKind
{
    /// <summary>A new alert group.</summary>
    AlertGroup,

    /// <summary>A new incident.</summary>
    Incident,

    /// <summary>An event rule named a runbook.</summary>
    EventRule,

    /// <summary>A workflow rule named a runbook.</summary>
    WorkflowRule,
}

/// <summary>
/// Something that may start a runbook (task R2), written with the change that caused it and looked
/// at by the runbook job a moment later: the runbook a rule named, the triggers that match, and the
/// AI's choice among them. Removed once handled.
/// </summary>
public sealed class RunbookSignalEntry : ITenantOwned
{
    /// <summary>Tries while a limit is reached or something fails, before it is given up.</summary>
    public const int MaxAttempts = 10;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>What happened.</summary>
    public RunbookSignalKind Kind { get; init; }

    /// <summary>The alert group.</summary>
    public Guid? AlertGroupId { get; init; }

    /// <summary>The incident.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>The runbook the rule named.</summary>
    public Guid? RunbookId { get; init; }

    /// <summary>The rule.</summary>
    public Guid? RuleId { get; init; }

    /// <summary>When it was written.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it is looked at.</summary>
    public DateTimeOffset DueAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Tries so far.</summary>
    public int Attempts { get; set; }
}

/// <summary>What became of an AI suggestion (task R2).</summary>
public enum RunbookSuggestionState
{
    /// <summary>Shown to agents.</summary>
    Open,

    /// <summary>A person or the tenant's setting started or asked for the run.</summary>
    Used,

    /// <summary>A person dismissed it.</summary>
    Dismissed,
}

/// <summary>
/// The AI's choice of an approved runbook for an incident or alert group (task R2, decision 13):
/// one runbook whose triggers match, with input values checked against its schema. It never holds
/// steps, commands or code.
/// </summary>
public sealed class RunbookSuggestion : ITenantOwned
{
    /// <summary>Maximum length of <see cref="Reason"/>.</summary>
    public const int ReasonMaxLength = 1000;

    /// <summary>Unique id.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The runbook.</summary>
    public Guid RunbookId { get; init; }

    /// <summary>Its version when it was suggested.</summary>
    public Guid VersionId { get; init; }

    /// <summary>The incident.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>The alert group.</summary>
    public Guid? AlertGroupId { get; init; }

    /// <summary>The input values (JSON object).</summary>
    public string Inputs { get; init; } = "{}";

    /// <summary>Why, in the ticket's language.</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>How sure the AI is, in percent.</summary>
    public int Confidence { get; init; }

    /// <summary>Open, used or dismissed.</summary>
    public RunbookSuggestionState State { get; set; }

    /// <summary>The AI call it came from.</summary>
    public long? AiCallId { get; init; }

    /// <summary>The run it led to.</summary>
    public Guid? RunId { get; set; }

    /// <summary>Who decided.</summary>
    public Guid? DecidedById { get; set; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it was decided.</summary>
    public DateTimeOffset? DecidedAt { get; set; }
}
