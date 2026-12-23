using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Incidents;
using Zelvo.Api.Integrations;
using Zelvo.Api.ServiceDesk;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Live;
using Zelvo.Data.Localization;
using Zelvo.Data.Mcp;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Scripts;

namespace Zelvo.Api.Runbooks;

/// <summary>
/// Operations → Runbooks (module 29, task R1; decisions 9 to 11 of the Phase 4 plan built as
/// recommended): approved, versioned steps that agents run from an incident, an alert group or a
/// configuration item. A version is written as a draft, dry run, and approved by a holder of
/// <c>runbooks.approve</c> other than its author, who sets its risk level. Staff only; audited.
/// </summary>
internal static partial class RunbookEndpoints
{
    public static RouteGroupBuilder MapRunbookEndpoints(this RouteGroupBuilder group)
    {
        // Reading needs any runbook permission (checked in the handlers); people only, never integrations.
        var runbooks = group.MapGroup("/runbooks").WithTags("Runbooks").RequireTenant().RequirePerson();
        runbooks.MapGet("/", ListAsync).WithName("ListRunbooks").RequireAuthorization()
            .WithSummary("The tenant's runbooks with their approved version, risk, draft and last run. Needs runbooks.run, runbooks.manage or runbooks.approve.")
            .Produces<PageResult<RunbookSummary>>();
        runbooks.MapPost("/", CreateAsync).WithName("CreateRunbook").RequirePermission(Permissions.RunbooksManage)
            .WithSummary("Make a runbook: key (never changes), bilingual name and description; it gets a number (RBK-000123). Write its steps as a draft. Needs runbooks.manage; audited.")
            .Produces<RunbookResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        runbooks.MapGet("/{id:guid}", GetAsync).WithName("GetRunbook").RequireAuthorization()
            .WithSummary("A runbook with its approved version, draft (what stops its approval included) and versions. Returns an ETag for If-Match.").Produces<RunbookResponse>();
        runbooks.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateRunbook").RequirePermission(Permissions.RunbooksManage)
            .WithSummary("Change its names or switch it on or off. If-Match; audited.").Produces<RunbookResponse>().ProducesValidationProblem();
        runbooks.MapPut("/{id:guid}/draft", SaveDraftAsync).WithName("SaveRunbookDraft").RequirePermission(Permissions.RunbooksManage)
            .WithSummary("Write the draft (a new version when there is none): what it may act on, inputs, steps, whether it changes systems, proposed risk. Steps pin the script version, connector operation and tool as they are now. Problems are listed, not refused. Audited.")
            .Produces<RunbookResponse>().ProducesValidationProblem();
        runbooks.MapDelete("/{id:guid}/draft", DiscardDraftAsync).WithName("DiscardRunbookDraft").RequirePermission(Permissions.RunbooksManage)
            .WithSummary("Throw the draft away (kept as history). Audited.").Produces<RunbookResponse>();
        runbooks.MapPost("/{id:guid}/dry-run", DryRunAsync).WithName("DryRunRunbook").RequirePermission(Permissions.RunbooksManage)
            .WithSummary("Dry run the draft (or a version): scripts run as dry runs, other steps show the request they would send and nothing is sent, checks use sample output. Answers the run; follow it with GET /runbook-runs/{id}. Audited.")
            .Produces<RunbookRunResponse>(StatusCodes.Status202Accepted).ProducesValidationProblem();
        runbooks.MapPost("/{id:guid}/draft/approve", ApproveAsync).WithName("ApproveRunbookDraft").RequirePermission(Permissions.RunbooksApprove)
            .WithSummary("Approve the draft with a risk level: it becomes the version that runs. Needs runbooks.approve and someone other than its author and last editor (409 four-eyes) unless self-approval is allowed, no problems (422 runbook-invalid) and a dry run of exactly this content that went through (409 dry-run-required). Audited.")
            .Produces<RunbookResponse>().ProducesValidationProblem();
        runbooks.MapGet("/{id:guid}/versions/{versionId:guid}", GetVersionAsync).WithName("GetRunbookVersion").RequireAuthorization()
            .WithSummary("One version with its inputs and steps.").Produces<RunbookVersionResponse>();
        runbooks.MapPost("/{id:guid}/run", RunAsync).WithName("RunRunbook").RequirePermission(Permissions.RunbooksRun)
            .WithSummary("Run the approved version for an incident, an alert group or a configuration item the caller may see. A runbook that changes systems is recorded as a standard change (409 blackout in a blackout period unless changeId names an approved emergency change). Starting it counts as approval for low and medium risk; high risk needs someone else's (409 approval-needed). Audited.")
            .Produces<RunbookRunResponse>(StatusCodes.Status202Accepted).ProducesValidationProblem();
        runbooks.MapGet("/{id:guid}/history", HistoryAsync).WithName("GetRunbookHistory").RequireAuthorization()
            .WithSummary("The runbook's history from the audit log.").Produces<IReadOnlyList<HistoryEntryResponse>>();

        var runs = group.MapGroup("/runbook-runs").WithTags("Runbooks").RequireTenant().RequirePerson();
        runs.MapGet("/", ListRunsAsync).WithName("ListRunbookRuns").RequireAuthorization()
            .WithSummary("Runs, newest first: of a runbook, an incident, an alert group, a configuration item or a change. Needs runbooks.run, runbooks.manage or runbooks.approve.")
            .Produces<PageResult<RunbookRunSummary>>();
        runs.MapGet("/{id:guid}", GetRunAsync).WithName("GetRunbookRun").RequireAuthorization()
            .WithSummary("A run with each step's request and output, personal data masked. Followed live with the runbookChanged message.").Produces<RunbookRunResponse>();
        runs.MapPost("/{id:guid}/confirm", ConfirmAsync).WithName("ConfirmRunbookStep").RequirePermission(Permissions.RunbooksRun)
            .WithSummary("Answer the step that waits for a person: go on, or refuse (the run fails and what it did is undone). Audited.").Produces<RunbookRunResponse>().ProducesValidationProblem();
        runs.MapPost("/{id:guid}/stop", StopAsync).WithName("StopRunbookRun").RequirePermission(Permissions.RunbooksRun)
            .WithSummary("Stop a run after the step it is at. Steps already done are not undone. Audited.").Produces<RunbookRunResponse>();

        group.MapGet("/runbook-choices", ChoicesAsync).WithTags("Runbooks").WithName("ListRunbookChoices").RequireTenant().RequirePerson().RequirePermission(Permissions.RunbooksRun)
            .WithSummary("The runbooks that may run for an incident, alert group or configuration item, with their inputs filled in from it and the items to choose from.")
            .Produces<IReadOnlyList<RunbookChoice>>();
        group.MapGet("/runbook-parts", PartsAsync).WithTags("Runbooks").WithName("ListRunbookParts").RequireTenant().RequirePerson().RequirePermission(Permissions.RunbooksManage)
            .WithSummary("What steps can use: approved scripts with their inputs and outputs, REST connectors with their operations, MCP servers' tools and standard change templates.")
            .Produces<RunbookPartsResponse>();

        var settings = group.MapGroup("/settings/runbooks").WithTags("Runbooks").RequireTenant().RequirePerson();
        settings.MapGet("/", GetSettingsAsync).WithName("GetRunbookSettings").RequirePermission(Permissions.RunbooksManage)
            .WithSummary("Whether authors may approve their own versions, and the settings of automatic runs.").Produces<RunbookSettingsResponse>();
        settings.MapPut("/", PutSettingsAsync).WithName("UpdateRunbookSettings").RequirePermission(Permissions.RunbooksApprove)
            .WithSummary("Change the runbook settings. Audited.").Produces<RunbookSettingsResponse>();
        return group;
    }

    private static IResult Forbidden() => ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "You do not have permission to do this.");

    [GeneratedRegex("^[a-z]([a-z0-9-]{0,38}[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    // ---------------------------------------------------------------- runbooks

    internal static async Task<IResult> ListAsync([AsParameters] PageQuery page, string? q, bool? active, RunbookRisk? risk, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!RunbookAccess.MaySee(user))
        {
            return Forbidden();
        }

        var query = db.Runbooks.AsNoTracking();
        if (q?.Trim() is { Length: > 0 } text)
        {
            var pattern = $"%{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
            query = query.Where(r => EF.Functions.ILike(r.Number, pattern) || EF.Functions.ILike(r.Key, pattern) || EF.Functions.ILike(r.Name.En!, pattern) || EF.Functions.ILike(r.Name.Ar!, pattern));
        }

        if (active is { } on)
        {
            query = query.Where(r => r.Active == on);
        }

        if (risk is { } level)
        {
            query = query.Where(r => db.RunbookVersions.Any(v => v.Id == r.CurrentVersionId && v.Risk == level));
        }

        var total = await query.LongCountAsync(cancellationToken);
        var runbooks = await query.OrderByDescending(r => r.Sequence).Skip(page.Skip).Take(page.Size).ToListAsync(cancellationToken);
        var ids = runbooks.Select(r => r.Id).ToList();
        var versions = await db.RunbookVersions.AsNoTracking().Where(v => ids.Contains(v.RunbookId) && (v.State == RunbookVersionState.Draft || v.State == RunbookVersionState.Approved))
            .Select(v => new { v.RunbookId, v.State, v.Number, v.Risk, v.ChangesSystems }).ToListAsync(cancellationToken);
        var last = await db.RunbookRuns.AsNoTracking().Where(r => ids.Contains(r.RunbookId) && !r.DryRun).GroupBy(r => r.RunbookId)
            .Select(g => g.OrderByDescending(r => r.CreatedAt).Select(r => new { r.RunbookId, r.Id, r.Status, r.CreatedAt }).First()).ToListAsync(cancellationToken);
        return TypedResults.Ok(new PageResult<RunbookSummary>([.. runbooks.Select(r =>
        {
            var approved = versions.FirstOrDefault(v => v.RunbookId == r.Id && v.State == RunbookVersionState.Approved);
            var run = last.FirstOrDefault(l => l.RunbookId == r.Id);
            return new RunbookSummary(r.Id, r.Number, r.Key, LocalizedTextDto.From(r.Name), r.Active, approved?.Number, approved?.Risk, approved?.ChangesSystems ?? false,
                versions.FirstOrDefault(v => v.RunbookId == r.Id && v.State == RunbookVersionState.Draft)?.Number, run?.Id, run?.Status, run?.CreatedAt);
        })], page.Number, page.Size, total));
    }

    internal static async Task<IResult> CreateAsync(CreateRunbookRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, TenantSettingsStore settings,
        CancellationToken cancellationToken)
    {
        var key = request.Key?.Trim() ?? string.Empty;
        if (!KeyPattern().IsMatch(key))
        {
            return UserEndpoints.Validation("key", "Use 1–40 lower-case letters, digits and hyphens, starting with a letter.");
        }

        var (name, description) = (FormsCommon.Clean(request.Name), FormsCommon.Clean(request.Description));
        if (name is null || CheckNames(name, description) is not null)
        {
            return CheckNames(name ?? new(null, null), description)!;
        }

        if (await db.Runbooks.AnyAsync(r => r.Key == key, cancellationToken))
        {
            return FormsCommon.KeyTaken();
        }

        if (await db.Runbooks.CountAsync(cancellationToken) >= Runbook.MaxPerTenant)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "too-many-runbooks", $"An organisation can have at most {Runbook.MaxPerTenant} runbooks.");
        }

        var sequence = await NextNumberAsync(db, tenant.TenantId!.Value, cancellationToken);
        var runbook = new Runbook
        {
            Number = NumberOf(sequence), Sequence = sequence, Key = key, Name = name, Description = description ?? new(null, null), CreatedById = user.Account!.Id,
        };
        db.Runbooks.Add(runbook);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/runbooks/{runbook.Id}", await ResponseAsync(http, db, settings, runbook.Id, user, cancellationToken));
    }

    /// <summary>The next runbook number of the tenant.</summary>
    internal static async Task<long> NextNumberAsync(ZelvoDbContext db, Guid tenantId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<long>($"""
            INSERT INTO runbook_number_sequences (tenant_id, last_value) VALUES ({tenantId}, 1)
            ON CONFLICT (tenant_id) DO UPDATE SET last_value = runbook_number_sequences.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(cancellationToken)).Single();

    /// <summary>A runbook number as shown (<c>RBK-000123</c>).</summary>
    internal static string NumberOf(long sequence) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Runbook.NumberPrefix}-{sequence:D6}");

    internal static async Task<IResult> GetAsync(Guid id, HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, CurrentUser user, CancellationToken cancellationToken) =>
        !RunbookAccess.MaySee(user) ? Forbidden()
        : await db.Runbooks.AnyAsync(r => r.Id == id, cancellationToken) ? TypedResults.Ok(await ResponseAsync(http, db, settings, id, user, cancellationToken)) : FormsCommon.NotFound("runbook");

    internal static async Task<IResult> UpdateAsync(Guid id, UpdateRunbookRequest request, HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, CurrentUser user,
        CancellationToken cancellationToken)
    {
        var runbook = await db.Runbooks.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (runbook is null)
        {
            return FormsCommon.NotFound("runbook");
        }

        if (!FormsCommon.Matches(http, runbook.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        var (name, description) = (FormsCommon.Clean(request.Name), FormsCommon.Clean(request.Description));
        if (CheckNames(name ?? runbook.Name, description) is { } invalid)
        {
            return invalid;
        }

        runbook.Name = name ?? runbook.Name;
        runbook.Description = description ?? runbook.Description;
        runbook.Active = request.Active ?? runbook.Active;
        runbook.UpdatedAt = DateTimeOffset.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FormsCommon.VersionMismatch();
        }

        return TypedResults.Ok(await ResponseAsync(http, db, settings, id, user, cancellationToken));
    }

    internal static async Task<IResult> SaveDraftAsync(Guid id, RunbookDraftRequest request, HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, CurrentUser user, IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var runbook = await db.Runbooks.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (runbook is null)
        {
            return FormsCommon.NotFound("runbook");
        }

        if (await CheckDraftAsync(db, request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var draft = await db.RunbookVersions.SingleOrDefaultAsync(v => v.RunbookId == id && v.State == RunbookVersionState.Draft, cancellationToken);
        if (draft is null)
        {
            var number = await db.RunbookVersions.Where(v => v.RunbookId == id).MaxAsync(v => (int?)v.Number, cancellationToken) ?? 0;
            draft = new RunbookVersion { RunbookId = id, Number = number + 1, CreatedById = user.Account!.Id };
            db.RunbookVersions.Add(draft);
        }

        await ApplyAsync(db, draft, request, cancellationToken);
        draft.UpdatedById = user.Account!.Id;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        runbook.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Admin, "runbooks.draft.saved", "runbook", id.ToString(), VersionDetails(draft));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(http, db, settings, id, user, cancellationToken));
    }

    /// <summary>Writes <paramref name="request"/> to <paramref name="draft"/> with its parts pinned as they are now, and its content's hash.</summary>
    internal static async Task ApplyAsync(ZelvoDbContext db, RunbookVersion draft, RunbookDraftRequest request, CancellationToken cancellationToken)
    {
        var steps = request.Steps ?? [];
        var parts = await RunbookParts.LoadAsync(db, steps, cancellationToken);
        draft.ClassIds = [.. (request.ClassIds ?? []).Distinct()];
        draft.ItemIds = [.. (request.ConfigurationItemIds ?? []).Distinct()];
        draft.GroupIds = [.. (request.GroupIds ?? []).Distinct()];
        draft.Inputs = RunbookDocuments.Write(request.Inputs ?? []);
        draft.Steps = RunbookDocuments.Write(steps.Select(parts.Pin).ToList());
        draft.ChangesSystems = request.ChangesSystems ?? false;
        draft.ChangeTemplateId = draft.ChangesSystems ? request.ChangeTemplateId : null;
        draft.ProposedRisk = request.ProposedRisk ?? RunbookRisk.Medium;
        draft.Automatic = request.Automatic is { } automatic ? RunbookDocuments.Write(automatic with { Triggers = automatic.Triggers ?? [] }) : "{}";
        draft.ContentHash = RunbookDocuments.Hash(draft);
    }

    internal static async Task<IResult> DiscardDraftAsync(Guid id, HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var draft = await db.RunbookVersions.SingleOrDefaultAsync(v => v.RunbookId == id && v.State == RunbookVersionState.Draft, cancellationToken);
        if (draft is null)
        {
            return FormsCommon.NotFound("draft");
        }

        draft.State = RunbookVersionState.Discarded;
        draft.UpdatedById = user.Account!.Id;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Admin, "runbooks.draft.discarded", "runbook", id.ToString(), VersionDetails(draft));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(http, db, settings, id, user, cancellationToken));
    }

    internal static async Task<IResult> ApproveAsync(Guid id, ApproveRunbookRequest request, HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, CurrentUser user, IAuditLog audit,
        CancellationToken cancellationToken)
    {
        if (request.Risk is not { } risk)
        {
            return UserEndpoints.Validation("risk", "Set the risk level: Low, Medium or High.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM runbooks WHERE id = {id} FOR UPDATE", cancellationToken);
        var runbook = await db.Runbooks.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        var draft = runbook is null ? null : await db.RunbookVersions.SingleOrDefaultAsync(v => v.RunbookId == id && v.State == RunbookVersionState.Draft, cancellationToken);
        if (runbook is null || draft is null)
        {
            return FormsCommon.NotFound(runbook is null ? "runbook" : "draft");
        }

        var me = user.Account!.Id;
        if ((me == draft.CreatedById || me == draft.UpdatedById) && !(await settings.GetAsync(RunbookSettings.Settings, cancellationToken)).SelfApproval)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "four-eyes",
                "Someone other than the version's author and last editor approves it (or allow self-approval in Settings → Automation).");
        }

        if (request.ContentHash is { } seen && seen != draft.ContentHash)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "draft-changed", "The draft changed since you opened it. Look at it again.");
        }

        var problems = await ProblemsAsync(db, draft, cancellationToken);
        if (problems.Count > 0)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "The draft cannot be approved.", type: ApiProblem.TypeFor("runbook-invalid"),
                extensions: new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = "runbook-invalid", ["problems"] = problems });
        }

        if (!await DryRunsOf(db, draft).AnyAsync(cancellationToken))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "dry-run-required", "Dry run the draft as it is now first; the dry run must go through.");
        }

        // Two steps, so the one-approved-version index never sees two at once.
        if (await db.RunbookVersions.SingleOrDefaultAsync(v => v.RunbookId == id && v.State == RunbookVersionState.Approved, cancellationToken) is { } previous)
        {
            previous.State = RunbookVersionState.Superseded;
            await db.SaveChangesAsync(cancellationToken);
        }

        var now = DateTimeOffset.UtcNow;
        draft.State = RunbookVersionState.Approved;
        draft.Risk = risk;
        draft.ApprovedById = me;
        draft.ApprovedAt = now;
        runbook.CurrentVersionId = draft.Id;
        runbook.HasTriggers = RunbookDocuments.ReadAutomatic(draft.Automatic) is { Triggers.Count: > 0 };
        runbook.UpdatedAt = now;
        audit.Add(AuditCategory.Admin, "runbooks.version.approved", "runbook", id.ToString(), VersionDetails(draft));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(http, db, settings, id, user, cancellationToken));
    }

    internal static async Task<IResult> GetVersionAsync(Guid id, Guid versionId, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!RunbookAccess.MaySee(user))
        {
            return Forbidden();
        }

        var version = await db.RunbookVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId && v.RunbookId == id, cancellationToken);
        return version is null ? FormsCommon.NotFound("version") : TypedResults.Ok(await VersionResponseAsync(db, version, user, false, cancellationToken));
    }

    internal static async Task<IResult> HistoryAsync(Guid id, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!RunbookAccess.MaySee(user))
        {
            return Forbidden();
        }

        if (!await db.Runbooks.AnyAsync(r => r.Id == id, cancellationToken))
        {
            return FormsCommon.NotFound("runbook");
        }

        var entity = id.ToString();
        var events = await db.AuditEvents.AsNoTracking().Where(e => e.EntityType == "runbook" && e.EntityId == entity).OrderByDescending(e => e.Sequence).Take(500).ToListAsync(cancellationToken);
        var erased = await Privacy.ErasedPeople.AmongAsync(db, events.Select(e => e.ActorId), cancellationToken);
        return TypedResults.Ok(events.Select(e => HistoryEntryResponse.From(e, user) is var entry && Privacy.ErasedPeople.IsErased(e, erased) ? entry with { ActorName = null } : entry).ToList());
    }

    // ---------------------------------------------------------------- runs

    internal static async Task<IResult> DryRunAsync(Guid id, RunRunbookRequest request, ZelvoDbContext db, CurrentUser user, RunbookStarter starter, RunbookApprovals approvals, CancellationToken cancellationToken)
    {
        var runbook = await db.Runbooks.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (runbook is null)
        {
            return FormsCommon.NotFound("runbook");
        }

        var version = request.VersionId is { } versionId
            ? await db.RunbookVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId && v.RunbookId == id, cancellationToken)
            : await db.RunbookVersions.AsNoTracking().Where(v => v.RunbookId == id && (v.State == RunbookVersionState.Draft || v.State == RunbookVersionState.Approved))
                .OrderByDescending(v => v.Number).FirstOrDefaultAsync(cancellationToken);
        if (version is null)
        {
            return FormsCommon.NotFound("version");
        }

        if (await ProblemsAsync(db, version, cancellationToken) is { Count: > 0 } problems)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "The version cannot run yet.", type: ApiProblem.TypeFor("runbook-invalid"),
                extensions: new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = "runbook-invalid", ["problems"] = problems });
        }

        return await StartAsync(db, user, starter, approvals, runbook, version, request, RunbookTrigger.DryRun, null, cancellationToken);
    }

    internal static async Task<IResult> RunAsync(Guid id, RunRunbookRequest request, ZelvoDbContext db, CurrentUser user, RunbookStarter starter, RunbookApprovals approvals, CancellationToken cancellationToken)
    {
        var runbook = await db.Runbooks.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (runbook is null)
        {
            return FormsCommon.NotFound("runbook");
        }

        var version = runbook.CurrentVersionId is { } current ? await db.RunbookVersions.AsNoTracking().SingleAsync(v => v.Id == current, cancellationToken) : null;
        if (version is null || !runbook.Active)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "runbook-unavailable", "The runbook is switched off or has no approved version.");
        }

        // Decision 11: a person's start approves low and medium risk, never high.
        return version.Risk == RunbookRisk.High && request.AskApproval != true
            ? ApiProblem.Create(StatusCodes.Status409Conflict, "approval-needed", "A high-risk runbook needs the approval of each run: ask for it with askApproval.")
            : await StartAsync(db, user, starter, approvals, runbook, version, request, RunbookTrigger.Manual, null, cancellationToken);
    }

    /// <summary>Starts, dry runs or asks for a run as the caller.</summary>
    internal static async Task<IResult> StartAsync(ZelvoDbContext db, CurrentUser user, RunbookStarter starter, RunbookApprovals approvals, Runbook runbook, RunbookVersion version, RunRunbookRequest request,
        RunbookTrigger trigger, Guid? suggestionId, CancellationToken cancellationToken)
    {
        var (target, refused) = await TargetAsync(db, user, version, request.TicketId, request.AlertGroupId, request.ConfigurationItemId, cancellationToken);
        if (refused is not null)
        {
            return refused;
        }

        var start = new RunbookStart(runbook, version, target!, request.Inputs, trigger, user.Account!, request.ChangeId, SuggestionId: suggestionId);
        var (run, refusal) = trigger == RunbookTrigger.Manual && request.AskApproval == true ? await approvals.AskAsync(start, cancellationToken) : await starter.StartAsync(start, cancellationToken);
        return refusal is not null ? Refused(refusal)
            : TypedResults.Accepted($"/api/v1/runbook-runs/{run!.Id}", (await RunResponsesAsync(db, user, [run], true, cancellationToken))[0]);
    }

    /// <summary>A refusal as the API answers it.</summary>
    internal static IResult Refused(RunbookRefusal refusal) =>
        refusal.Field is { } field ? UserEndpoints.Validation(field, refusal.Message) : ApiProblem.Create(refusal.Status, refusal.Code, refusal.Message);

    // The target the caller names, only when they may see it.
    private static async Task<(RunbookTarget? Target, IResult? Refused)> TargetAsync(
        ZelvoDbContext db, CurrentUser user, RunbookVersion version, Guid? ticketId, Guid? alertGroupId, Guid? itemId, CancellationToken cancellationToken)
    {
        if ((ticketId is not null && !user.Has(Permissions.IncidentsRead)) || (alertGroupId is not null && !user.Has(Permissions.EventsRead)) || (itemId is not null && !user.Has(Permissions.CmdbRead)))
        {
            return (null, FormsCommon.NotFound("target"));
        }

        var target = await RunbookTargets.FindAsync(db, version, ticketId, alertGroupId, itemId, cancellationToken);
        return (ticketId is not null && target.Ticket is null) || (alertGroupId is not null && target.AlertGroup is null) || (itemId is not null && target.Item is null)
            ? (null, FormsCommon.NotFound("target")) : (target, null);
    }

    internal static async Task<IResult> ListRunsAsync([AsParameters] PageQuery page, [AsParameters] RunbookRunQuery filter, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!RunbookAccess.MaySee(user))
        {
            return Forbidden();
        }

        var query = db.RunbookRuns.AsNoTracking();
        query = filter.RunbookId is { } runbook ? query.Where(r => r.RunbookId == runbook) : query;
        query = filter.TicketId is { } ticket ? query.Where(r => r.TicketId == ticket) : query;
        query = filter.AlertGroupId is { } alerts ? query.Where(r => r.AlertGroupId == alerts) : query;
        query = filter.ConfigurationItemId is { } item ? query.Where(r => r.ConfigurationItemId == item) : query;
        query = filter.ChangeId is { } change ? query.Where(r => r.ChangeId == change) : query;
        query = filter.Status is { } status ? query.Where(r => r.Status == status) : query;
        query = filter.Open == true ? query.Where(r => r.FinishedAt == null) : query;
        query = filter.DryRun is { } dry ? query.Where(r => r.DryRun == dry) : query;
        var total = await query.LongCountAsync(cancellationToken);
        var runs = await query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Skip(page.Skip).Take(page.Size).ToListAsync(cancellationToken);
        return TypedResults.Ok(new PageResult<RunbookRunSummary>([.. (await RunResponsesAsync(db, user, runs, false, cancellationToken)).Select(r => r.Run)], page.Number, page.Size, total));
    }

    internal static async Task<IResult> GetRunAsync(Guid id, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken) =>
        !RunbookAccess.MaySee(user) ? Forbidden() : await RunResponseAsync(db, user, id, cancellationToken);

    private static async Task<IResult> RunResponseAsync(ZelvoDbContext db, CurrentUser user, Guid id, CancellationToken cancellationToken) =>
        await db.RunbookRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } run
            ? TypedResults.Ok((await RunResponsesAsync(db, user, [run], true, cancellationToken))[0]) : FormsCommon.NotFound("run");

    internal static async Task<IResult> ConfirmAsync(Guid id, ConfirmRunbookRequest request, ZelvoDbContext db, CurrentUser user, IAuditLog audit, RunbookSignal signal, CancellationToken cancellationToken)
    {
        if (request.Confirmed is not { } confirmed)
        {
            return UserEndpoints.Validation("confirmed", "Say whether the run goes on.");
        }

        var run = await db.RunbookRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (run is null)
        {
            return FormsCommon.NotFound("run");
        }

        var now = DateTimeOffset.UtcNow;
        var me = user.Account!.Id;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Only one answer counts, and only while the step still waits.
        var answered = await db.RunbookRunSteps.Where(s => s.RunId == id && s.Status == RunbookStepStatus.WaitingForPerson).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, confirmed ? RunbookStepStatus.Succeeded : RunbookStepStatus.Failed)
            .SetProperty(x => x.Code, confirmed ? null : "refused")
            .SetProperty(x => x.DecidedById, me)
            .SetProperty(x => x.FinishedAt, now), cancellationToken);
        if (answered == 0 || await db.RunbookRuns.Where(r => r.Id == id && r.Status == RunbookRunStatus.WaitingForPerson).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Status, RunbookRunStatus.Running).SetProperty(r => r.NextAttemptAt, now), cancellationToken) == 0)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "not-waiting", "The run is not waiting for a person.");
        }

        audit.Add(AuditCategory.Change, confirmed ? "runbooks.run.confirmed" : "runbooks.run.refused", "runbook", run.RunbookId.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["runId"] = id.ToString(), ["run"] = run.Number });
        await db.SaveChangesAsync(cancellationToken);
        await LiveEvent.NotifyAsync(db, [LiveEvent.RunbookChanged(run.TenantId, id)], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        signal.Wake();
        return await RunResponseAsync(db, user, id, cancellationToken);
    }

    internal static async Task<IResult> StopAsync(Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, RunbookSignal signal, CancellationToken cancellationToken)
    {
        var run = await db.RunbookRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (run is null)
        {
            return FormsCommon.NotFound("run");
        }

        var (now, me) = (DateTimeOffset.UtcNow, user.Account!.Id);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.RunbookRuns.Where(r => r.Id == id && r.FinishedAt == null && r.StopRequestedById == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.StopRequestedById, me).SetProperty(r => r.NextAttemptAt, now), cancellationToken) == 0)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "run-ended", "The run has ended or is already being stopped.");
        }

        audit.Add(AuditCategory.Change, "runbooks.run.stopped", "runbook", run.RunbookId.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["runId"] = id.ToString(), ["run"] = run.Number });
        await db.SaveChangesAsync(cancellationToken);
        await LiveEvent.NotifyAsync(db, [LiveEvent.RunbookChanged(run.TenantId, id)], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        signal.Wake();
        return await RunResponseAsync(db, user, id, cancellationToken);
    }

    internal static async Task<IResult> ChoicesAsync(Guid? ticketId, Guid? alertGroupId, Guid? configurationItemId, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if ((ticketId ?? alertGroupId ?? configurationItemId) is null)
        {
            return UserEndpoints.Validation("ticketId", "Name an incident, an alert group or a configuration item.");
        }

        var approved = await db.Runbooks.AsNoTracking().Where(r => r.Active && r.CurrentVersionId != null)
            .Join(db.RunbookVersions.AsNoTracking(), r => r.CurrentVersionId, v => v.Id, (r, v) => new { Runbook = r, Version = v }).OrderBy(x => x.Runbook.Number).ToListAsync(cancellationToken);
        var classes = await CiClassIndex.LoadAsync(db, cancellationToken);
        var choices = new List<RunbookChoice>();
        foreach (var x in approved)
        {
            var (target, refused) = await TargetAsync(db, user, x.Version, ticketId, alertGroupId, configurationItemId, cancellationToken);
            if (refused is not null)
            {
                return refused;
            }

            var named = configurationItemId is not null;
            var items = named ? [target!.Item!] : await RunbookTargets.CandidatesAsync(db, x.Version, target!.Ticket, target.AlertGroup, cancellationToken);
            var needsItem = x.Version.ItemIds.Length > 0 || x.Version.ClassIds.Length > 0;
            if ((named && !RunbookTargets.ItemAllowed(x.Version, target!.Item!, classes)) || (needsItem && items.Count == 0) || !RunbookTargets.GroupAllowed(x.Version, target!))
            {
                continue;
            }

            var inputs = RunbookDocuments.ReadInputs(x.Version.Inputs);
            var values = await RunbookTargets.ValuesAsync(db, x.Runbook, target!, user.Account, cancellationToken);
            choices.Add(new RunbookChoice(x.Runbook.Id, x.Runbook.Number, LocalizedTextDto.From(x.Runbook.Name), LocalizedTextDto.From(x.Runbook.Description), x.Version.Risk!.Value,
                x.Version.ChangesSystems, RunbookDocuments.ReadSteps(x.Version.Steps).Count, inputs, RunbookTargets.Inputs(inputs, null, values).Input,
                [.. items.Select(i => new RunbookItemRef(i.Id, i.Number, i.Name))], target!.Item?.Id, needsItem));
        }

        return TypedResults.Ok(choices);
    }

    internal static async Task<IResult> PartsAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var scripts = await db.Scripts.AsNoTracking().Where(s => s.Active && s.CurrentVersionId != null)
            .Join(db.ScriptVersions.AsNoTracking(), s => s.CurrentVersionId, v => v.Id, (s, v) => new { s.Id, s.Key, s.Name, v.Number, v.Inputs, v.Outputs }).OrderBy(s => s.Key).ToListAsync(cancellationToken);
        var connectors = await db.Connectors.AsNoTracking().Where(c => c.Active && c.Kind == ConnectorKind.Rest).OrderBy(c => c.Name).ToListAsync(cancellationToken);
        var servers = await db.McpServers.AsNoTracking().Where(s => s.Status == McpServerStatus.Active).OrderBy(s => s.Name).ToListAsync(cancellationToken);
        var templates = await db.ChangeTemplates.AsNoTracking().Where(t => t.Active).OrderBy(t => t.CreatedAt).Select(t => new { t.Id, t.Name }).ToListAsync(cancellationToken);
        return TypedResults.Ok(new RunbookPartsResponse(
            [.. scripts.Select(s => new RunbookScriptPart(s.Id, s.Key, LocalizedTextDto.From(s.Name), s.Number, ScriptDocuments.ReadFields(s.Inputs), ScriptDocuments.ReadFields(s.Outputs)))],
            [.. connectors.Select(c => new RunbookConnectorPart(c.Id, c.Name, [.. (ConnectorSettings.Read(c.Settings).Rest?.Operations ?? []).Select(o => new RunbookOperationPart(
                o.Key, LocalizedTextDto.From(o.Name), o.Method, RestSettings.InputsOf(o), [.. o.Results.Select(r => r.Key)], !string.IsNullOrWhiteSpace(o.ExternalRefPath)))]))],
            [.. servers.Select(s => new RunbookMcpPart(s.Id, s.Name, [.. McpServerToolSetting.Read(s.Tools).Where(t => t.Enabled && !t.Missing)
                .Select(t => new RunbookToolPart(t.Name, t.Title, t.Description, t.ChangesData, PropertiesOf(t.InputSchema)))]))],
            [.. templates.Select(t => NamedRef.From(t.Id, t.Name))]));
    }

    private static List<string> PropertiesOf(JsonElement? schema) =>
        schema is { ValueKind: JsonValueKind.Object } s && s.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object
            ? [.. properties.EnumerateObject().Select(p => p.Name)] : [];

    // ---------------------------------------------------------------- settings

    internal static async Task<IResult> GetSettingsAsync(TenantSettingsStore settings, CancellationToken cancellationToken) =>
        TypedResults.Ok(RunbookSettingsResponse.From(await settings.GetAsync(RunbookSettings.Settings, cancellationToken)));

    internal static async Task<IResult> PutSettingsAsync(RunbookSettingsRequest request, TenantSettingsStore settings, ZelvoDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        var value = await settings.GetAsync(RunbookSettings.Settings, cancellationToken);
        if (request.RunsPerHour is < 1 or > 1000)
        {
            return UserEndpoints.Validation("runsPerHour", "Give 1 to 1,000 runs.");
        }

        value = value with
        {
            SelfApproval = request.SelfApproval ?? value.SelfApproval, RunsPerHour = request.RunsPerHour ?? value.RunsPerHour,
            AiMayStartLowRisk = request.AiMayStartLowRisk ?? value.AiMayStartLowRisk,
        };
        await settings.SetAsync(RunbookSettings.Settings, value, cancellationToken);
        audit.Add(AuditCategory.Admin, "runbooks.settings.changed", "settings", RunbookSettings.Settings.Key, new Dictionary<string, object?>(StringComparer.Ordinal) 
            { ["selfApproval"] = value.SelfApproval, ["runsPerHour"] = value.RunsPerHour, ["aiMayStartLowRisk"] = value.AiMayStartLowRisk });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(RunbookSettingsResponse.From(value));
    }

    // ---------------------------------------------------------------- checks

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem? CheckNames(LocalizedText name, LocalizedText? description) =>
        !name.HasAnyValue || name.En?.Length > Runbook.NameMaxLength || name.Ar?.Length > Runbook.NameMaxLength
            ? UserEndpoints.Validation("name", $"Give a name of at most {Runbook.NameMaxLength} characters in English or Arabic.")
            : description?.En?.Length > Runbook.DescriptionMaxLength || description?.Ar?.Length > Runbook.DescriptionMaxLength
                ? UserEndpoints.Validation("description", $"Use at most {Runbook.DescriptionMaxLength} characters in each language.") : null;

    // A draft may be unfinished, but never larger than the limits or about things that do not exist.
    private static async Task<IResult?> CheckDraftAsync(ZelvoDbContext db, RunbookDraftRequest request, CancellationToken cancellationToken)
    {
        if (request.Steps is { Count: > RunbookVersion.MaxSteps } || (request.Steps ?? []).Any(s => s is null))
        {
            return UserEndpoints.Validation("steps", $"A runbook has at most {RunbookVersion.MaxSteps} steps.");
        }

        if (request.Inputs is { Count: > ScriptField.MaxFields } || (request.Inputs ?? []).Any(i => i is null))
        {
            return UserEndpoints.Validation("inputs", $"A runbook has at most {ScriptField.MaxFields} inputs.");
        }

        if (RunbookDocuments.Write(request.Steps ?? []).Length > 200_000)
        {
            return UserEndpoints.Validation("steps", "The steps are larger than 200 KB.");
        }

        if (request.Automatic is { } automatic && (automatic.Triggers is { Count: > RunbookAutomatic.MaxTriggers } || (automatic.Triggers ?? []).Any(t => t is null)
            || RunbookDocuments.Write(automatic).Length > 50_000))
        {
            return UserEndpoints.Validation("automatic", $"A runbook has at most {RunbookAutomatic.MaxTriggers} triggers.");
        }

        var (classes, items, groups) = ((request.ClassIds ?? []).Distinct().ToList(), (request.ConfigurationItemIds ?? []).Distinct().ToList(), (request.GroupIds ?? []).Distinct().ToList());
        if (classes.Count > RunbookVersion.MaxTargets || await db.CiClasses.CountAsync(c => classes.Contains(c.Id), cancellationToken) != classes.Count)
        {
            return UserEndpoints.Validation("classIds", "Choose existing classes (at most 50).");
        }

        if (items.Count > RunbookVersion.MaxTargets || await db.ConfigurationItems.CountAsync(i => items.Contains(i.Id), cancellationToken) != items.Count)
        {
            return UserEndpoints.Validation("configurationItemIds", "Choose existing configuration items (at most 50).");
        }

        if (groups.Count > RunbookVersion.MaxTargets || await db.SupportGroups.CountAsync(g => groups.Contains(g.Id), cancellationToken) != groups.Count)
        {
            return UserEndpoints.Validation("groupIds", "Choose existing groups (at most 50).");
        }

        return request.ChangeTemplateId is { } template && !await db.ChangeTemplates.AnyAsync(t => t.Id == template, cancellationToken)
            ? UserEndpoints.Validation("changeTemplateId", "Choose an existing standard change template.") : null;
    }

    /// <summary>What stops <paramref name="version"/> from being dry run and approved.</summary>
    internal static async Task<List<RunbookProblem>> ProblemsAsync(ZelvoDbContext db, RunbookVersion version, CancellationToken cancellationToken)
    {
        var steps = RunbookDocuments.ReadSteps(version.Steps);
        var problems = RunbookDocuments.Check(RunbookDocuments.ReadInputs(version.Inputs), steps);
        problems.AddRange((await RunbookParts.LoadAsync(db, steps, cancellationToken)).Check(steps));
        if (version.ChangesSystems && !(version.ChangeTemplateId is { } template && await db.ChangeTemplates.AnyAsync(t => t.Id == template && t.Active, cancellationToken)))
        {
            problems.Add(new(null, "change-template-required"));
        }

        // Task R2: when it may start by itself.
        if (RunbookDocuments.ReadAutomatic(version.Automatic) is { } automatic)
        {
            var wrong = automatic.Problems().ToList();
            problems.AddRange(wrong);
            if (wrong.Count == 0 && await automatic.UnknownAsync(db, cancellationToken) is { } unknown)
            {
                problems.Add(unknown);
            }
        }

        return problems;
    }

    // Dry runs of exactly this content that went through.
    private static IQueryable<RunbookRun> DryRunsOf(ZelvoDbContext db, RunbookVersion version) =>
        db.RunbookRuns.Where(r => r.VersionId == version.Id && r.DryRun && r.ContentHash == version.ContentHash && r.Status == RunbookRunStatus.Succeeded);

    internal static Dictionary<string, object?> VersionDetails(RunbookVersion version) => new(StringComparer.Ordinal)
    {
        ["version"] = version.Number,
        ["contentSha256"] = version.ContentHash,
        ["steps"] = RunbookDocuments.ReadSteps(version.Steps).Count,
        ["changesSystems"] = version.ChangesSystems,
        ["proposedRisk"] = version.ProposedRisk.ToString(),
        ["risk"] = version.Risk?.ToString(),
        ["source"] = version.Source.ToString(),
    };

    // ---------------------------------------------------------------- responses

    internal static async Task<RunbookResponse> ResponseAsync(HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, Guid id, CurrentUser user, CancellationToken cancellationToken)
    {
        var runbook = await db.Runbooks.AsNoTracking().SingleAsync(r => r.Id == id, cancellationToken);
        var versions = await db.RunbookVersions.AsNoTracking().Where(v => v.RunbookId == id).OrderByDescending(v => v.Number).ToListAsync(cancellationToken);
        var names = await IncidentEndpoints.Names(db, versions.Select(v => v.ApprovedById ?? Guid.Empty).Append(runbook.AutomaticPausedById ?? Guid.Empty), cancellationToken);
        var selfApproval = (await settings.GetAsync(RunbookSettings.Settings, cancellationToken)).SelfApproval;
        var draft = versions.FirstOrDefault(v => v.State == RunbookVersionState.Draft);
        var current = versions.FirstOrDefault(v => v.State == RunbookVersionState.Approved);
        FormsCommon.SetETag(http, runbook.Version);
        return new RunbookResponse(runbook.Id, runbook.Number, runbook.Key, LocalizedTextDto.From(runbook.Name), LocalizedTextDto.From(runbook.Description), runbook.Active, runbook.LastRunAt,
            current is null ? null : await VersionResponseAsync(db, current, user, false, cancellationToken),
            draft is null ? null : await VersionResponseAsync(db, draft, user, selfApproval, cancellationToken),
            [.. versions.Select(v => new RunbookVersionSummary(v.Id, v.Number, v.State, v.Source, v.Risk, v.CreatedAt, v.ApprovedAt, v.ApprovedById is { } a ? new PersonResponse(a, names.GetValueOrDefault(a)) : null))],
            runbook.CreatedAt, runbook.UpdatedAt, $"\"{runbook.Version}\"",
            runbook.AutomaticPausedAt, runbook.AutomaticPausedById is { } pausedBy ? new PersonResponse(pausedBy, names.GetValueOrDefault(pausedBy)) : null);
    }

    private static async Task<RunbookVersionResponse> VersionResponseAsync(ZelvoDbContext db, RunbookVersion version, CurrentUser user, bool selfApproval, CancellationToken cancellationToken)
    {
        var isDraft = version.State == RunbookVersionState.Draft;
        var steps = RunbookDocuments.ReadSteps(version.Steps);
        var parts = await RunbookParts.LoadAsync(db, steps, cancellationToken);
        var classes = await CiClassIndex.LoadAsync(db, cancellationToken);
        var items = await db.ConfigurationItems.AsNoTracking().Where(i => version.ItemIds.Contains(i.Id)).OrderBy(i => i.Number).Select(i => new RunbookItemRef(i.Id, i.Number, i.Name)).ToListAsync(cancellationToken);
        var groups = await db.SupportGroups.AsNoTracking().Where(g => version.GroupIds.Contains(g.Id)).Select(g => new { g.Id, g.Name }).ToListAsync(cancellationToken);
        var template = version.ChangeTemplateId is { } t ? await db.ChangeTemplates.AsNoTracking().Where(x => x.Id == t).Select(x => new { x.Id, x.Name }).SingleOrDefaultAsync(cancellationToken) : null;
        var names = await IncidentEndpoints.Names(db, [version.CreatedById ?? Guid.Empty, version.UpdatedById ?? Guid.Empty, version.ApprovedById ?? Guid.Empty], cancellationToken);
        PersonResponse? Person(Guid? id) => id is { } p ? new(p, names.GetValueOrDefault(p)) : null;
        var me = user.Account?.Id;
        // The latest dry run of this content, whatever came of it.
        var dryRun = await db.RunbookRuns.AsNoTracking().Where(r => r.VersionId == version.Id && r.DryRun && r.ContentHash == version.ContentHash)
            .OrderByDescending(r => r.Status == RunbookRunStatus.Succeeded).ThenByDescending(r => r.CreatedAt).Select(r => new RunbookDryRunRef(r.Id, r.Number, r.Status, r.CreatedAt)).FirstOrDefaultAsync(cancellationToken);
        return new RunbookVersionResponse(version.Id, version.Number, version.State, version.Source,
            [.. version.ClassIds.Where(c => classes.Find(c) is not null).Select(c => NamedRef.From(c, classes.Path(c)))], items, [.. groups.Select(g => NamedRef.From(g.Id, g.Name))],
            RunbookDocuments.ReadInputs(version.Inputs), steps, RunbookParts.All(steps).Select(s => parts.Describe(s) is { } d ? new RunbookStepTarget(s.Key, d) : null).OfType<RunbookStepTarget>().DistinctBy(s => s.Key).ToList(),
            version.ChangesSystems, template is null ? null : NamedRef.From(template.Id, template.Name), version.ProposedRisk, version.Risk, version.ContentHash,
            isDraft ? await ProblemsAsync(db, version, cancellationToken) : [], dryRun,
            isDraft && user.Has(Permissions.RunbooksApprove) && (selfApproval || (me != version.CreatedById && me != version.UpdatedById)),
            Person(version.CreatedById), version.CreatedAt, Person(version.UpdatedById), version.UpdatedAt, Person(version.ApprovedById), version.ApprovedAt,
            RunbookDocuments.ReadAutomatic(version.Automatic));
    }

    /// <summary>Runs as shown to staff; tickets, items and changes the caller may not read are left out.</summary>
    internal static async Task<List<RunbookRunResponse>> RunResponsesAsync(ZelvoDbContext db, CurrentUser user, IReadOnlyList<RunbookRun> runs, bool withSteps, CancellationToken cancellationToken)
    {
        var runIds = runs.Select(r => r.Id).ToList();
        var runbookIds = runs.Select(r => r.RunbookId).Distinct().ToList();
        var versionIds = runs.Select(r => r.VersionId).Distinct().ToList();
        var itemIds = runs.Select(r => r.ConfigurationItemId).OfType<Guid>().Distinct().ToList();
        var ticketIds = runs.SelectMany(r => new[] { r.TicketId, r.ChangeId }).OfType<Guid>().Distinct().ToList();
        var alertIds = runs.Select(r => r.AlertGroupId).OfType<Guid>().Distinct().ToList();
        var runbooks = await db.Runbooks.AsNoTracking().Where(r => runbookIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);
        var versions = await db.RunbookVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, cancellationToken);
        var items = user.Has(Permissions.CmdbRead) ? await db.ConfigurationItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => new RunbookItemRef(i.Id, i.Number, i.Name), cancellationToken) : [];
        var readable = CmdbTicketEndpoints.ReadableTypes(user);
        if (user.Has(Permissions.ChangesRead))
        {
            readable.Add(TicketType.Change);
        }

        var tickets = await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id) && readable.Contains(t.Type)).ToDictionaryAsync(t => t.Id, t => new RunbookTicketRef(t.Id, t.Number, t.Title), cancellationToken);
        var alerts = user.Has(Permissions.EventsRead) ? await db.AlertGroups.AsNoTracking().Where(g => alertIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => new RunbookAlertRef(g.Id, g.Title), cancellationToken) : [];
        var steps = withSteps ? await db.RunbookRunSteps.AsNoTracking().Where(s => runIds.Contains(s.RunId)).OrderBy(s => s.Phase).ThenBy(s => s.Position).ToListAsync(cancellationToken) : [];
        var people = await IncidentEndpoints.Names(db, runs.SelectMany(r => new[] { r.RequestedById ?? Guid.Empty, r.StopRequestedById ?? Guid.Empty }).Concat(steps.Select(s => s.DecidedById ?? Guid.Empty)), cancellationToken);
        PersonResponse? Person(Guid? id) => id is { } p ? new(p, people.GetValueOrDefault(p)) : null;
        var ruleIds = runs.Select(r => r.RuleId).OfType<Guid>().Distinct().ToList();
        var rules = ruleIds.Count == 0 ? [] : (await db.EventRules.AsNoTracking().Where(r => ruleIds.Contains(r.Id)).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken))
            .Concat(await db.WorkflowRules.AsNoTracking().Where(r => ruleIds.Contains(r.Id)).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken)).ToDictionary(r => r.Id, r => NamedRef.From(r.Id, r.Name));
        var mayAct = user.Has(Permissions.RunbooksRun);
        return [.. runs.Select(r =>
        {
            var version = versions[r.VersionId];
            var definitions = withSteps ? RunbookDocuments.ReadSteps(version.Steps).ToDictionary(s => s.Key, StringComparer.Ordinal) : [];
            var summary = new RunbookRunSummary(r.Id, r.Number, NamedRef.From(r.RunbookId, runbooks[r.RunbookId].Name), version.Number, version.Risk, r.Trigger, r.DryRun, r.Status,
                r.TicketId is { } t ? tickets.GetValueOrDefault(t) : null, r.AlertGroupId is { } g ? alerts.GetValueOrDefault(g) : null, r.ConfigurationItemId is { } i ? items.GetValueOrDefault(i) : null,
                r.ChangeId is { } c ? tickets.GetValueOrDefault(c) : null, Person(r.RequestedById), r.Code, r.Error, r.CreatedAt, r.StartedAt, r.FinishedAt,
                r.RuleId is { } rule ? rules.GetValueOrDefault(rule) : null, r.Status == RunbookRunStatus.Verifying ? r.VerifyUntil : null);
            return new RunbookRunResponse(summary, JsonNode.Parse(r.Input) as JsonObject ?? [], RunbookDocuments.ReadInputs(version.Inputs),
                [.. steps.Where(s => s.RunId == r.Id).Select(s =>
                {
                    var definition = definitions.GetValueOrDefault(s.StepKey);
                    var step = s.Phase == RunbookPhase.Rollback ? definition?.Rollback : definition;
                    return new RunbookRunStepResponse(s.Id, s.Phase, s.Position, s.StepKey, LocalizedTextDto.From(step?.Name ?? new(null, null)), step?.Type, s.Status, s.Attempts,
                        s.Request, RunbookDocuments.ReadValues(s.Output), s.ExternalReference, step?.Type == RunbookStepType.Confirm && step.Message is { } m ? LocalizedTextDto.From(m) : null,
                        Person(s.DecidedById), s.Code, s.Error, s.StartedAt, s.FinishedAt);
                })],
                Person(r.StopRequestedById), mayAct && r.FinishedAt is null && r.StopRequestedById is null, mayAct && r.Status == RunbookRunStatus.WaitingForPerson);
        })];
    }
}

// ---------------------------------------------------------------- requests and responses

/// <summary>A new runbook.</summary>
public sealed class CreateRunbookRequest
{
    /// <summary>Key (never changes).</summary>
    [Required]
    public string? Key { get; init; }

    /// <summary>Name in English and Arabic.</summary>
    [Required]
    public LocalizedTextInput? Name { get; init; }

    /// <summary>What it fixes and when to use it.</summary>
    public LocalizedTextInput? Description { get; init; }
}

/// <summary>Changes to a runbook.</summary>
public sealed class UpdateRunbookRequest
{
    /// <summary>Name.</summary>
    public LocalizedTextInput? Name { get; init; }

    /// <summary>Description.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>On or off.</summary>
    public bool? Active { get; init; }
}

/// <summary>A runbook's draft.</summary>
public sealed class RunbookDraftRequest
{
    /// <summary>Classes of configuration items it may act on.</summary>
    public List<Guid>? ClassIds { get; init; }

    /// <summary>Configuration items it may act on.</summary>
    public List<Guid>? ConfigurationItemIds { get; init; }

    /// <summary>Groups whose incidents and items it may act on; none: every group's.</summary>
    public List<Guid>? GroupIds { get; init; }

    /// <summary>Its inputs.</summary>
    public List<RunbookInput>? Inputs { get; init; }

    /// <summary>Its steps in order.</summary>
    public List<RunbookStep>? Steps { get; init; }

    /// <summary>A run changes systems and is recorded as a standard change.</summary>
    public bool? ChangesSystems { get; init; }

    /// <summary>The standard change template of its runs.</summary>
    public Guid? ChangeTemplateId { get; init; }

    /// <summary>The risk the author proposes; the approver sets it.</summary>
    public RunbookRisk? ProposedRisk { get; init; }

    /// <summary>Task R2: when it may start by itself, and its limits; none: only by hand or by a rule.</summary>
    public RunbookAutomatic? Automatic { get; init; }
}

/// <summary>The approval of a draft.</summary>
public sealed class ApproveRunbookRequest
{
    /// <summary>The risk level.</summary>
    [Required]
    public RunbookRisk? Risk { get; init; }

    /// <summary>The content hash the approver looked at; refused when the draft changed since.</summary>
    public string? ContentHash { get; init; }
}

/// <summary>A run or dry run.</summary>
public sealed class RunRunbookRequest
{
    /// <summary>The incident it is for.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>The alert group it is for.</summary>
    public Guid? AlertGroupId { get; init; }

    /// <summary>The configuration item it acts on.</summary>
    public Guid? ConfigurationItemId { get; init; }

    /// <summary>Inputs; those left out use their defaults.</summary>
    public JsonObject? Inputs { get; init; }

    /// <summary>An approved emergency change, for runs in a blackout period.</summary>
    public Guid? ChangeId { get; init; }

    /// <summary>Task R2: ask others to approve this run first (needed for high-risk runbooks).</summary>
    public bool? AskApproval { get; init; }

    /// <summary>Dry runs only: the version (the draft, else the approved one, when not given).</summary>
    public Guid? VersionId { get; init; }
}

/// <summary>An answer to a step that waits for a person.</summary>
public sealed class ConfirmRunbookRequest
{
    /// <summary>Go on (true) or refuse (false).</summary>
    [Required]
    public bool? Confirmed { get; init; }
}

/// <summary>Runbook settings (values left out stay as they are).</summary>
public sealed class RunbookSettingsRequest
{
    /// <summary>Authors may approve their own versions.</summary>
    public bool? SelfApproval { get; init; }

    /// <summary>Task R2: most automatic runs of the organisation in an hour, 1 to 1,000.</summary>
    public int? RunsPerHour { get; init; }

    /// <summary>Task R2: the AI's choice of a low-risk runbook starts by itself.</summary>
    public bool? AiMayStartLowRisk { get; init; }
}

/// <summary>Which runs to list.</summary>
public sealed class RunbookRunQuery
{
    /// <summary>Of a runbook.</summary>
    public Guid? RunbookId { get; init; }

    /// <summary>For an incident.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>For an alert group.</summary>
    public Guid? AlertGroupId { get; init; }

    /// <summary>On a configuration item.</summary>
    public Guid? ConfigurationItemId { get; init; }

    /// <summary>Recorded as a change.</summary>
    public Guid? ChangeId { get; init; }

    /// <summary>With a status.</summary>
    public RunbookRunStatus? Status { get; init; }

    /// <summary>Not ended yet.</summary>
    public bool? Open { get; init; }

    /// <summary>Dry runs only, or none of them.</summary>
    public bool? DryRun { get; init; }
}

internal sealed record RunbookSettingsResponse(bool SelfApproval, bool PauseAll, int RunsPerHour, bool AiMayStartLowRisk)
{
    public static RunbookSettingsResponse From(RunbookSettingsValue value) => new(value.SelfApproval, value.PauseAll, value.RunsPerHour, value.AiMayStartLowRisk);
}

internal sealed record RunbookSummary(
    Guid Id, string Number, string Key, LocalizedTextDto Name, bool Active, int? ApprovedVersion, RunbookRisk? Risk, bool ChangesSystems, int? DraftVersion,
    Guid? LastRunId, RunbookRunStatus? LastRunStatus, DateTimeOffset? LastRunAt);

internal sealed record RunbookItemRef(Guid Id, string Number, string Name);

internal sealed record RunbookTicketRef(Guid Id, string Number, string Title);

internal sealed record RunbookAlertRef(Guid Id, string Title);

internal sealed record RunbookDryRunRef(Guid Id, string Number, RunbookRunStatus Status, DateTimeOffset CreatedAt);

/// <summary>What a step uses, by name.</summary>
internal sealed record RunbookStepTarget(string Key, string Name);

internal sealed record RunbookVersionSummary(
    Guid Id, int Number, RunbookVersionState State, RunbookVersionSource Source, RunbookRisk? Risk, DateTimeOffset CreatedAt, DateTimeOffset? ApprovedAt, PersonResponse? ApprovedBy);

internal sealed record RunbookVersionResponse(
    Guid Id, int Number, RunbookVersionState State, RunbookVersionSource Source, IReadOnlyList<NamedRef> Classes, IReadOnlyList<RunbookItemRef> ConfigurationItems, IReadOnlyList<NamedRef> Groups,
    IReadOnlyList<RunbookInput> Inputs, IReadOnlyList<RunbookStep> Steps, IReadOnlyList<RunbookStepTarget> StepTargets, bool ChangesSystems, NamedRef? ChangeTemplate,
    RunbookRisk ProposedRisk, RunbookRisk? Risk, string ContentHash, IReadOnlyList<RunbookProblem> Problems, RunbookDryRunRef? DryRun, bool CanApprove,
    PersonResponse? CreatedBy, DateTimeOffset CreatedAt, PersonResponse? UpdatedBy, DateTimeOffset UpdatedAt, PersonResponse? ApprovedBy, DateTimeOffset? ApprovedAt, RunbookAutomatic? Automatic);

internal sealed record RunbookResponse(
    Guid Id, string Number, string Key, LocalizedTextDto Name, LocalizedTextDto Description, bool Active, DateTimeOffset? LastRunAt, RunbookVersionResponse? Current, RunbookVersionResponse? Draft,
    IReadOnlyList<RunbookVersionSummary> Versions, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Etag, DateTimeOffset? AutomaticPausedAt, PersonResponse? AutomaticPausedBy);

internal sealed record RunbookRunSummary(
    Guid Id, string Number, NamedRef Runbook, int Version, RunbookRisk? Risk, RunbookTrigger Trigger, bool DryRun, RunbookRunStatus Status,
    RunbookTicketRef? Ticket, RunbookAlertRef? AlertGroup, RunbookItemRef? ConfigurationItem, RunbookTicketRef? Change, PersonResponse? RequestedBy,
    string? Code, string? Error, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, NamedRef? Rule = null, DateTimeOffset? VerifyUntil = null);

internal sealed record RunbookRunStepResponse(
    Guid Id, RunbookPhase Phase, int Position, string Key, LocalizedTextDto Name, RunbookStepType? Type, RunbookStepStatus Status, int Attempts, string? Request,
    IReadOnlyDictionary<string, string?> Output, string? ExternalReference, LocalizedTextDto? Message, PersonResponse? DecidedBy, string? Code, string? Error,
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt);

internal sealed record RunbookRunResponse(
    RunbookRunSummary Run, JsonObject Input, IReadOnlyList<RunbookInput> Inputs, IReadOnlyList<RunbookRunStepResponse> Steps, PersonResponse? StopRequestedBy, bool CanStop, bool CanConfirm);

internal sealed record RunbookChoice(
    Guid Id, string Number, LocalizedTextDto Name, LocalizedTextDto Description, RunbookRisk Risk, bool ChangesSystems, int Steps, IReadOnlyList<RunbookInput> Inputs, JsonObject Values,
    IReadOnlyList<RunbookItemRef> ConfigurationItems, Guid? ConfigurationItemId, bool NeedsItem);

internal sealed record RunbookScriptPart(Guid Id, string Key, LocalizedTextDto Name, int Version, IReadOnlyList<ScriptField> Inputs, IReadOnlyList<ScriptField> Outputs);

internal sealed record RunbookOperationPart(string Key, LocalizedTextDto Name, string Method, IReadOnlyList<string> Inputs, IReadOnlyList<string> Results, bool GivesReference);

internal sealed record RunbookConnectorPart(Guid Id, string Name, IReadOnlyList<RunbookOperationPart> Operations);

internal sealed record RunbookToolPart(string Name, string? Title, string? Description, bool ChangesData, IReadOnlyList<string> Inputs);

internal sealed record RunbookMcpPart(Guid Id, string Name, IReadOnlyList<RunbookToolPart> Tools);

internal sealed record RunbookPartsResponse(
    IReadOnlyList<RunbookScriptPart> Scripts, IReadOnlyList<RunbookConnectorPart> Connectors, IReadOnlyList<RunbookMcpPart> McpServers, IReadOnlyList<NamedRef> ChangeTemplates);
