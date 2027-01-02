using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Catalog;
using Zelvo.Api.Changes;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Settings;
using Zelvo.Api.Workflows;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Changes;
using Zelvo.Data.Clients;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Notifications;
using Zelvo.Scripts;
using Zelvo.Search;
using Zelvo.Tickets;

namespace Zelvo.Api.Runbooks;

/// <summary>Why a run could not start.</summary>
/// <param name="Status">HTTP status.</param>
/// <param name="Code">Problem code.</param>
/// <param name="Message">Explanation.</param>
/// <param name="Field">The request's field, for 422 validation problems.</param>
internal sealed record RunbookRefusal(int Status, string Code, string Message, string? Field = null);

/// <summary>What to start.</summary>
/// <param name="Runbook">The runbook.</param>
/// <param name="Version">The version.</param>
/// <param name="Target">What it is for.</param>
/// <param name="Inputs">Inputs given.</param>
/// <param name="Trigger">Who or what starts it.</param>
/// <param name="Requester">The person, when there is one.</param>
/// <param name="ChangeId">An approved emergency change.</param>
/// <param name="RuleId">Task R2: the rule that named it.</param>
/// <param name="SuggestionId">Task R2: the AI suggestion it follows.</param>
/// <param name="NeedsApproval">Task R2: the run waits for its approval.</param>
/// <param name="SignalId">Task R2: the signal it answers, removed with the start so nothing starts twice.</param>
internal sealed record RunbookStart(
    Runbook Runbook, RunbookVersion Version, RunbookTarget Target, JsonObject? Inputs, RunbookTrigger Trigger, UserAccount? Requester, Guid? ChangeId = null,
    Guid? RuleId = null, Guid? SuggestionId = null, bool NeedsApproval = false, Guid? SignalId = null);

/// <summary>
/// Starts runs of runbooks: the target must be one the version may act on, the inputs must fit, and
/// a run that changes systems gets its standard change (module 17), refused in a blackout period
/// unless an approved emergency change is named. The steps themselves run in <see cref="RunbookJobs"/>.
/// </summary>
internal sealed class RunbookStarter(
    ZelvoDbContext db, ITenantContext tenant, TenantSettingsStore settings, ISearchIndexer indexer, ApprovalService approvals, IAuditLog audit, RunbookSignal signal, TimeProvider time,
    PendingNotifications notifications)
{
    /// <summary>How long the standard change of a run is planned for.</summary>
    public static readonly TimeSpan ChangeWindow = TimeSpan.FromHours(1);

    /// <summary>Starts the run in a transaction and wakes the job; saves nothing when refused.</summary>
    public async Task<(RunbookRun? Run, RunbookRefusal? Refusal)> StartAsync(RunbookStart start, CancellationToken cancellationToken)
    {
        var (runbook, version, target) = (start.Runbook, start.Version, start.Target);
        var dry = start.Trigger == RunbookTrigger.DryRun;
        if (await RefusalAsync(start, dry, cancellationToken) is { } refusal)
        {
            return (null, refusal);
        }

        var values = await RunbookTargets.ValuesAsync(db, runbook, target, start.Requester, cancellationToken);
        var (input, problems) = RunbookTargets.Inputs(RunbookDocuments.ReadInputs(version.Inputs), start.Inputs, values);
        if (problems.Count > 0)
        {
            return (null, new(StatusCodes.Status422UnprocessableEntity, "input-invalid", string.Join(' ', problems), "inputs"));
        }

        foreach (var (key, value) in input)
        {
            values[$"input.{key}"] = ScriptDocuments.Text(value);
        }

        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Task R2: the limits of automatic runs count what the start before this one made.
        if (RunbookRun.IsAutomatic(start.Trigger) && await GuardAsync(start, now, cancellationToken) is { } held)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return (null, held);
        }

        var number = (await db.Database.SqlQuery<int>($"""UPDATE runbooks SET last_run_number = last_run_number + 1 WHERE id = {runbook.Id} RETURNING last_run_number AS "Value" """)
            .ToListAsync(cancellationToken)).Single();
        var run = new RunbookRun
        {
            RunbookId = runbook.Id,
            VersionId = version.Id,
            Number = $"{runbook.Number}/{number}",
            Trigger = start.Trigger,
            DryRun = dry,
            TicketId = target.Ticket?.Id,
            AlertGroupId = target.AlertGroup?.Id,
            ConfigurationItemId = target.Item?.Id,
            Input = RunbookTargets.Masked(input),
            ContentHash = version.ContentHash,
            RequestedById = start.Requester?.Id,
            CreatedAt = now,
            NextAttemptAt = start.NeedsApproval ? now + Data.Mcp.McpAction.ApprovalWindow : now,
            Status = start.NeedsApproval ? RunbookRunStatus.WaitingApproval : RunbookRunStatus.Queued,
            RuleId = start.RuleId,
        };
        values["run.number"] = run.Number;
        // Unique per run: job names on platforms that let the caller choose them (Azure Automation).
        values["run.id"] = run.Id.ToString();
        run.Working = RunbookDocuments.Write(values);
        if (!dry && version.ChangesSystems)
        {
            if (start.ChangeId is { } changeId)
            {
                run.ChangeId = changeId;
            }
            else if (!start.NeedsApproval)
            {
                var (change, refused) = await RaiseChangeAsync(start, run, now, cancellationToken);
                if (refused is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    db.ChangeTracker.Clear();
                    return (null, refused);
                }

                run.ChangeId = change!.Id;
                run.OwnsChange = true;
            }
        }

        db.RunbookRuns.Add(run);
        if (start.SignalId is { } signalId)
        {
            await db.RunbookSignals.Where(s => s.Id == signalId).ExecuteDeleteAsync(cancellationToken);
        }

        if (start.NeedsApproval)
        {
            await RunbookApprovals.AddAsync(db, tenant, notifications, start, run, now, cancellationToken);
        }

        var position = 0;
        foreach (var step in RunbookDocuments.ReadSteps(version.Steps))
        {
            db.RunbookRunSteps.Add(new RunbookRunStep { RunId = run.Id, Phase = RunbookPhase.Forward, Position = position++, StepKey = step.Key });
        }

        audit.Add(dry ? AuditCategory.Admin : AuditCategory.Change, dry ? "runbooks.dry-run.started" : start.NeedsApproval ? "runbooks.run.requested" : "runbooks.run.started", "runbook", runbook.Id.ToString(),
            Details(run, version, start.SuggestionId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        signal.Wake();
        return (run, null);
    }

    /// <summary>What the audit log keeps of a run.</summary>
    public static Dictionary<string, object?> Details(RunbookRun run, RunbookVersion version, Guid? suggestionId = null) => new(StringComparer.Ordinal)
    {
        ["runId"] = run.Id.ToString(),
        ["run"] = run.Number,
        ["version"] = version.Number,
        ["risk"] = version.Risk?.ToString(),
        ["trigger"] = run.Trigger.ToString(),
        ["ruleId"] = run.RuleId?.ToString(),
        ["aiSuggestionId"] = suggestionId?.ToString(),
        ["ticketId"] = run.TicketId?.ToString(),
        ["alertGroupId"] = run.AlertGroupId?.ToString(),
        ["configurationItemId"] = run.ConfigurationItemId?.ToString(),
        ["changeId"] = run.ChangeId?.ToString(),
    };

    /// <summary>
    /// Task R2: a run every approver agreed to starts: checked again as it is now, and recorded as
    /// its standard change. Null when it no longer waits.
    /// </summary>
    public async Task<(bool Started, RunbookRefusal? Refusal)> ReleaseAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await db.RunbookRuns.AsNoTracking().SingleAsync(r => r.Id == runId, cancellationToken);
        var runbook = await db.Runbooks.AsNoTracking().SingleAsync(r => r.Id == run.RunbookId, cancellationToken);
        var version = await db.RunbookVersions.AsNoTracking().SingleAsync(v => v.Id == run.VersionId, cancellationToken);
        var requester = run.RequestedById is { } person ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == person, cancellationToken) : null;
        var target = await RunbookTargets.FindAsync(db, version, run.TicketId, run.AlertGroupId, run.ConfigurationItemId, cancellationToken);
        var start = new RunbookStart(runbook, version, target, null, run.Trigger, requester, run.ChangeId, run.RuleId);
        var now = time.GetUtcNow();
        if (await RefusalAsync(start, false, cancellationToken) is { } refusal)
        {
            return (false, refusal);
        }

        if (RunbookRun.IsAutomatic(run.Trigger))
        {
            // The approver lifts the limits, never the kill switch or a blackout.
            var value = await settings.GetAsync(RunbookSettings.Settings, cancellationToken);
            if (value.PauseAll)
            {
                return (false, Conflict("automation-paused", "Automatic runs are paused for the whole organisation."));
            }

            if (run.ChangeId is null && await BlackedOutAsync(target, now, cancellationToken))
            {
                return (false, Conflict("blackout", "The configuration item is in a blackout period."));
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.RunbookRuns.Where(r => r.Id == runId && r.Status == RunbookRunStatus.WaitingApproval && r.StopRequestedById == null && r.Code == null).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Status, RunbookRunStatus.Queued).SetProperty(r => r.NextAttemptAt, now), cancellationToken) == 0)
        {
            return (false, null);
        }

        if (version.ChangesSystems && run.ChangeId is null)
        {
            var (change, refused) = await RaiseChangeAsync(start, run, now, cancellationToken);
            if (refused is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return (false, refused);
            }

            await db.RunbookRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ChangeId, change!.Id).SetProperty(r => r.OwnsChange, true), cancellationToken);
            run.ChangeId = change!.Id;
        }

        audit.Add(AuditCategory.Change, "runbooks.run.started", "runbook", runbook.Id.ToString(), Details(run, version));
        await db.SaveChangesAsync(cancellationToken);
        await Data.Live.LiveEvent.NotifyAsync(db, [Data.Live.LiveEvent.RunbookChanged(run.TenantId, runId)], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        signal.Wake();
        return (true, null);
    }

    // Task R2: what holds an automatic run back (decision 13), looked at one start per tenant at a time.
    private async Task<RunbookRefusal?> GuardAsync(RunbookStart start, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('zelvo.runbooks'), hashtext({tenant.TenantId!.Value.ToString()}))", cancellationToken);
        var value = await settings.GetAsync(RunbookSettings.Settings, cancellationToken);
        if (value.PauseAll)
        {
            return Conflict("automation-paused", "Automatic runs are paused for the whole organisation.");
        }

        var (id, group, ticket, item) = (start.Runbook.Id, start.Target.AlertGroup?.Id, start.Target.Ticket?.Id, start.Target.Item?.Id);
        if (await db.Runbooks.AnyAsync(r => r.Id == id && r.AutomaticPausedAt != null, cancellationToken))
        {
            return Conflict("circuit-open", "The runbook's automatic runs are paused.");
        }

        var limits = RunbookDocuments.ReadAutomatic(start.Version.Automatic) ?? RunbookAutomatic.Default;
        var open = db.RunbookRuns.Where(r => r.RunbookId == id && !r.DryRun && r.FinishedAt == null);
        if (await open.AnyAsync(r => (group != null && r.AlertGroupId == group) || (ticket != null && r.TicketId == ticket), cancellationToken))
        {
            return Conflict("already-running", "The runbook is already running for this.");
        }

        var hour = now.AddHours(-1);
        var recent = db.RunbookRuns.Where(r => !r.DryRun && r.CreatedAt > hour && r.Trigger != RunbookTrigger.Manual && r.Status != RunbookRunStatus.Rejected && r.Status != RunbookRunStatus.Expired);
        if (await recent.CountAsync(r => r.RunbookId == id && r.ConfigurationItemId == item, cancellationToken) >= limits.PerItemPerHour)
        {
            return Conflict("limit-item", "The runbook ran as often on this item as it may in an hour.");
        }

        if (await recent.CountAsync(cancellationToken) >= value.RunsPerHour)
        {
            return Conflict("limit-tenant", "The organisation reached its automatic runs of this hour.");
        }

        if (!limits.InMaintenance)
        {
            await using var clients = await ClientWork.UseTicketAsync(tenant, db, start.Target.Client, cancellationToken);
            if (await (await Events.MaintenanceCoverage.AtAsync(db, now, cancellationToken)).CoveringAsync(item, cancellationToken) is not null)
            {
                return Conflict("maintenance", "The configuration item is in a maintenance window.");
            }
        }

        if (await BlackedOutAsync(start.Target, now, cancellationToken))
        {
            return Conflict("blackout", "The configuration item is in a blackout period.");
        }

        // Last: the only one that is tried again a little later.
        return !start.NeedsApproval && await open.CountAsync(r => r.Status != RunbookRunStatus.WaitingApproval, cancellationToken) >= limits.AtATime
            ? Conflict("limit-concurrent", "As many runs of the runbook are going on as may at a time.") : null;
    }

    // The organisation's blackouts and those of the target's client, never another client's.
    private async Task<bool> BlackedOutAsync(RunbookTarget target, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var clients = await ClientWork.UseTicketAsync(tenant, db, target.Client, cancellationToken);
        return (await ChangeConflicts.ForWindowAsync(db, null, now, now + ChangeWindow, target.Item is { } item ? [item.Id] : [], cancellationToken)).Any(c => c.Kind == "blackout");
    }

    private async Task<RunbookRefusal?> RefusalAsync(RunbookStart start, bool dry, CancellationToken cancellationToken)
    {
        var (version, target) = (start.Version, start.Target);
        if (!dry && (!start.Runbook.Active || version.State != RunbookVersionState.Approved))
        {
            return Conflict("runbook-unavailable", "The runbook is switched off or has no approved version.");
        }

        if (!dry && target.Ticket is { State: TicketState.Closed })
        {
            return Conflict("ticket-closed", "The incident is closed.");
        }

        var needsItem = version.ItemIds.Length > 0 || version.ClassIds.Length > 0;
        if (target.Item is null && needsItem && !dry)
        {
            return new(StatusCodes.Status422UnprocessableEntity, "item-required", "Choose the configuration item the runbook acts on.", "configurationItemId");
        }

        if (target.Item is { } item && needsItem && !RunbookTargets.ItemAllowed(version, item, await CiClassIndex.LoadAsync(db, cancellationToken)))
        {
            return Conflict("target-not-allowed", "The runbook may not act on this configuration item.");
        }

        // Module 30: one client at most, and never another client's systems. A dry run without a target sends nothing.
        if (!(dry && target is { Ticket: null, AlertGroup: null, Item: null }) && !await RunbookTargets.KeepsToClientAsync(db, tenant, version, target, cancellationToken))
        {
            return Conflict("target-not-allowed", "The runbook may not act for this client.");
        }

        // A dry run may be made without a target; a named one must still be allowed.
        if (!(dry && target is { Ticket: null, Item: null }) && !RunbookTargets.GroupAllowed(version, target))
        {
            return Conflict("target-not-allowed", "The runbook may not act for this team.");
        }

        var steps = RunbookDocuments.ReadSteps(version.Steps);
        if ((await RunbookParts.LoadAsync(db, steps, cancellationToken)).Check(steps) is { Count: > 0 } broken)
        {
            return Conflict("runbook-changed", $"Something the runbook uses changed since it was saved ({broken[0].Step}: {broken[0].Code}). It needs a new version.");
        }

        if (dry || !version.ChangesSystems || start.ChangeId is not { } changeId)
        {
            return null;
        }

        // Named: an approved emergency change for the same item, whatever the calendar says.
        var change = await ChangeCore.Changes(db).AsNoTracking().FirstOrDefaultAsync(t => t.Id == changeId, cancellationToken);
        var covered = change is not null && (change.ClientId is null || change.ClientId == target.Client) && (target.Item is null
            || await db.TicketConfigurationItems.AnyAsync(l => l.TicketId == changeId && l.ConfigurationItemId == target.Item.Id, cancellationToken));
        return change?.Change?.Kind == ChangeKind.Emergency && change.Change.ApprovedAt is not null && covered
            && ChangeCore.StageOf(change) is ChangeStage.Scheduled or ChangeStage.Implementation
            ? null : Conflict("change-not-approved", "Name an approved emergency change that covers the configuration item.");
    }

    // The standard change of the run: raised from the runbook's template, submitted (refused in a blackout) and started at once.
    private async Task<(Ticket? Change, RunbookRefusal? Refusal)> RaiseChangeAsync(RunbookStart start, RunbookRun run, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var template = start.Version.ChangeTemplateId is { } id ? await db.ChangeTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.Active, cancellationToken) : null;
        if (template is null)
        {
            return (null, Conflict("change-template-unavailable", "The runbook's standard change template is no longer active."));
        }

        var actor = start.Requester?.Id ?? await AccountAsync(db, start.Runbook, cancellationToken);
        var name = start.Runbook.Name.En ?? start.Runbook.Name.Ar ?? start.Runbook.Key;
        // Saved first: the change's rows refer to the account.
        await db.SaveChangesAsync(cancellationToken);
        // The change is the client's whose systems the run changes, for a group that serves it.
        var before = tenant.NewRecordsClient;
        tenant.NewRecordsClient = start.Target.Client;
        var ticket = await ChangeCore.CreateAsync(db, settings, tenant, indexer, new ChangeDraft(
            $"{name} ({run.Number})", template.Description.En ?? template.Description.Ar, ChangeKind.Standard, actor, null, template,
            now, now + ChangeWindow, null, null, null), cancellationToken);
        ticket.ClientId = start.Target.Client;
        tenant.NewRecordsClient = before;
        if (start.Target.Item is { } item)
        {
            db.TicketConfigurationItems.Add(new Data.Cmdb.TicketConfigurationItem { TicketId = ticket.Id, ConfigurationItemId = item.Id, AddedById = start.Requester?.Id });
        }

        await db.SaveChangesAsync(cancellationToken);
        IReadOnlyList<ChangeConflictResponse> conflicts;
        await using (await ClientWork.UseTicketAsync(tenant, db, start.Target.Client, cancellationToken))
        {
            conflicts = await ChangeConflicts.ForAsync(db, ticket, cancellationToken);
        }

        if (await ChangeApprovals.SubmitAsync(db, approvals, audit, ticket, await settings.GetAsync(ChangeSettings.Changes, cancellationToken), conflicts, actor, now, cancellationToken) == SubmitError.Blackout)
        {
            return (null, Conflict("blackout", "The configuration item is in a blackout period: name an approved emergency change."));
        }

        // A client's change is given only to people who serve it, never to the runbook's own account.
        ticket.AssigneeId = ticket.ClientId is null ? actor : start.Requester?.Id;
        TicketWorkflow.Apply(ticket, TicketState.InProgress, null, null, now);
        ticket.Change!.Phase = ChangePhase.Implementation;
        ticket.Change.ActualStart = now;
        // The runbook does the work: the template's tasks for people are not needed.
        await RequestTasks.CancelOpenAsync(db, ticket.Id, now, cancellationToken);
        indexer.Upsert(ChangeSearch.Document(ticket, await ChangeSearch.StaffRolesAsync(db, cancellationToken)));
        return (ticket, null);
    }

    /// <summary>The runbook's own disabled account, made the first time (saved by the caller).</summary>
    public static async Task<Guid> AccountAsync(ZelvoDbContext db, Runbook runbook, CancellationToken cancellationToken)
    {
        if (await db.Runbooks.AsNoTracking().Where(r => r.Id == runbook.Id).Select(r => r.SystemUserId).SingleAsync(cancellationToken) is { } existing)
        {
            return existing;
        }

        var account = await SystemAccounts.CreateAsync(db, "runbook", runbook.Name.GetOrFallback(LocalizedText.English) ?? runbook.Key, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var taken = await db.Runbooks.Where(r => r.Id == runbook.Id && r.SystemUserId == null).ExecuteUpdateAsync(s => s.SetProperty(r => r.SystemUserId, account.Id), cancellationToken);
        return taken == 1 ? account.Id : (await db.Runbooks.AsNoTracking().Where(r => r.Id == runbook.Id).Select(r => r.SystemUserId).SingleAsync(cancellationToken))!.Value;
    }

    private static RunbookRefusal Conflict(string code, string message) => new(StatusCodes.Status409Conflict, code, message);
}
