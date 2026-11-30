using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Integrations;
using Zelvo.Data.Localization;
using Zelvo.Data.Scripts;
using Zelvo.Scripts;
using Zelvo.Scripts.Engine;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Scripts;

/// <summary>
/// Settings → Scripts (module 28, task X1; decisions 1–3 of the Phase 3 plan): sandboxed server-side
/// scripts in JavaScript, each with its own integration identity (an E1 role narrowed by scopes,
/// never the permissions integrations may not hold), approved hosts for <c>zelvo.http</c> and named
/// secrets. A version is written as a draft, tested with dry runs (changes refused) and runs only
/// once approved by a holder of <c>scripts.approve</c> other than its author (four-eyes; a tenant
/// setting allows authors for organisations with one administrator). Every step is audited.
/// </summary>
internal static class ScriptEndpoints
{
    /// <summary>Most scopes a version may name.</summary>
    public const int MaxScopes = 150;

    public static RouteGroupBuilder MapScriptEndpoints(this RouteGroupBuilder group)
    {
        var scripts = group.MapGroup("/scripts").WithTags("Scripts").RequireTenant().RequirePermission(Permissions.ScriptsManage);
        scripts.MapGet("/", ListAsync).WithName("ListScripts").WithSummary("The tenant's scripts with their approved version, draft, schedule and last run. Needs scripts.manage.")
            .Produces<IReadOnlyList<ScriptSummary>>();
        scripts.MapPost("/", CreateAsync).WithName("CreateScript")
            .WithSummary("Make a script: key (never changes), bilingual name and description, and its first draft (code defining function run(input), inputs, outputs, approved hosts, role, scopes, time limit). The script gets its own integration identity; nothing runs until a version is approved. Audited.")
            .Produces<ScriptResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        scripts.MapGet("/options", OptionsAsync).WithName("GetScriptOptions")
            .WithSummary("What a script's access can be: the roles (with the permissions a script may use of each) and every scope a script may be given.").Produces<ScriptOptionsResponse>();
        scripts.MapGet("/types", TypesAsync).WithName("GetScriptTypes")
            .WithSummary("TypeScript definitions of the zelvo host object, for script authors' editors.").Produces<string>(contentType: "text/plain");
        scripts.MapGet("/{id:guid}", GetAsync).WithName("GetScript")
            .WithSummary("A script with its approved version and draft (code included), history, secret names (never values) and schedule. Returns an ETag for If-Match.").Produces<ScriptResponse>();
        scripts.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateScript")
            .WithSummary("Change a script's names, switch it on or off, or set its schedule (none, every N minutes, daily, weekly or monthly at a time in the tenant's time zone) and the schedule's input. If-Match; audited.")
            .Produces<ScriptResponse>().ProducesValidationProblem();
        scripts.MapPut("/{id:guid}/draft", SaveDraftAsync).WithName("SaveScriptDraft")
            .WithSummary("Write the script's draft (a new version number when there is none): code, inputs, outputs, approved hosts, role, scopes, time limit. Syntax problems are listed, not refused. Audited.")
            .Produces<ScriptResponse>().ProducesValidationProblem();
        scripts.MapDelete("/{id:guid}/draft", DiscardDraftAsync).WithName("DiscardScriptDraft").WithSummary("Throw the draft away (kept as history). Audited.").Produces<ScriptResponse>();
        scripts.MapPost("/{id:guid}/draft/approve", ApproveAsync).WithName("ApproveScriptDraft").RequirePermission(Permissions.ScriptsApprove)
            .WithSummary("Approve the draft: it becomes the version that runs, with its access, and the earlier one is kept as history. Needs scripts.approve and someone other than the version's author and last editor (409 four-eyes) unless the tenant allows self-approval; refused while the code does not parse (422 script-invalid). Audited.")
            .Produces<ScriptResponse>().ProducesValidationProblem();
        scripts.MapGet("/{id:guid}/versions/{versionId:guid}", GetVersionAsync).WithName("GetScriptVersion").WithSummary("One version, with its code.").Produces<ScriptVersionResponse>();
        scripts.MapPost("/{id:guid}/test", TestAsync).WithName("TestScript")
            .WithSummary("A test run against sample input: the draft, or the version named, as a dry run in which the API refuses every change made with the run's token and zelvo.http allows only GET. Answers the run with its output and log. Audited.")
            .Produces<ScriptRunResponse>().ProducesValidationProblem();
        scripts.MapPost("/{id:guid}/run", RunNowAsync).WithName("RunScript")
            .WithSummary("Run the approved version now with the input given (changes allowed). The script must be on. Audited.")
            .Produces<ScriptRunResponse>().ProducesValidationProblem();
        scripts.MapGet("/{id:guid}/runs", ListRunsAsync).WithName("ListScriptRuns").WithSummary("The script's runs, newest first (kept 30 days; input, output and log masked).")
            .Produces<PageResult<ScriptRunSummary>>();
        scripts.MapPut("/{id:guid}/secrets/{name}", SetSecretAsync).WithName("SetScriptSecret")
            .WithSummary("Set a named secret the script reads with zelvo.secrets.get(name); encrypted at rest and never returned. Audited without its value.")
            .Produces(StatusCodes.Status204NoContent).ProducesValidationProblem();
        scripts.MapDelete("/{id:guid}/secrets/{name}", DeleteSecretAsync).WithName("DeleteScriptSecret").WithSummary("Remove a secret. Audited.").Produces(StatusCodes.Status204NoContent);

        // The rule builder (C3) offers the scripts to people who build workflow rules.
        group.MapGet("/script-choices", ChoicesAsync).WithTags("Scripts").WithName("ListScriptChoices").RequireTenant().RequirePermission(Permissions.WorkflowsManage)
            .WithSummary("Scripts a workflow rule can run, with the inputs and outputs of their approved version (else their draft). Needs workflows.manage.")
            .Produces<IReadOnlyList<ScriptChoice>>();
        group.MapGet("/script-runs/{id:guid}", GetRunAsync).WithTags("Scripts").WithName("GetScriptRun").RequireTenant().RequirePermission(Permissions.ScriptsManage)
            .WithSummary("One run with its masked input, output and log.").Produces<ScriptRunResponse>();

        var settings = group.MapGroup("/settings/scripts").WithTags("Scripts").RequireTenant().RequirePermission(Permissions.ScriptsManage);
        settings.MapGet("/", GetSettingsAsync).WithName("GetScriptSettings").WithSummary("Whether authors may approve their own versions, and the runs a minute the tenant's scripts may start.")
            .Produces<ScriptSettingsResponse>();
        settings.MapPut("/", PutSettingsAsync).WithName("UpdateScriptSettings").RequirePermission(Permissions.ScriptsApprove)
            .WithSummary("Change the script settings (needs scripts.approve too). Audited.").Produces<ScriptSettingsResponse>().ProducesValidationProblem();
        return group;
    }

    // ---------------------------------------------------------------- scripts

    internal static async Task<IResult> ListAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var scripts = await db.Scripts.AsNoTracking().OrderBy(s => s.Key).ToListAsync(cancellationToken);
        var ids = scripts.Select(s => s.Id).ToList();
        var versions = await db.ScriptVersions.AsNoTracking().Where(v => ids.Contains(v.ScriptId) && (v.State == ScriptVersionState.Draft || v.State == ScriptVersionState.Approved))
            .Select(v => new { v.ScriptId, v.State, v.Number }).ToListAsync(cancellationToken);
        return TypedResults.Ok(scripts.Select(s => new ScriptSummary(
            s.Id, s.Key, LocalizedTextDto.From(s.Name), s.Active,
            versions.FirstOrDefault(v => v.ScriptId == s.Id && v.State == ScriptVersionState.Approved)?.Number,
            versions.FirstOrDefault(v => v.ScriptId == s.Id && v.State == ScriptVersionState.Draft)?.Number,
            s.ScheduleKind, s.NextRunAt, s.LastRunAt, s.AppId)).ToList());
    }

    internal static async Task<IResult> CreateAsync(CreateScriptRequest request, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var key = request.Key?.Trim() ?? string.Empty;
        if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-z]([a-z0-9-]{0,38}[a-z0-9])?$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(50)))
        {
            return UserEndpoints.Validation("key", "Use 1–40 lower-case letters, digits and hyphens, starting with a letter.");
        }

        var name = FormsCommon.Clean(request.Name);
        var description = FormsCommon.Clean(request.Description) ?? new LocalizedText(null, null);
        if (CheckNames(name, description) is { } invalid)
        {
            return invalid;
        }

        if (request.Draft is null)
        {
            return UserEndpoints.Validation("draft", "Give the script's first draft.");
        }

        if (await CheckDraftAsync(db, request.Draft, cancellationToken) is { } draftProblem)
        {
            return draftProblem;
        }

        if (await db.Scripts.AnyAsync(s => s.Key == key, cancellationToken))
        {
            return FormsCommon.KeyTaken();
        }

        if (await db.Scripts.CountAsync(cancellationToken) >= Script.MaxPerTenant)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "too-many-scripts", $"An organisation can have at most {Script.MaxPerTenant} scripts.");
        }

        var identity = new ApiClient
        {
            Kind = ApiClientKind.Script,
            Name = Shorten($"Script: {key}", ApiClient.NameMaxLength),
            Description = "The identity of a script (Settings → Scripts).",
            RoleId = request.Draft.RoleId!.Value,
            Scopes = [],
            CreatedBy = user.Account?.Id,
        };
        var script = new Script { Key = key, Name = name!, Description = description, ApiClientId = identity.Id, CreatedById = user.Account?.Id };
        var version = new ScriptVersion { ScriptId = script.Id, Number = 1, CreatedById = user.Account?.Id, UpdatedById = user.Account?.Id };
        Apply(version, request.Draft);
        db.ApiClients.Add(identity);
        db.Scripts.Add(script);
        db.ScriptVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken);
        audit.Add(AuditCategory.Admin, "scripts.draft.saved", "script", script.Id.ToString(), VersionDetails(version));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/scripts/{script.Id}", await ResponseAsync(db, script, user, cancellationToken));
    }

    internal static async Task<IResult> GetAsync(Guid id, HttpContext http, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        var script = await db.Scripts.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (script is null)
        {
            return FormsCommon.NotFound("script");
        }

        FormsCommon.SetETag(http, script.Version);
        return TypedResults.Ok(await ResponseAsync(db, script, user, cancellationToken));
    }

    internal static async Task<IResult> UpdateAsync(Guid id, UpdateScriptRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var script = await db.Scripts.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (script is null)
        {
            return FormsCommon.NotFound("script");
        }

        if (!FormsCommon.Matches(http, script.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        var name = FormsCommon.Clean(request.Name);
        var description = FormsCommon.Clean(request.Description);
        if (CheckNames(name, description) is { } invalid)
        {
            return invalid;
        }

        script.Name = name ?? script.Name;
        script.Description = description ?? script.Description;
        if (request.Active is { } active && active != script.Active)
        {
            script.Active = active;
            audit.Add(AuditCategory.Admin, active ? "scripts.activated" : "scripts.deactivated", "script", script.Id.ToString());
        }

        if (request.Schedule is { } schedule)
        {
            if (CheckSchedule(schedule) is { } bad)
            {
                return bad;
            }

            script.ScheduleKind = schedule.Kind!.Value;
            script.ScheduleEvery = schedule.Kind == ScriptScheduleKind.Minutes ? schedule.Every : null;
            script.ScheduleTime = schedule.Kind is ScriptScheduleKind.Daily or ScriptScheduleKind.Weekly or ScriptScheduleKind.Monthly ? schedule.Time : null;
            script.ScheduleDay = schedule.Kind is ScriptScheduleKind.Weekly or ScriptScheduleKind.Monthly ? schedule.Day : null;
            script.ScheduleInput = (schedule.Input ?? []).ToJsonString(ScriptDocuments.Json);
            var zone = await new ReportBuilder(db).TimeZoneAsync(cancellationToken);
            script.NextRunAt = ScriptSchedule.Next(script, zone, DateTimeOffset.UtcNow);
            audit.Add(AuditCategory.Admin, "scripts.schedule.changed", "script", script.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["kind"] = script.ScheduleKind.ToString(),
                ["every"] = script.ScheduleEvery,
                ["time"] = script.ScheduleTime,
                ["day"] = script.ScheduleDay,
            });
        }

        script.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.Scripts.AsNoTracking().SingleAsync(s => s.Id == id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok(await ResponseAsync(db, saved, user, cancellationToken));
    }

    internal static async Task<IResult> ChoicesAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var scripts = await db.Scripts.AsNoTracking().OrderBy(s => s.Key).ToListAsync(cancellationToken);
        var versions = await db.ScriptVersions.AsNoTracking().Where(v => v.State == ScriptVersionState.Approved || v.State == ScriptVersionState.Draft)
            .Select(v => new { v.ScriptId, v.State, v.Inputs, v.Outputs }).ToListAsync(cancellationToken);
        return TypedResults.Ok(scripts.Select(s =>
        {
            var version = versions.Where(v => v.ScriptId == s.Id).OrderBy(v => v.State == ScriptVersionState.Approved ? 0 : 1).FirstOrDefault();
            return new ScriptChoice(s.Id, s.Key, LocalizedTextDto.From(s.Name), s.Active, s.CurrentVersionId is not null,
                ScriptDocuments.ReadFields(version?.Inputs), ScriptDocuments.ReadFields(version?.Outputs));
        }).ToList());
    }

    internal static async Task<IResult> OptionsAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).OrderBy(r => r.Key).ToListAsync(cancellationToken);
        var recordScopes = await db.RecordTypes.AsNoTracking().Select(t => t.Key).ToListAsync(cancellationToken);
        return TypedResults.Ok(new ScriptOptionsResponse(
            [.. roles.Select(r => new ScriptRoleOption(r.Id, r.Key, LocalizedTextDto.From(r.Name),
                [.. r.Permissions.Select(p => p.Permission).Where(PermissionCatalog.IsIntegrationScope).Order(StringComparer.Ordinal)]))],
            [.. PermissionCatalog.IntegrationScopes, .. recordScopes.SelectMany(k => Zelvo.Tickets.RecordPermissions.Actions.Select(a => $"records.{k}.{a}"))],
            ScriptLimits.MaxTimeoutMs / 1000, ScriptVersion.MaxHosts, ScriptSecret.MaxPerScript));
    }

    internal static async Task<IResult> TypesAsync() =>
        TypedResults.Text(await ScriptTypes.ReadAsync(), "text/plain; charset=utf-8");

    // ---------------------------------------------------------------- versions

    internal static async Task<IResult> SaveDraftAsync(Guid id, ScriptDraftRequest request, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var script = await db.Scripts.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (script is null)
        {
            return FormsCommon.NotFound("script");
        }

        if (await CheckDraftAsync(db, request, cancellationToken) is { } problem)
        {
            return problem;
        }

        var draft = await db.ScriptVersions.SingleOrDefaultAsync(v => v.ScriptId == id && v.State == ScriptVersionState.Draft, cancellationToken);
        if (draft is null)
        {
            var number = await db.ScriptVersions.Where(v => v.ScriptId == id).MaxAsync(v => (int?)v.Number, cancellationToken) ?? 0;
            draft = new ScriptVersion { ScriptId = id, Number = number + 1, CreatedById = user.Account?.Id };
            db.ScriptVersions.Add(draft);
        }

        Apply(draft, request);
        draft.UpdatedById = user.Account?.Id;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        script.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Admin, "scripts.draft.saved", "script", script.Id.ToString(), VersionDetails(draft));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, script, user, cancellationToken));
    }

    internal static async Task<IResult> DiscardDraftAsync(Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var script = await db.Scripts.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        var draft = script is null ? null : await db.ScriptVersions.SingleOrDefaultAsync(v => v.ScriptId == id && v.State == ScriptVersionState.Draft, cancellationToken);
        if (script is null || draft is null)
        {
            return FormsCommon.NotFound(script is null ? "script" : "draft");
        }

        draft.State = ScriptVersionState.Discarded;
        draft.UpdatedById = user.Account?.Id;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Admin, "scripts.draft.discarded", "script", script.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["version"] = draft.Number });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, script, user, cancellationToken));
    }

    internal static async Task<IResult> ApproveAsync(Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, ScriptExecutor executor, CancellationToken cancellationToken)
    {
        var script = await db.Scripts.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        var draft = script is null ? null : await db.ScriptVersions.SingleOrDefaultAsync(v => v.ScriptId == id && v.State == ScriptVersionState.Draft, cancellationToken);
        if (script is null || draft is null)
        {
            return FormsCommon.NotFound(script is null ? "script" : "draft");
        }

        var settings = await executor.SettingsAsync(cancellationToken);
        var approver = user.Account?.Id;
        if (!settings.SelfApproval && (approver is null || approver == draft.CreatedById || approver == draft.UpdatedById))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "four-eyes",
                "Someone other than the version's author and last editor approves it (or allow self-approval in Settings → Scripts).");
        }

        var problems = await VersionProblemsAsync(db, draft, cancellationToken);
        if (problems.Count > 0)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "The draft cannot be approved.", type: ApiProblem.TypeFor("script-invalid"),
                extensions: new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = "script-invalid", ["problems"] = problems });
        }

        await ApproveVersionAsync(db, script, draft, approver, DateTimeOffset.UtcNow, cancellationToken);
        audit.Add(AuditCategory.Admin, "scripts.version.approved", "script", script.Id.ToString(), VersionDetails(draft));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, script, user, cancellationToken));
    }

    /// <summary>
    /// Makes <paramref name="version"/> the version that runs (also used by approved app packages,
    /// task K3): the earlier one superseded, the identity's role and scopes set to the version's, and
    /// the schedule's next time worked out. Saved by the caller.
    /// </summary>
    internal static async Task ApproveVersionAsync(ZelvoDbContext db, Script script, ScriptVersion version, Guid? approver, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Two steps, so the one-approved-version index never sees two at once.
        var previous = await db.ScriptVersions.SingleOrDefaultAsync(v => v.ScriptId == script.Id && v.State == ScriptVersionState.Approved, cancellationToken);
        if (previous is not null)
        {
            previous.State = ScriptVersionState.Superseded;
            await db.SaveChangesAsync(cancellationToken);
        }

        version.State = ScriptVersionState.Approved;
        version.ApprovedById = approver;
        version.ApprovedAt = now;
        script.CurrentVersionId = version.Id;
        script.UpdatedAt = now;
        var identity = await db.ApiClients.SingleAsync(c => c.Id == script.ApiClientId, cancellationToken);
        identity.RoleId = version.RoleId;
        identity.Scopes = version.Scopes;
        identity.UpdatedAt = now;
        if (script.ScheduleKind != ScriptScheduleKind.None && script.NextRunAt is null)
        {
            script.NextRunAt = ScriptSchedule.Next(script, await new ReportBuilder(db).TimeZoneAsync(cancellationToken), now);
        }
    }

    internal static async Task<IResult> GetVersionAsync(Guid id, Guid versionId, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        var version = await db.ScriptVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId && v.ScriptId == id, cancellationToken);
        return version is null ? FormsCommon.NotFound("version") : TypedResults.Ok(await VersionResponseAsync(db, version, user, null, cancellationToken));
    }

    // ---------------------------------------------------------------- runs

    internal static async Task<IResult> TestAsync(Guid id, TestScriptRequest request, ZelvoDbContext db, CurrentUser user, ScriptExecutor executor, CancellationToken cancellationToken)
    {
        var script = await db.Scripts.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (script is null)
        {
            return FormsCommon.NotFound("script");
        }

        var version = request.VersionId is { } versionId
            ? await db.ScriptVersions.SingleOrDefaultAsync(v => v.Id == versionId && v.ScriptId == id, cancellationToken)
            : await db.ScriptVersions.SingleOrDefaultAsync(v => v.ScriptId == id && v.State == ScriptVersionState.Draft, cancellationToken)
                ?? await db.ScriptVersions.SingleOrDefaultAsync(v => v.ScriptId == id && v.State == ScriptVersionState.Approved, cancellationToken);
        if (version is null)
        {
            return FormsCommon.NotFound("version");
        }

        return await RunAsync(db, user, executor, script, version, request.Input ?? [], ScriptRunTrigger.Test, cancellationToken);
    }

    internal static async Task<IResult> RunNowAsync(Guid id, RunScriptRequest request, ZelvoDbContext db, CurrentUser user, ScriptExecutor executor, CancellationToken cancellationToken)
    {
        var script = await db.Scripts.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (script is null)
        {
            return FormsCommon.NotFound("script");
        }

        if (!script.Active)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "script-inactive", "The script is switched off.");
        }

        var version = script.CurrentVersionId is { } current ? await db.ScriptVersions.SingleOrDefaultAsync(v => v.Id == current, cancellationToken) : null;
        if (version is null)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "no-approved-version", "The script has no approved version yet.");
        }

        return await RunAsync(db, user, executor, script, version, request.Input ?? [], ScriptRunTrigger.Manual, cancellationToken);
    }

    private static async Task<IResult> RunAsync(ZelvoDbContext db, CurrentUser user, ScriptExecutor executor, Script script, ScriptVersion version, JsonObject input,
        ScriptRunTrigger trigger, CancellationToken cancellationToken)
    {
        if (ScriptDocuments.CheckInput(ScriptDocuments.ReadFields(version.Inputs), input) is { Count: > 0 } problems)
        {
            return UserEndpoints.Validation("input", string.Join(' ', problems));
        }

        var run = new ScriptRun { TenantId = script.TenantId, ScriptId = script.Id, Trigger = trigger, DryRun = trigger == ScriptRunTrigger.Test, RequestedById = user.Account?.Id };
        db.ScriptRuns.Add(run);
        var execution = await executor.ExecuteAsync(run, script, version, input, queued: false, cancellationToken);
        if (execution.Result.Code == "rate-limited")
        {
            return ApiProblem.Create(StatusCodes.Status429TooManyRequests, "script-rate-limited", execution.Result.Message ?? "Too many runs.");
        }

        return TypedResults.Ok(RunResponse(run, version.Number));
    }

    internal static async Task<IResult> ListRunsAsync(Guid id, [AsParameters] PageQuery page, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var query = db.ScriptRuns.AsNoTracking().Where(r => r.ScriptId == id);
        var total = await query.LongCountAsync(cancellationToken);
        var runs = await query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Skip(page.Skip).Take(page.Size).ToListAsync(cancellationToken);
        var numbers = await NumbersAsync(db, runs, cancellationToken);
        return TypedResults.Ok(new PageResult<ScriptRunSummary>(
            runs.Select(r => new ScriptRunSummary(r.Id, r.VersionId is { } v ? numbers.GetValueOrDefault(v) : null, r.Trigger, r.DryRun, r.Status, r.Code, r.DurationMs, r.TicketId, r.CreatedAt, r.FinishedAt))
                .ToList(), page.Number, page.Size, total));
    }

    internal static async Task<IResult> GetRunAsync(Guid id, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var run = await db.ScriptRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (run is null)
        {
            return FormsCommon.NotFound("run");
        }

        var numbers = await NumbersAsync(db, [run], cancellationToken);
        return TypedResults.Ok(RunResponse(run, run.VersionId is { } v ? numbers.GetValueOrDefault(v) : null));
    }

    // ---------------------------------------------------------------- secrets

    internal static async Task<IResult> SetSecretAsync(Guid id, string name, SetScriptSecretRequest request, ZelvoDbContext db, CurrentUser user, Zelvo.Secrets.ISecretProtector secrets,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        if (!ScriptDocuments.SecretName().IsMatch(name))
        {
            return UserEndpoints.Validation("name", "Use a letter, then letters, digits and underscores (at most 64).");
        }

        if (request.Value is not { Length: > 0 } value || value.Length > ScriptSecret.ValueMaxLength)
        {
            return UserEndpoints.Validation("value", $"Give a value of at most {ScriptSecret.ValueMaxLength} characters.");
        }

        if (!await db.Scripts.AnyAsync(s => s.Id == id, cancellationToken))
        {
            return FormsCommon.NotFound("script");
        }

        var secret = await db.ScriptSecrets.SingleOrDefaultAsync(s => s.ScriptId == id && s.Name == name, cancellationToken);
        if (secret is null)
        {
            if (await db.ScriptSecrets.CountAsync(s => s.ScriptId == id, cancellationToken) >= ScriptSecret.MaxPerScript)
            {
                return ApiProblem.Create(StatusCodes.Status409Conflict, "too-many-secrets", $"A script can have at most {ScriptSecret.MaxPerScript} secrets.");
            }

            secret = new ScriptSecret { ScriptId = id, Name = name, Value = string.Empty };
            db.ScriptSecrets.Add(secret);
        }

        secret.Value = await secrets.ProtectAsync(SecretPurpose(id, secret.Id), value, cancellationToken);
        secret.UpdatedById = user.Account?.Id;
        secret.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Admin, "scripts.secret.set", "script", id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = name });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static async Task<IResult> DeleteSecretAsync(Guid id, string name, ZelvoDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        var secret = await db.ScriptSecrets.SingleOrDefaultAsync(s => s.ScriptId == id && s.Name == name, cancellationToken);
        if (secret is null)
        {
            return FormsCommon.NotFound("secret");
        }

        db.ScriptSecrets.Remove(secret);
        audit.Add(AuditCategory.Admin, "scripts.secret.removed", "script", id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = name });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    /// <summary>The <c>Zelvo.Secrets</c> purpose of a script's secret.</summary>
    internal static string SecretPurpose(Guid scriptId, Guid secretId) => $"script:{scriptId:N}.secret.{secretId:N}";

    // ---------------------------------------------------------------- settings

    internal static async Task<IResult> GetSettingsAsync(TenantSettingsStore settings, CancellationToken cancellationToken) =>
        TypedResults.Ok(ScriptSettingsResponse.From(await settings.GetAsync(ScriptSettings.Settings, cancellationToken)));

    internal static async Task<IResult> PutSettingsAsync(ScriptSettingsRequest request, TenantSettingsStore settings, ZelvoDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        var value = new ScriptSettingsValue(request.SelfApproval ?? false, request.RunsPerMinute ?? ScriptSettingsValue.Default.RunsPerMinute);
        if (!value.IsValid())
        {
            return UserEndpoints.Validation("runsPerMinute", "Use 1–600 runs a minute.");
        }

        await settings.SetAsync(ScriptSettings.Settings, value, cancellationToken);
        audit.Add(AuditCategory.Admin, "scripts.settings.changed", "settings", ScriptSettingsValue.Key, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["selfApproval"] = value.SelfApproval,
            ["runsPerMinute"] = value.RunsPerMinute,
        });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ScriptSettingsResponse.From(value));
    }

    // ---------------------------------------------------------------- helpers

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem? CheckNames(LocalizedText? name, LocalizedText? description)
    {
        if (name is not null && (!name.HasAnyValue || (name.En?.Length ?? 0) > Script.NameMaxLength || (name.Ar?.Length ?? 0) > Script.NameMaxLength))
        {
            return UserEndpoints.Validation("name", $"Give a name of at most {Script.NameMaxLength} characters in English or Arabic.");
        }

        if (description is not null && ((description.En?.Length ?? 0) > Script.DescriptionMaxLength || (description.Ar?.Length ?? 0) > Script.DescriptionMaxLength))
        {
            return UserEndpoints.Validation("description", $"Use at most {Script.DescriptionMaxLength} characters in each language.");
        }

        return null;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem? CheckSchedule(ScriptScheduleRequest schedule)
    {
        if (schedule.Kind is not { } kind)
        {
            return UserEndpoints.Validation("schedule.kind", "Choose None, Minutes, Daily, Weekly or Monthly.");
        }

        if (kind == ScriptScheduleKind.Minutes && schedule.Every is not (>= 5 and <= 1440))
        {
            return UserEndpoints.Validation("schedule.every", "Run every 5 to 1,440 minutes.");
        }

        if (kind is ScriptScheduleKind.Daily or ScriptScheduleKind.Weekly or ScriptScheduleKind.Monthly
            && !TimeOnly.TryParseExact(schedule.Time, "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
        {
            return UserEndpoints.Validation("schedule.time", "Give the time as HH:mm.");
        }

        if (kind == ScriptScheduleKind.Weekly && schedule.Day is not (>= 1 and <= 7))
        {
            return UserEndpoints.Validation("schedule.day", "Give the day of the week, 1 (Monday) to 7 (Sunday).");
        }

        if (kind == ScriptScheduleKind.Monthly && schedule.Day is not (>= 1 and <= 28))
        {
            return UserEndpoints.Validation("schedule.day", "Give the day of the month, 1 to 28.");
        }

        if ((schedule.Input?.ToJsonString().Length ?? 0) > 64 * 1024)
        {
            return UserEndpoints.Validation("schedule.input", "The schedule's input is larger than 64 KB.");
        }

        return null;
    }

    /// <summary>Checks a draft's shape and access: refused when invalid (syntax problems are only listed).</summary>
    private static async Task<Microsoft.AspNetCore.Http.HttpResults.ValidationProblem?> CheckDraftAsync(ZelvoDbContext db, ScriptDraftRequest request, CancellationToken cancellationToken)
    {
        if (request.Code is null || request.Code.Length > ScriptLimits.MaxCodeLength)
        {
            return UserEndpoints.Validation("code", $"Give the code (at most {ScriptLimits.MaxCodeLength / 1024} KB).");
        }

        if (ScriptDocuments.CheckFields(request.Inputs) is { Count: > 0 } inputs)
        {
            return UserEndpoints.Validation("inputs", string.Join(' ', inputs));
        }

        if (ScriptDocuments.CheckFields(request.Outputs) is { Count: > 0 } outputs)
        {
            return UserEndpoints.Validation("outputs", string.Join(' ', outputs));
        }

        var hosts = request.Hosts ?? [];
        if (hosts.Count > ScriptVersion.MaxHosts || hosts.Any(h => h is null || !ScriptDocuments.HostName().IsMatch(h.Trim().ToLowerInvariant())))
        {
            return UserEndpoints.Validation("hosts", $"List at most {ScriptVersion.MaxHosts} exact host names, for example directory.example.ae (no wildcards, addresses or paths).");
        }

        if (request.TimeoutSeconds is { } timeout && timeout is < 1 or > ScriptLimits.MaxTimeoutMs / 1000)
        {
            return UserEndpoints.Validation("timeoutSeconds", $"Use 1 to {ScriptLimits.MaxTimeoutMs / 1000} seconds.");
        }

        if (request.RoleId is not { } roleId || !await db.Roles.AnyAsync(r => r.Id == roleId, cancellationToken))
        {
            return UserEndpoints.Validation("roleId", "Choose the role the script acts with.");
        }

        var scopes = request.Scopes ?? [];
        if (scopes.Count > MaxScopes || scopes.Any(s => s is null || !PermissionCatalog.IsIntegrationScope(s)))
        {
            return UserEndpoints.Validation("scopes", "Scopes are permissions an integration may hold (scripts never get user, role, identity, integration or script management).");
        }

        return null;
    }

    private static void Apply(ScriptVersion version, ScriptDraftRequest request)
    {
        version.Code = request.Code ?? string.Empty;
        version.Inputs = ScriptDocuments.WriteFields(request.Inputs ?? []);
        version.Outputs = ScriptDocuments.WriteFields(request.Outputs ?? []);
        version.Hosts = [.. (request.Hosts ?? []).Select(h => h.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal)];
        version.RoleId = request.RoleId!.Value;
        version.Scopes = [.. (request.Scopes ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        version.TimeoutSeconds = request.TimeoutSeconds ?? 5;
    }

    /// <summary>What stops a version from being approved: syntax problems, a role that is gone, scopes no longer allowed.</summary>
    private static async Task<List<string>> VersionProblemsAsync(ZelvoDbContext db, ScriptVersion version, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        if (ScriptEngine.CheckSyntax(version.Code) is { } syntax)
        {
            problems.Add(syntax.Line is { } line ? $"Line {line}: {syntax.Message}" : syntax.Message);
        }

        if (!version.Code.Contains("run", StringComparison.Ordinal))
        {
            problems.Add("The script must define function run(input).");
        }

        if (!await db.Roles.AnyAsync(r => r.Id == version.RoleId, cancellationToken))
        {
            problems.Add("The role the script acts with no longer exists.");
        }

        problems.AddRange(version.Scopes.Where(s => !PermissionCatalog.IsIntegrationScope(s)).Select(s => $"{s} is not a permission a script may hold."));
        return problems;
    }

    private static Dictionary<string, object?> VersionDetails(ScriptVersion version) => new(StringComparer.Ordinal)
    {
        ["version"] = version.Number,
        ["codeSha256"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(version.Code))),
        ["codeLength"] = version.Code.Length,
        ["roleId"] = version.RoleId.ToString(),
        ["scopes"] = version.Scopes,
        ["hosts"] = version.Hosts,
        ["timeoutSeconds"] = version.TimeoutSeconds,
        ["source"] = version.Source.ToString(),
    };

    private static async Task<Dictionary<Guid, int>> NumbersAsync(ZelvoDbContext db, IReadOnlyList<ScriptRun> runs, CancellationToken cancellationToken)
    {
        var ids = runs.Where(r => r.VersionId is not null).Select(r => r.VersionId!.Value).Distinct().ToList();
        return await db.ScriptVersions.AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number, cancellationToken);
    }

    internal static async Task<ScriptResponse> ResponseAsync(ZelvoDbContext db, Script script, CurrentUser user, CancellationToken cancellationToken)
    {
        var versions = await db.ScriptVersions.AsNoTracking().Where(v => v.ScriptId == script.Id).OrderByDescending(v => v.Number).ToListAsync(cancellationToken);
        var secrets = await db.ScriptSecrets.AsNoTracking().Where(s => s.ScriptId == script.Id).OrderBy(s => s.Name)
            .Select(s => new ScriptSecretResponse(s.Name, s.UpdatedAt)).ToListAsync(cancellationToken);
        var settings = await TicketSettingsRead(db, cancellationToken);
        var current = versions.FirstOrDefault(v => v.State == ScriptVersionState.Approved);
        var draft = versions.FirstOrDefault(v => v.State == ScriptVersionState.Draft);
        var people = await PeopleAsync(db, versions, cancellationToken);
        return new ScriptResponse(
            script.Id, script.Key, LocalizedTextDto.From(script.Name), LocalizedTextDto.From(script.Description), script.Active, script.ApiClientId,
            new ScriptScheduleResponse(script.ScheduleKind, script.ScheduleEvery, script.ScheduleTime, script.ScheduleDay, JsonNode.Parse(script.ScheduleInput) as JsonObject ?? [], script.NextRunAt),
            script.LastRunAt, script.AppId,
            current is null ? null : await VersionResponseAsync(db, current, user, people, cancellationToken),
            draft is null ? null : await VersionResponseAsync(db, draft, user, people, cancellationToken) with
            {
                CanApprove = user.Has(Permissions.ScriptsApprove) && (settings.SelfApproval || (user.Account?.Id is { } me && me != draft.CreatedById && me != draft.UpdatedById)),
            },
            versions.Select(v => new ScriptVersionSummary(v.Id, v.Number, v.State, v.Source, v.CreatedAt, v.ApprovedAt, v.ApprovedById is { } a ? people.GetValueOrDefault(a) : null)).ToList(),
            secrets, $"\"{script.Version}\"");
    }

    private static Task<ScriptSettingsValue> TicketSettingsRead(ZelvoDbContext db, CancellationToken cancellationToken) =>
        Zelvo.Tickets.TicketSettingKeys.ReadAsync(db, ScriptSettingsValue.Key, ScriptSettingsValue.Default, s => s.IsValid(), cancellationToken);

    private static async Task<Dictionary<Guid, string>> PeopleAsync(ZelvoDbContext db, IReadOnlyList<ScriptVersion> versions, CancellationToken cancellationToken)
    {
        var ids = versions.SelectMany(v => new[] { v.CreatedById, v.UpdatedById, v.ApprovedById }).Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? string.Empty, cancellationToken);
    }

    private static async Task<ScriptVersionResponse> VersionResponseAsync(ZelvoDbContext db, ScriptVersion version, CurrentUser user, Dictionary<Guid, string>? people,
        CancellationToken cancellationToken)
    {
        people ??= await PeopleAsync(db, [version], cancellationToken);
        var role = await db.Roles.AsNoTracking().Where(r => r.Id == version.RoleId).Select(r => new { r.Key, r.Name }).SingleOrDefaultAsync(cancellationToken);
        var problems = version.State == ScriptVersionState.Draft ? await VersionProblemsAsync(db, version, cancellationToken) : [];
        _ = user;
        return new ScriptVersionResponse(
            version.Id, version.Number, version.State, version.Source, version.Code, ScriptDocuments.ReadFields(version.Inputs), ScriptDocuments.ReadFields(version.Outputs),
            version.Hosts, version.RoleId, role?.Key, role is null ? null : LocalizedTextDto.From(role.Name), version.Scopes, version.TimeoutSeconds,
            version.CreatedById is { } c ? people.GetValueOrDefault(c) : null, version.CreatedAt,
            version.UpdatedById is { } u ? people.GetValueOrDefault(u) : null, version.UpdatedAt,
            version.ApprovedById is { } a ? people.GetValueOrDefault(a) : null, version.ApprovedAt, problems, false);
    }

    internal static ScriptRunResponse RunResponse(ScriptRun run, int? versionNumber) => new(
        run.Id, run.ScriptId, run.VersionId, versionNumber, run.Trigger, run.DryRun, run.Status, run.Code, run.Error,
        JsonNode.Parse(run.Input) as JsonObject ?? [], run.Output is null ? null : JsonNode.Parse(run.Output) as JsonObject,
        JsonSerializer.Deserialize<List<ScriptLogEntry>>(run.Log, ScriptJson.Options) ?? [], run.DurationMs, run.MemoryBytes, run.HostCalls, run.TicketId,
        run.CreatedAt, run.StartedAt, run.FinishedAt);

    private static string Shorten(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>The setting behind Settings → Scripts.</summary>
internal static class ScriptSettings
{
    public static SettingDefinition<ScriptSettingsValue> Settings { get; } =
        new(ScriptSettingsValue.Key, ScriptSettingsValue.Default, Permissions.ScriptsApprove, s => s.IsValid());
}

// ---------------------------------------------------------------- requests and responses

/// <summary>A script's draft.</summary>
public sealed class ScriptDraftRequest
{
    /// <summary>The JavaScript code; it defines <c>function run(input)</c> and returns an object.</summary>
    public string? Code { get; init; }

    /// <summary>The inputs it takes.</summary>
    public List<ScriptField>? Inputs { get; init; }

    /// <summary>The outputs it returns.</summary>
    public List<ScriptField>? Outputs { get; init; }

    /// <summary>Exact host names <c>zelvo.http</c> may call.</summary>
    public List<string>? Hosts { get; init; }

    /// <summary>The role its identity acts with.</summary>
    public Guid? RoleId { get; init; }

    /// <summary>The role's permissions it may use.</summary>
    public List<string>? Scopes { get; init; }

    /// <summary>Time limit, 1–30 seconds (default 5).</summary>
    public int? TimeoutSeconds { get; init; }
}

/// <summary>A new script.</summary>
public sealed class CreateScriptRequest
{
    /// <summary>Key (never changes).</summary>
    [Required]
    public string? Key { get; init; }

    /// <summary>Name in English and Arabic.</summary>
    [Required]
    public LocalizedTextInput? Name { get; init; }

    /// <summary>What it does.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>Its first draft.</summary>
    [Required]
    public ScriptDraftRequest? Draft { get; init; }
}

/// <summary>When a script runs on its own.</summary>
public sealed class ScriptScheduleRequest
{
    /// <summary>None, Minutes, Daily, Weekly or Monthly.</summary>
    public ScriptScheduleKind? Kind { get; init; }

    /// <summary>Minutes between runs (5–1440).</summary>
    public int? Every { get; init; }

    /// <summary>HH:mm in the tenant's time zone.</summary>
    public string? Time { get; init; }

    /// <summary>Day of the week (1–7) or month (1–28).</summary>
    public int? Day { get; init; }

    /// <summary>The input of scheduled runs.</summary>
    public JsonObject? Input { get; init; }
}

/// <summary>Changes to a script.</summary>
public sealed class UpdateScriptRequest
{
    /// <summary>Name.</summary>
    public LocalizedTextInput? Name { get; init; }

    /// <summary>Description.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>On or off.</summary>
    public bool? Active { get; init; }

    /// <summary>Its schedule.</summary>
    public ScriptScheduleRequest? Schedule { get; init; }
}

/// <summary>A test run.</summary>
public sealed class TestScriptRequest
{
    /// <summary>Sample input.</summary>
    public JsonObject? Input { get; init; }

    /// <summary>The version to test (the draft, else the approved version, when not given).</summary>
    public Guid? VersionId { get; init; }
}

/// <summary>A run of the approved version.</summary>
public sealed class RunScriptRequest
{
    /// <summary>The input.</summary>
    public JsonObject? Input { get; init; }
}

/// <summary>A secret's value.</summary>
public sealed class SetScriptSecretRequest
{
    /// <summary>The value (encrypted at rest, never returned).</summary>
    public string? Value { get; init; }
}

/// <summary>Script settings.</summary>
public sealed class ScriptSettingsRequest
{
    /// <summary>Authors may approve their own versions.</summary>
    public bool? SelfApproval { get; init; }

    /// <summary>Most runs a minute.</summary>
    public int? RunsPerMinute { get; init; }
}

internal sealed record ScriptSettingsResponse(bool SelfApproval, int RunsPerMinute)
{
    public static ScriptSettingsResponse From(ScriptSettingsValue value) => new(value.SelfApproval, value.RunsPerMinute);
}

internal sealed record ScriptChoice(Guid Id, string Key, LocalizedTextDto Name, bool Active, bool Approved, IReadOnlyList<ScriptField> Inputs, IReadOnlyList<ScriptField> Outputs);

internal sealed record ScriptRoleOption(Guid Id, string Key, LocalizedTextDto Name, IReadOnlyList<string> Permissions);

internal sealed record ScriptOptionsResponse(IReadOnlyList<ScriptRoleOption> Roles, IReadOnlyList<string> Scopes, int MaxTimeoutSeconds, int MaxHosts, int MaxSecrets);

internal sealed record ScriptSummary(Guid Id, string Key, LocalizedTextDto Name, bool Active, int? ApprovedVersion, int? DraftVersion, ScriptScheduleKind ScheduleKind,
    DateTimeOffset? NextRunAt, DateTimeOffset? LastRunAt, Guid? AppId);

internal sealed record ScriptScheduleResponse(ScriptScheduleKind Kind, int? Every, string? Time, int? Day, JsonObject Input, DateTimeOffset? NextRunAt);

internal sealed record ScriptSecretResponse(string Name, DateTimeOffset UpdatedAt);

internal sealed record ScriptVersionSummary(Guid Id, int Number, ScriptVersionState State, ScriptVersionSource Source, DateTimeOffset CreatedAt, DateTimeOffset? ApprovedAt, string? ApprovedBy);

internal sealed record ScriptVersionResponse(
    Guid Id, int Number, ScriptVersionState State, ScriptVersionSource Source, string Code, IReadOnlyList<ScriptField> Inputs, IReadOnlyList<ScriptField> Outputs,
    IReadOnlyList<string> Hosts, Guid RoleId, string? RoleKey, LocalizedTextDto? RoleName, IReadOnlyList<string> Scopes, int TimeoutSeconds,
    string? CreatedBy, DateTimeOffset CreatedAt, string? UpdatedBy, DateTimeOffset UpdatedAt, string? ApprovedBy, DateTimeOffset? ApprovedAt,
    IReadOnlyList<string> Problems, bool CanApprove);

internal sealed record ScriptResponse(
    Guid Id, string Key, LocalizedTextDto Name, LocalizedTextDto Description, bool Active, Guid ApiClientId, ScriptScheduleResponse Schedule, DateTimeOffset? LastRunAt, Guid? AppId,
    ScriptVersionResponse? Current, ScriptVersionResponse? Draft, IReadOnlyList<ScriptVersionSummary> Versions, IReadOnlyList<ScriptSecretResponse> Secrets, string Etag);

internal sealed record ScriptRunSummary(Guid Id, int? VersionNumber, ScriptRunTrigger Trigger, bool DryRun, ScriptRunStatus Status, string? Code, long? DurationMs, Guid? TicketId,
    DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt);

internal sealed record ScriptRunResponse(
    Guid Id, Guid ScriptId, Guid? VersionId, int? VersionNumber, ScriptRunTrigger Trigger, bool DryRun, ScriptRunStatus Status, string? Code, string? Error,
    JsonObject Input, JsonObject? Output, IReadOnlyList<ScriptLogEntry> Log, long? DurationMs, long? MemoryBytes, int? HostCalls, Guid? TicketId,
    DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt);
