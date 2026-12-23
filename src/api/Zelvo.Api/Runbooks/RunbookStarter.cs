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
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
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
internal sealed record RunbookStart(Runbook Runbook, RunbookVersion Version, RunbookTarget Target, JsonObject? Inputs, RunbookTrigger Trigger, UserAccount? Requester, Guid? ChangeId = null);

/// <summary>
/// Starts runs of runbooks: the target must be one the version may act on, the inputs must fit, and
/// a run that changes systems gets its standard change (module 17), refused in a blackout period
/// unless an approved emergency change is named. The steps themselves run in <see cref="RunbookJobs"/>.
/// </summary>
internal sealed class RunbookStarter(
    ZelvoDbContext db, ITenantContext tenant, TenantSettingsStore settings, ISearchIndexer indexer, ApprovalService approvals, IAuditLog audit, RunbookSignal signal, TimeProvider time)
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
            NextAttemptAt = now,
        };
        values["run.number"] = run.Number;
        run.Working = RunbookDocuments.Write(values);
        if (!dry && version.ChangesSystems)
        {
            if (start.ChangeId is { } changeId)
            {
                run.ChangeId = changeId;
            }
            else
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
        var position = 0;
        foreach (var step in RunbookDocuments.ReadSteps(version.Steps))
        {
            db.RunbookRunSteps.Add(new RunbookRunStep { RunId = run.Id, Phase = RunbookPhase.Forward, Position = position++, StepKey = step.Key });
        }

        audit.Add(dry ? AuditCategory.Admin : AuditCategory.Change, dry ? "runbooks.dry-run.started" : "runbooks.run.started", "runbook", runbook.Id.ToString(), Details(run, version));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        signal.Wake();
        return (run, null);
    }

    /// <summary>What the audit log keeps of a run.</summary>
    public static Dictionary<string, object?> Details(RunbookRun run, RunbookVersion version) => new(StringComparer.Ordinal)
    {
        ["runId"] = run.Id.ToString(),
        ["run"] = run.Number,
        ["version"] = version.Number,
        ["risk"] = version.Risk?.ToString(),
        ["trigger"] = run.Trigger.ToString(),
        ["ticketId"] = run.TicketId?.ToString(),
        ["alertGroupId"] = run.AlertGroupId?.ToString(),
        ["configurationItemId"] = run.ConfigurationItemId?.ToString(),
        ["changeId"] = run.ChangeId?.ToString(),
    };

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
        var covered = change is not null && (target.Item is null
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
        var ticket = await ChangeCore.CreateAsync(db, settings, tenant, indexer, new ChangeDraft(
            $"{name} ({run.Number})", template.Description.En ?? template.Description.Ar, ChangeKind.Standard, actor, null, template,
            now, now + ChangeWindow, null, null, null), cancellationToken);
        if (start.Target.Item is { } item)
        {
            db.TicketConfigurationItems.Add(new Data.Cmdb.TicketConfigurationItem { TicketId = ticket.Id, ConfigurationItemId = item.Id, AddedById = start.Requester?.Id });
        }

        await db.SaveChangesAsync(cancellationToken);
        var conflicts = await ChangeConflicts.ForAsync(db, ticket, cancellationToken);
        if (await ChangeApprovals.SubmitAsync(db, approvals, audit, ticket, await settings.GetAsync(ChangeSettings.Changes, cancellationToken), conflicts, actor, now, cancellationToken) == SubmitError.Blackout)
        {
            return (null, Conflict("blackout", "The configuration item is in a blackout period: name an approved emergency change."));
        }

        ticket.AssigneeId = actor;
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
