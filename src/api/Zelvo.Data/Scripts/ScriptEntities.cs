using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;

namespace Zelvo.Data.Scripts;

/// <summary>When a script runs on its own (task X1).</summary>
public enum ScriptScheduleKind
{
    /// <summary>Only from workflow rules, actions and by hand.</summary>
    None,

    /// <summary>Every N minutes (<see cref="Script.ScheduleEvery"/>, 5–1440).</summary>
    Minutes,

    /// <summary>Every day at <see cref="Script.ScheduleTime"/> in the tenant's time zone.</summary>
    Daily,

    /// <summary>Every week on <see cref="Script.ScheduleDay"/> (1 Monday … 7 Sunday) at <see cref="Script.ScheduleTime"/>.</summary>
    Weekly,

    /// <summary>Every month on <see cref="Script.ScheduleDay"/> (1–28) at <see cref="Script.ScheduleTime"/>.</summary>
    Monthly,
}

/// <summary>
/// A sandboxed server-side script (module 28, task X1; decisions 1–3 of the Phase 3 plan):
/// JavaScript that runs in the script-runner service with its own integration identity, in versions
/// that run only once approved by someone other than their author.
/// </summary>
public sealed class Script : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Key"/>.</summary>
    public const int KeyMaxLength = 40;

    /// <summary>Maximum length of each language of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 100;

    /// <summary>Maximum length of each language of <see cref="Description"/>.</summary>
    public const int DescriptionMaxLength = 1000;

    /// <summary>Most scripts per tenant.</summary>
    public const int MaxPerTenant = 200;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>Key in rules and packages (<c>employee-lookup</c>); never changes.</summary>
    public required string Key { get; init; }

    /// <summary>Name in English and Arabic.</summary>
    public required LocalizedText Name { get; set; }

    /// <summary>What it does.</summary>
    public LocalizedText Description { get; set; } = new(null, null);

    /// <summary>Inactive scripts never run (rules, schedules and actions skip them).</summary>
    public bool Active { get; set; } = true;

    /// <summary>The script's own integration (an <c>api_clients</c> row of kind Script): its role and scopes are the approved version's.</summary>
    public Guid ApiClientId { get; init; }

    /// <summary>The approved version that runs; null until one is approved.</summary>
    public Guid? CurrentVersionId { get; set; }

    /// <summary>The disabled account that writes the internal notes of its workflow runs.</summary>
    public Guid? SystemUserId { get; set; }

    /// <summary>The app (task K3) whose package brought it, if any.</summary>
    public Guid? AppId { get; set; }

    /// <summary>When it runs on its own.</summary>
    public ScriptScheduleKind ScheduleKind { get; set; } = ScriptScheduleKind.None;

    /// <summary>Minutes between runs for <see cref="ScriptScheduleKind.Minutes"/>.</summary>
    public int? ScheduleEvery { get; set; }

    /// <summary>Time of day (<c>HH:mm</c>, tenant time zone) for daily, weekly and monthly schedules.</summary>
    public string? ScheduleTime { get; set; }

    /// <summary>Day of the week (1–7) or of the month (1–28).</summary>
    public int? ScheduleDay { get; set; }

    /// <summary>The input of scheduled runs (JSON object).</summary>
    public string ScheduleInput { get; set; } = "{}";

    /// <summary>When the next scheduled run is due.</summary>
    public DateTimeOffset? NextRunAt { get; set; }

    /// <summary>While the worker queues the scheduled run.</summary>
    public DateTimeOffset? LeaseUntil { get; set; }

    /// <summary>When it last ran.</summary>
    public DateTimeOffset? LastRunAt { get; set; }

    /// <summary>Who made it.</summary>
    public Guid? CreatedById { get; init; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>Where a version stands.</summary>
public enum ScriptVersionState
{
    /// <summary>Being written; runs only as a test run.</summary>
    Draft,

    /// <summary>Approved: the version that runs.</summary>
    Approved,

    /// <summary>An earlier approved version, kept as history.</summary>
    Superseded,

    /// <summary>A draft that was thrown away, kept as history.</summary>
    Discarded,
}

/// <summary>Where a version came from.</summary>
public enum ScriptVersionSource
{
    /// <summary>Written in Settings → Scripts or through the API.</summary>
    Manual,

    /// <summary>Carried by an app package (task K3), approved with the package.</summary>
    AppPackage,

    /// <summary>Carried by a connector package of the integration library (task X3), approved with the package.</summary>
    ConnectorPackage,
}

/// <summary>
/// A version of a script: its code and what it may reach (inputs, outputs, approved hosts, role
/// and scopes, time limit). What is approved is the whole version, access included.
/// </summary>
public sealed class ScriptVersion : ITenantOwned, IAuditedEntity
{
    /// <summary>Most approved hosts.</summary>
    public const int MaxHosts = 20;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The script.</summary>
    public Guid ScriptId { get; init; }

    /// <summary>1, 2, 3 … per script.</summary>
    public int Number { get; init; }

    /// <summary>The JavaScript code (defines <c>function run(input)</c>).</summary>
    [AuditLengthOnly]
    public string Code { get; set; } = string.Empty;

    /// <summary>The inputs it takes (JSON array of <c>{ key, label, type, required }</c>).</summary>
    public string Inputs { get; set; } = "[]";

    /// <summary>The outputs it returns (JSON array of <c>{ key, label, type }</c>).</summary>
    public string Outputs { get; set; } = "[]";

    /// <summary>Hosts <c>zelvo.http</c> may call (exact host names).</summary>
    public string[] Hosts { get; set; } = [];

    /// <summary>The role its identity acts with.</summary>
    public Guid RoleId { get; set; }

    /// <summary>The permissions of the role it may use (never the ones integrations may not hold).</summary>
    public string[] Scopes { get; set; } = [];

    /// <summary>Time limit in seconds (1–30, default 5).</summary>
    public int TimeoutSeconds { get; set; } = 5;

    /// <summary>Draft, approved, superseded or discarded.</summary>
    public ScriptVersionState State { get; set; } = ScriptVersionState.Draft;

    /// <summary>Written here or carried by an app package.</summary>
    public ScriptVersionSource Source { get; init; } = ScriptVersionSource.Manual;

    /// <summary>Who wrote it.</summary>
    public Guid? CreatedById { get; init; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Who changed it last.</summary>
    public Guid? UpdatedById { get; set; }

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Who approved it.</summary>
    public Guid? ApprovedById { get; set; }

    /// <summary>When it was approved.</summary>
    public DateTimeOffset? ApprovedAt { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; init; }
}

/// <summary>A named secret of a script (<c>zelvo.secrets.get(name)</c>), encrypted with <c>Zelvo.Secrets</c>; never returned by the API.</summary>
public sealed class ScriptSecret : ITenantOwned, IAuditedEntity
{
    /// <summary>Maximum length of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 64;

    /// <summary>Most secrets per script.</summary>
    public const int MaxPerScript = 20;

    /// <summary>Longest value (8 KB).</summary>
    public const int ValueMaxLength = 8 * 1024;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The script.</summary>
    public Guid ScriptId { get; init; }

    /// <summary>The name the script asks for (<c>DIRECTORY_TOKEN</c>).</summary>
    public required string Name { get; init; }

    /// <summary>The value, encrypted.</summary>
    [SensitiveData]
    public required string Value { get; set; }

    /// <summary>Who set it last.</summary>
    public Guid? UpdatedById { get; set; }

    /// <summary>When it was set last.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>What started a run.</summary>
public enum ScriptRunTrigger
{
    /// <summary>A test run of a draft or approved version (dry run: changes refused).</summary>
    Test,

    /// <summary>"Run now" of the approved version by an administrator.</summary>
    Manual,

    /// <summary>The workflow action "Run a script" (task C3).</summary>
    Workflow,

    /// <summary>The script's schedule.</summary>
    Schedule,

    /// <summary>An action of the virtual agent (task V2) or another caller of the API.</summary>
    Action,
}

/// <summary>Where a run stands.</summary>
public enum ScriptRunStatus
{
    /// <summary>Waiting for the worker (workflow and scheduled runs).</summary>
    Queued,

    /// <summary>Being run.</summary>
    Running,

    /// <summary>Finished with an output.</summary>
    Succeeded,

    /// <summary>Failed or refused; see <see cref="ScriptRun.Code"/>.</summary>
    Failed,
}

/// <summary>
/// One run of a script (task X1), kept 30 days: input, output and log with personal data masked,
/// duration, memory and outcome. Its token is the script's identity for this run only.
/// </summary>
public sealed class ScriptRun : ITenantOwned
{
    /// <summary>Length of <see cref="TokenPrefix"/>.</summary>
    public const int TokenPrefixLength = 12;

    /// <summary>Maximum length of <see cref="Error"/>.</summary>
    public const int ErrorMaxLength = 1000;

    /// <summary>Unique id (UUID version 7).</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <inheritdoc />
    public Guid TenantId { get; set; }

    /// <summary>The script.</summary>
    public Guid ScriptId { get; init; }

    /// <summary>The version that ran (null while queued: the approved version at run time runs).</summary>
    public Guid? VersionId { get; set; }

    /// <summary>What started it.</summary>
    public ScriptRunTrigger Trigger { get; init; }

    /// <summary>Changes refused (test runs).</summary>
    public bool DryRun { get; init; }

    /// <summary>Queued, running, succeeded or failed.</summary>
    public ScriptRunStatus Status { get; set; } = ScriptRunStatus.Queued;

    /// <summary>Why it failed (the engine's codes, or <c>rate-limited</c>, <c>script-inactive</c>, <c>no-approved-version</c>, <c>runner-unavailable</c>).</summary>
    public string? Code { get; set; }

    /// <summary>The error, masked.</summary>
    public string? Error { get; set; }

    /// <summary>The input (JSON object), masked once it ran.</summary>
    public string Input { get; set; } = "{}";

    /// <summary>The output (JSON object), masked.</summary>
    public string? Output { get; set; }

    /// <summary>The script's log (JSON array), masked.</summary>
    public string Log { get; set; } = "[]";

    /// <summary>How long it took.</summary>
    public long? DurationMs { get; set; }

    /// <summary>Memory it allocated.</summary>
    public long? MemoryBytes { get; set; }

    /// <summary>Calls it made to the host object.</summary>
    public int? HostCalls { get; set; }

    /// <summary>Workflow runs: the ticket.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>Workflow runs: the rule.</summary>
    public Guid? RuleId { get; init; }

    /// <summary>Workflow runs: the rule's action (inputs and what to do with the outputs), as JSON.</summary>
    public string? Action { get; init; }

    /// <summary>The person who asked for it (test and manual runs).</summary>
    public Guid? RequestedById { get; init; }

    /// <summary>Tries so far (queued runs are retried when the runner is busy or unreachable).</summary>
    public int Attempts { get; set; }

    /// <summary>When a queued run is due.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>While a worker runs it.</summary>
    public DateTimeOffset? LeaseUntil { get; set; }

    /// <summary>The public part of the run's token, used to find it.</summary>
    public string? TokenPrefix { get; set; }

    /// <summary>SHA-256 of the run's token (the token itself is only sent to the runner).</summary>
    [SensitiveData]
    public byte[]? TokenHash { get; set; }

    /// <summary>After this time the token is refused (the run's time limit and a margin).</summary>
    public DateTimeOffset? TokenExpiresAt { get; set; }

    /// <summary>When it was asked for.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>When it started.</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>When it finished.</summary>
    public DateTimeOffset? FinishedAt { get; set; }
}
