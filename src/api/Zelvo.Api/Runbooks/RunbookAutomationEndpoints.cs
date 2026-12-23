using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Changes;
using Zelvo.Api.Conventions;
using Zelvo.Api.Events;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Incidents;
using Zelvo.Api.Integrations;
using Zelvo.Api.ServiceDesk;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Mcp;
using Zelvo.Data.Runbooks;

namespace Zelvo.Api.Runbooks;

/// <summary>
/// Automatic runs (module 29, task R2; decisions 11 and 13 of the Phase 4 plan built as
/// recommended): the kill switch, pausing and resuming a runbook, the AI's suggestions, and what an
/// approver looks at before a run. Staff only; audited.
/// </summary>
internal static class RunbookAutomationEndpoints
{
    public static RouteGroupBuilder MapRunbookAutomationEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/runbook-automation", SummaryAsync).WithTags("Runbooks").WithName("GetRunbookAutomation").RequireTenant().RequirePerson().RequireAuthorization()
            .WithSummary("Whether automatic runs are paused, the runbooks whose automatic runs are paused, and the automatic runs of the last hour. Needs a runbook permission.")
            .Produces<RunbookAutomationSummary>();
        group.MapPut("/settings/runbooks/pause", PauseAllAsync).WithTags("Runbooks").WithName("PauseAllRunbooks").RequireTenant().RequirePerson().RequirePermission(Permissions.RunbooksManage)
            .WithSummary("The kill switch: pause or resume every automatic run of the organisation. Runs going on finish; runs started by hand still work. Needs runbooks.manage; audited.")
            .Produces<RunbookSettingsResponse>().ProducesValidationProblem();
        group.MapPost("/runbooks/{id:guid}/automatic/pause", (Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TenantSettingsStore settings, HttpContext http, CancellationToken cancellationToken) =>
                PauseAsync(id, true, db, user, audit, settings, http, cancellationToken)).WithTags("Runbooks").WithName("PauseRunbook").RequireTenant().RequirePerson().RequirePermission(Permissions.RunbooksManage)
            .WithSummary("Pause the runbook's automatic runs. Needs runbooks.manage; audited.").Produces<RunbookResponse>();
        group.MapPost("/runbooks/{id:guid}/automatic/resume", (Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TenantSettingsStore settings, HttpContext http, CancellationToken cancellationToken) =>
                PauseAsync(id, false, db, user, audit, settings, http, cancellationToken)).WithTags("Runbooks").WithName("ResumeRunbook").RequireTenant().RequirePerson().RequirePermission(Permissions.RunbooksManage)
            .WithSummary("Resume the runbook's automatic runs, also after Zelvo paused them for repeated failures; failures are counted from now. Needs runbooks.manage; audited.").Produces<RunbookResponse>();

        var suggestions = group.MapGroup("/runbook-suggestions").WithTags("Runbooks").RequireTenant().RequirePerson().RequirePermission(Permissions.RunbooksRun);
        suggestions.MapGet("/", SuggestionsAsync).WithName("ListRunbookSuggestions")
            .WithSummary("The AI's open suggestions of an approved runbook for an incident or alert group, with the input values it proposes. Needs runbooks.run.").Produces<IReadOnlyList<RunbookSuggestionResponse>>();
        suggestions.MapPost("/{id:guid}/run", UseAsync).WithName("RunRunbookSuggestion")
            .WithSummary("Run the suggested runbook with the proposed values as the caller; a high-risk one is asked for and waits for approval. Audited with the suggestion.")
            .Produces<RunbookRunResponse>(StatusCodes.Status202Accepted).ProducesValidationProblem();
        suggestions.MapPost("/{id:guid}/dismiss", DismissAsync).WithName("DismissRunbookSuggestion").WithSummary("Dismiss a suggestion. Audited.").Produces(StatusCodes.Status204NoContent);

        group.MapGet("/ai/approvals/{id:guid}/runbook", ApprovalAsync).WithTags("Runbooks").WithName("GetRunbookApproval").RequireTenant().RequirePerson()
            .WithSummary("What the approver of a run looks at: the run with its inputs, a dry run of exactly this run, the alerts, what depends on the configuration item, and the other approval it needs. For those who may decide it.")
            .Produces<RunbookApprovalResponse>();
        return group;
    }

    internal static async Task<IResult> SummaryAsync(ZelvoDbContext db, TenantSettingsStore settings, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!RunbookAccess.MaySee(user))
        {
            return ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "You do not have permission to do this.");
        }

        var value = await settings.GetAsync(RunbookSettings.Settings, cancellationToken);
        var paused = await db.Runbooks.AsNoTracking().Where(r => r.AutomaticPausedAt != null).OrderBy(r => r.Sequence)
            .Select(r => new { r.Id, r.Number, r.Name, r.AutomaticPausedAt, r.AutomaticPausedById }).ToListAsync(cancellationToken);
        var hour = time.GetUtcNow().AddHours(-1);
        var runs = await db.RunbookRuns.CountAsync(r => !r.DryRun && r.Trigger != RunbookTrigger.Manual && r.CreatedAt > hour, cancellationToken);
        return TypedResults.Ok(new RunbookAutomationSummary(value.PauseAll, runs, value.RunsPerHour,
            [.. paused.Select(p => new PausedRunbook(p.Id, p.Number, LocalizedTextDto.From(p.Name), p.AutomaticPausedAt!.Value, p.AutomaticPausedById is null))]));
    }

    internal static async Task<IResult> PauseAllAsync(PauseRunbooksRequest request, ZelvoDbContext db, TenantSettingsStore settings, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (request.Paused is not { } paused)
        {
            return UserEndpoints.Validation("paused", "Say whether automatic runs are paused.");
        }

        var value = await settings.GetAsync(RunbookSettings.Settings, cancellationToken) with { PauseAll = paused };
        await settings.SetAsync(RunbookSettings.Settings, value, cancellationToken);
        audit.Add(AuditCategory.Admin, paused ? "runbooks.automation.paused" : "runbooks.automation.resumed", "settings", RunbookSettings.Settings.Key);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(RunbookSettingsResponse.From(value));
    }

    private static async Task<IResult> PauseAsync(Guid id, bool pause, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TenantSettingsStore settings, HttpContext http, CancellationToken cancellationToken)
    {
        var (now, me) = (DateTimeOffset.UtcNow, user.Account!.Id);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var runbooks = db.Runbooks.Where(r => r.Id == id && (r.AutomaticPausedAt == null) == pause);
        var changed = pause
            ? await runbooks.ExecuteUpdateAsync(s => s.SetProperty(r => r.AutomaticPausedAt, now).SetProperty(r => r.AutomaticPausedById, me), cancellationToken)
            : await runbooks.ExecuteUpdateAsync(s => s.SetProperty(r => r.AutomaticPausedAt, (DateTimeOffset?)null).SetProperty(r => r.AutomaticPausedById, (Guid?)null)
                .SetProperty(r => r.AutomaticResumedAt, now), cancellationToken);
        if (changed == 0 && !await db.Runbooks.AnyAsync(r => r.Id == id, cancellationToken))
        {
            return FormsCommon.NotFound("runbook");
        }

        if (changed > 0)
        {
            audit.Add(AuditCategory.Admin, pause ? "runbooks.automatic.paused" : "runbooks.automatic.resumed", "runbook", id.ToString());
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await RunbookEndpoints.ResponseAsync(http, db, settings, id, user, cancellationToken));
    }

    // ---------------------------------------------------------------- suggestions

    internal static async Task<IResult> SuggestionsAsync(Guid? ticketId, Guid? alertGroupId, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if ((ticketId ?? alertGroupId) is null)
        {
            return UserEndpoints.Validation("ticketId", "Name an incident or an alert group.");
        }

        if ((ticketId is not null && !user.Has(Permissions.IncidentsRead)) || (alertGroupId is not null && !user.Has(Permissions.EventsRead)))
        {
            return FormsCommon.NotFound("target");
        }

        var open = await db.RunbookSuggestions.AsNoTracking().Where(s => s.State == RunbookSuggestionState.Open && (ticketId == null || s.TicketId == ticketId) && (alertGroupId == null || s.AlertGroupId == alertGroupId))
            .Join(db.Runbooks.AsNoTracking().Where(r => r.Active), s => new { Id = s.RunbookId, Version = (Guid?)s.VersionId }, r => new { r.Id, Version = r.CurrentVersionId }, (s, r) => new { Suggestion = s, Runbook = r })
            .Join(db.RunbookVersions.AsNoTracking(), x => x.Suggestion.VersionId, v => v.Id, (x, v) => new { x.Suggestion, x.Runbook, Version = v })
            .OrderByDescending(x => x.Suggestion.CreatedAt).Take(5).ToListAsync(cancellationToken);
        return TypedResults.Ok(open.Select(x => new RunbookSuggestionResponse(x.Suggestion.Id, NamedRef.From(x.Runbook.Id, x.Runbook.Name), x.Runbook.Number, x.Version.Risk!.Value, x.Version.ChangesSystems,
            RunbookDocuments.ReadInputs(x.Version.Inputs), JsonNode.Parse(x.Suggestion.Inputs) as JsonObject ?? [], x.Suggestion.Reason, x.Suggestion.Confidence, x.Suggestion.CreatedAt)).ToList());
    }

    internal static async Task<IResult> UseAsync(Guid id, ZelvoDbContext db, CurrentUser user, RunbookStarter starter, RunbookApprovals approvals, CancellationToken cancellationToken)
    {
        var suggestion = await db.RunbookSuggestions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (suggestion is null)
        {
            return FormsCommon.NotFound("suggestion");
        }

        var runbook = await db.Runbooks.AsNoTracking().SingleAsync(r => r.Id == suggestion.RunbookId, cancellationToken);
        if (suggestion.State != RunbookSuggestionState.Open || runbook.CurrentVersionId != suggestion.VersionId)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "suggestion-decided", "The suggestion was already used or dismissed, or the runbook changed since.");
        }

        var version = await db.RunbookVersions.AsNoTracking().SingleAsync(v => v.Id == suggestion.VersionId, cancellationToken);
        var result = await RunbookEndpoints.StartAsync(db, user, starter, approvals, runbook, version, new RunRunbookRequest
        {
            TicketId = suggestion.TicketId, AlertGroupId = suggestion.TicketId is null ? suggestion.AlertGroupId : null, Inputs = JsonNode.Parse(suggestion.Inputs) as JsonObject,
            AskApproval = version.Risk == RunbookRisk.High,
        }, RunbookTrigger.Manual, suggestion.Id, cancellationToken);
        if (result is IValueHttpResult { Value: RunbookRunResponse started })
        {
            var (now, me) = (DateTimeOffset.UtcNow, user.Account!.Id);
            await db.RunbookSuggestions.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, RunbookSuggestionState.Used).SetProperty(x => x.RunId, started.Run.Id)
                .SetProperty(x => x.DecidedById, me).SetProperty(x => x.DecidedAt, now), cancellationToken);
        }

        return result;
    }

    internal static async Task<IResult> DismissAsync(Guid id, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var suggestion = await db.RunbookSuggestions.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (suggestion is null)
        {
            return FormsCommon.NotFound("suggestion");
        }

        if (suggestion.State == RunbookSuggestionState.Used)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "suggestion-decided", "The suggestion was already used.");
        }

        if (suggestion.State == RunbookSuggestionState.Open)
        {
            suggestion.State = RunbookSuggestionState.Dismissed;
            suggestion.DecidedById = user.Account!.Id;
            suggestion.DecidedAt = DateTimeOffset.UtcNow;
            audit.Add(AuditCategory.Change, "runbooks.suggestion.dismissed", "runbook", suggestion.RunbookId.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["suggestionId"] = id.ToString() });
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.NoContent();
    }

    // ---------------------------------------------------------------- approvals

    internal static async Task<IResult> ApprovalAsync(Guid id, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (await Mcp.McpEndpoints.DecidableAsync(db, user, id, cancellationToken) is not { RunbookRunId: { } runId } action)
        {
            return FormsCommon.NotFound("approval");
        }

        var run = await db.RunbookRuns.AsNoTracking().SingleAsync(r => r.Id == runId, cancellationToken);
        var preview = run.PreviewRunId is { } p ? await db.RunbookRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == p, cancellationToken) : null;
        var responses = await RunbookEndpoints.RunResponsesAsync(db, user, preview is null ? [run] : [run, preview], true, cancellationToken);
        var alerts = run.AlertGroupId is { } g
            ? await db.MonitoringAlerts.AsNoTracking().Where(a => a.GroupId == g).OrderBy(a => a.Id).Take(20).ToListAsync(cancellationToken) : [];
        var item = run.ConfigurationItemId is { } c
            ? await db.ConfigurationItems.AsNoTracking().Where(i => i.Id == c).Select(i => new ConflictItem(i.Id, i.Number, i.Name)).FirstOrDefaultAsync(cancellationToken) : null;
        var others = await db.McpActions.AsNoTracking().Where(a => a.RunbookRunId == runId && a.Id != action.Id).ToListAsync(cancellationToken);
        var names = await IncidentEndpoints.Names(db, others.Select(o => o.DecidedById ?? Guid.Empty), cancellationToken);
        var description = await db.Runbooks.AsNoTracking().Where(r => r.Id == run.RunbookId).Select(r => r.Description).SingleAsync(cancellationToken);
        return TypedResults.Ok(new RunbookApprovalResponse(responses[0], preview is null ? null : responses[1], LocalizedTextDto.From(description),
            [.. alerts.Select(a => new RunbookApprovalAlert(a.Id, a.Summary, a.Severity, a.State, a.Host, a.FirstSeenAt))],
            item is null ? null : await ChangeSimulator.BlastAsync(db, [item], cancellationToken),
            [.. others.Select(o => new RunbookOtherApproval(o.Permission, o.StatusAt(DateTimeOffset.UtcNow), o.DecidedById is { } d ? new PersonResponse(d, names.GetValueOrDefault(d)) : null))]));
    }
}

/// <summary>The kill switch.</summary>
public sealed class PauseRunbooksRequest
{
    /// <summary>Pause (true) or resume (false).</summary>
    [Required]
    public bool? Paused { get; init; }
}

internal sealed record PausedRunbook(Guid Id, string Number, LocalizedTextDto Name, DateTimeOffset PausedAt, bool AfterFailures);

internal sealed record RunbookAutomationSummary(bool PauseAll, int RunsLastHour, int RunsPerHour, IReadOnlyList<PausedRunbook> Paused);

internal sealed record RunbookSuggestionResponse(
    Guid Id, NamedRef Runbook, string RunbookNumber, RunbookRisk Risk, bool ChangesSystems, IReadOnlyList<RunbookInput> Inputs, JsonObject Values, string Reason, int Confidence, DateTimeOffset CreatedAt);

internal sealed record RunbookApprovalAlert(long Id, string Summary, Data.Events.AlertSeverity Severity, Data.Connectors.AlertState State, string? Host, DateTimeOffset FirstSeenAt);

internal sealed record RunbookOtherApproval(string Permission, McpActionStatus Status, PersonResponse? DecidedBy);

internal sealed record RunbookApprovalResponse(
    RunbookRunResponse Run, RunbookRunResponse? Preview, LocalizedTextDto Description, IReadOnlyList<RunbookApprovalAlert> Alerts, BlastRadius? Impact, IReadOnlyList<RunbookOtherApproval> OtherApprovals);
