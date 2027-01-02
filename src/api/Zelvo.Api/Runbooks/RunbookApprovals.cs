using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Identity;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Clients;
using Zelvo.Data.Identity;
using Zelvo.Data.Mcp;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;
using Zelvo.Notifications;

namespace Zelvo.Api.Runbooks;

/// <summary>
/// The approval of single runs (task R2, decision 11), in the queue of approvals for automation: a
/// holder of <c>runbooks.run</c> of the ticket's group and, for high-risk runbooks that change
/// systems, a change manager as well. Two different people, and never the one who asked.
/// </summary>
internal sealed class RunbookApprovals(ZelvoDbContext db, RunbookStarter starter, IAuditLog audit, RunbookSignal signal, TimeProvider time)
{
    /// <summary>The tool name of these approvals in the queue.</summary>
    public const string Tool = "run_runbook";

    /// <summary>Asks for the run: it waits for its approvers, who get a dry run of exactly this run to look at.</summary>
    public async Task<(RunbookRun? Run, RunbookRefusal? Refusal)> AskAsync(RunbookStart start, CancellationToken cancellationToken)
    {
        var (run, refusal) = await starter.StartAsync(start with { NeedsApproval = true }, cancellationToken);
        if (run is null)
        {
            return (null, refusal);
        }

        db.ChangeTracker.Clear();
        // The approvers can decide without it: a preview that cannot start is no reason to fail.
        var (preview, _) = await starter.StartAsync(start with { Trigger = RunbookTrigger.DryRun, SignalId = null, ChangeId = null, NeedsApproval = false }, cancellationToken);
        if (preview is not null)
        {
            await db.RunbookRuns.Where(r => r.Id == run.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.PreviewRunId, preview.Id), cancellationToken);
        }

        return (run, null);
    }

    /// <summary>Adds the approvals <paramref name="run"/> needs and tells those who may give them; saved with the run.</summary>
    public static async Task AddAsync(ZelvoDbContext db, ITenantContext tenant, PendingNotifications notifications, RunbookStart start, RunbookRun run, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (requester, version) = (start.Requester?.Id, start.Version);
        var team = start.Target.Ticket?.GroupId ?? start.Target.Item?.OwnerGroupId;
        var client = start.Target.Client;
        var holders = await HoldersAsync(db, tenant, Permissions.RunbooksRun, client, cancellationToken);
        var members = team is { } id ? await db.SupportGroupMembers.AsNoTracking().Where(m => m.GroupId == id).Select(m => m.UserId).ToListAsync(cancellationToken) : [];
        var ofTeam = holders.Where(h => h != requester && members.Contains(h)).ToList();
        // A team without anyone who may approve must not leave the run waiting for nobody.
        var approvers = ofTeam.Count > 0 ? ofTeam : [.. holders.Where(h => h != requester)];
        Add(Permissions.RunbooksRun, ofTeam.Count > 0 ? team : null);
        if (version is { Risk: RunbookRisk.High, ChangesSystems: true })
        {
            Add(Permissions.ChangesManage, null);
            approvers = [.. approvers.Union((await HoldersAsync(db, tenant, Permissions.ChangesManage, client, cancellationToken)).Where(h => h != requester))];
        }

        if (approvers.Count > 0)
        {
            notifications.Add(new NotificationRequest(NotificationEvents.RunbookApprovalRequested, approvers, Values(start.Runbook, run, start.Target), "/ai-approvals", TicketId: run.TicketId));
        }

        void Add(string permission, Guid? group) => db.McpActions.Add(new McpAction
        {
            ClientId = client, Tool = Tool, Permission = permission, ApproverGroupId = group, RunbookRunId = run.Id, OnBehalfOfId = requester, TicketId = run.TicketId, ApprovalRequired = true,
            Arguments = new JsonObject { ["run"] = run.Number, ["inputs"] = JsonNode.Parse(run.Input) }.ToJsonString(),
            Summary = $"{run.Number} {start.Runbook.Name.En ?? start.Runbook.Name.Ar}{(start.Target.Item is { } item ? $" — {item.Name}" : string.Empty)}",
            RequestedAt = now, ExpiresAt = now + McpAction.ApprovalWindow,
        });
    }

    /// <summary>What notifications about a run say.</summary>
    public static Dictionary<string, PlaceholderValue> Values(Runbook runbook, RunbookRun run, RunbookTarget? target) => new(StringComparer.Ordinal)
    {
        [Placeholders.RunbookName] = PlaceholderValue.OfText(runbook.Name),
        [Placeholders.RunbookRun] = PlaceholderValue.OfText(run.Number),
        [Placeholders.TicketNumber] = PlaceholderValue.OfText(target?.Ticket?.Number ?? "—"),
        [Placeholders.AlertItem] = PlaceholderValue.OfText(target?.Item?.Name ?? "—"),
    };

    /// <summary>Active people whose roles hold <paramref name="permission"/> and who serve <paramref name="client"/> (null: the organisation's own).</summary>
    public static async Task<List<Guid>> HoldersAsync(ZelvoDbContext db, ITenantContext tenant, string permission, Guid? client, CancellationToken cancellationToken)
    {
        var people = await db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active && u.ErasedAt == null && u.Roles.Any(r => r.Role!.Permissions.Any(p => p.Permission == permission)))
            .Select(u => u.Id).Take(200).ToListAsync(cancellationToken);
        var serving = await ClientAccessRules.WhoMaySeeAsync(tenant, db, client, people, cancellationToken);
        return [.. people.Where(serving.Contains)];
    }

    /// <summary>
    /// One approver's decision. The run starts once everyone it needs agreed; a run that cannot
    /// start now (paused, blackout) keeps waiting and says why.
    /// </summary>
    public async Task<RunbookRefusal?> DecideAsync(McpAction action, UserAccount approver, bool approve, string? note, CancellationToken cancellationToken)
    {
        var (runId, now) = (action.RunbookRunId!.Value, time.GetUtcNow());
        List<McpAction> all;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // The two approvers one after the other.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM runbook_runs WHERE id = {runId} FOR UPDATE", cancellationToken);
            var run = await db.RunbookRuns.AsNoTracking().SingleAsync(r => r.Id == runId, cancellationToken);
            all = await db.McpActions.Where(a => a.RunbookRunId == runId).ToListAsync(cancellationToken);
            var mine = all.Single(a => a.Id == action.Id);
            if (run.Status != RunbookRunStatus.WaitingApproval || run.StopRequestedById is not null || run.Code is not null || mine.StatusAt(now) != McpActionStatus.Pending)
            {
                return new(StatusCodes.Status409Conflict, "action-not-pending", "This run was already decided or has expired.");
            }

            if (approve && (run.RequestedById == approver.Id || all.Any(a => a.Id != mine.Id && a.DecidedById == approver.Id)))
            {
                return new(StatusCodes.Status409Conflict, "four-eyes", "Someone other than the person who asked, and than the other approver, approves this run.");
            }

            mine.DecidedById = approver.Id;
            mine.DecidedAt = now;
            mine.CompletedAt = now;
            mine.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            mine.Status = approve ? McpActionStatus.Succeeded : McpActionStatus.Rejected;
            audit.Add(AuditCategory.Change, approve ? "runbooks.run.approved" : "runbooks.run.rejected", "runbook", run.RunbookId.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["runId"] = runId.ToString(), ["run"] = run.Number, ["permission"] = mine.Permission });
            await db.SaveChangesAsync(cancellationToken);
            if (!approve)
            {
                // The job ends the run: its note, the other approval and, when nobody has it yet, the incident.
                await db.RunbookRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Code, "rejected").SetProperty(r => r.Error, mine.DecisionNote)
                    .SetProperty(r => r.NextAttemptAt, now), cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        if (!approve)
        {
            signal.Wake();
            return null;
        }

        if (all.Any(a => a.Status != McpActionStatus.Succeeded))
        {
            return null;
        }

        db.ChangeTracker.Clear();
        var (started, refusal) = await starter.ReleaseAsync(runId, cancellationToken);
        if (started)
        {
            return null;
        }

        // Not now: the approval is given again once what holds the run back is over.
        await db.McpActions.Where(a => a.Id == action.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, McpActionStatus.Pending).SetProperty(a => a.DecidedById, (Guid?)null)
            .SetProperty(a => a.DecidedAt, (DateTimeOffset?)null).SetProperty(a => a.CompletedAt, (DateTimeOffset?)null).SetProperty(a => a.DecisionNote, (string?)null), cancellationToken);
        return refusal ?? new(StatusCodes.Status409Conflict, "action-not-pending", "This run was already decided or has expired.");
    }
}
