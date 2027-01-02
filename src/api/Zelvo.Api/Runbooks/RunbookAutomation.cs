using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Ai.Features;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Events;
using Zelvo.Api.Identity;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Licensing;
using Zelvo.Notifications;

namespace Zelvo.Api.Runbooks;

/// <summary>
/// Runbooks that start without a person asking (task R2, decisions 11 and 13 of the Phase 4 plan):
/// looks at what happened (<see cref="RunbookSignalEntry"/>), starts the runbook a rule named or the
/// first whose trigger matches, and otherwise lets the AI choose among those that are only offered.
/// Low risk starts at once; medium and high wait for approval. Every start passes the guard rails
/// of <see cref="RunbookStarter"/>; what is held back or fails goes to people.
/// </summary>
internal sealed class RunbookAutomation(
    ZelvoDbContext db, TenantSettingsStore settings, RunbookStarter starter, RunbookApprovals approvals, EventEngine events, IAiGateway gateway, RunbookChooser chooser,
    IAuditLog audit, PendingNotifications notifications, TimeProvider time, ITenantContext tenant, ILicenseService? license = null)
{
    /// <summary>How long a start that met a busy runbook waits before the next try.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);

    private sealed record Candidate(Runbook Runbook, RunbookVersion Version, RunbookAutomatic Automatic, RunbookTarget Target, RunbookTrigger Trigger);

    /// <summary>Handles one signal and removes it, unless it is to be tried again.</summary>
    public async Task HandleAsync(Guid signalId, CancellationToken cancellationToken)
    {
        if (await db.RunbookSignals.AsNoTracking().FirstOrDefaultAsync(s => s.Id == signalId, cancellationToken) is not { } entry)
        {
            return;
        }

        var group = entry.AlertGroupId is { } g ? await db.AlertGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == g, cancellationToken) : null;
        var ticketId = entry.TicketId ?? group?.TicketId;
        var ticket = ticketId is { } t ? await db.Tickets.AsNoTracking().Include(x => x.Incident).Include(x => x.Requester).FirstOrDefaultAsync(x => x.Id == t, cancellationToken) : null;
        if (entry.Attempts > RunbookSignalEntry.MaxAttempts)
        {
            await GiveUpAsync(entry, null, ticket, "not-started", cancellationToken);
            return;
        }

        // Over before anything started.
        if ((group is null && ticket is null) || group?.State == AlertGroupState.Cleared || ticket?.State is TicketState.Resolved or TicketState.Closed)
        {
            await RemoveAsync(entry, cancellationToken);
            return;
        }

        if (entry.RunbookId is { } named)
        {
            var runbook = await db.Runbooks.AsNoTracking().FirstOrDefaultAsync(r => r.Id == named, cancellationToken);
            var version = runbook?.CurrentVersionId is { } current ? await db.RunbookVersions.AsNoTracking().SingleAsync(v => v.Id == current, cancellationToken) : null;
            if (runbook is not { Active: true } || version is null)
            {
                await GiveUpAsync(entry, runbook, ticket, "runbook-unavailable", cancellationToken);
                return;
            }

            var target = await RunbookTargets.FindAsync(db, version, entry.TicketId, entry.AlertGroupId, null, cancellationToken);
            await LaunchAsync(entry, new RunbookStart(runbook, version, target, null, entry.Kind == RunbookSignalKind.EventRule ? RunbookTrigger.EventRule : RunbookTrigger.WorkflowRule, null,
                RuleId: entry.RuleId, SignalId: entry.Id), ticket, cancellationToken);
            return;
        }

        var matching = await MatchingAsync(entry, group, ticket, cancellationToken);
        if (matching.FirstOrDefault(c => c.Automatic.StartItself) is { } first)
        {
            await LaunchAsync(entry, new RunbookStart(first.Runbook, first.Version, first.Target, null, first.Trigger, null, SignalId: entry.Id), ticket, cancellationToken);
        }
        else if (matching.Count > 0 && await SuggestAsync(matching, group, ticket, cancellationToken) is { } start)
        {
            await LaunchAsync(entry, start with { SignalId = entry.Id }, ticket, cancellationToken);
        }
        else
        {
            await RemoveAsync(entry, cancellationToken);
        }
    }

    // The active runbooks one of whose triggers matches and that may act on the target, in the order of their numbers; paused ones last.
    private async Task<List<Candidate>> MatchingAsync(RunbookSignalEntry entry, AlertGroup? group, Ticket? ticket, CancellationToken cancellationToken)
    {
        var runbooks = await db.Runbooks.AsNoTracking().Where(r => r.Active && r.HasTriggers && r.CurrentVersionId != null)
            .Join(db.RunbookVersions.AsNoTracking(), r => r.CurrentVersionId, v => v.Id, (r, v) => new { Runbook = r, Version = v })
            .OrderBy(x => x.Runbook.AutomaticPausedAt != null).ThenBy(x => x.Runbook.Sequence).ToListAsync(cancellationToken);
        if (runbooks.Count == 0)
        {
            return [];
        }

        var alertFacts = group is null ? null : await events.FactsAsync(group, cancellationToken);
        var incidentFacts = ticket is { Type: TicketType.Incident } ? await IncidentConditions.LoadAsync(db, ticket, cancellationToken) : null;
        var classes = await CiClassIndex.LoadAsync(db, cancellationToken);
        var found = new List<Candidate>();
        foreach (var x in runbooks)
        {
            if (RunbookDocuments.ReadAutomatic(x.Version.Automatic) is not { } automatic || (group?.Outcome == AlertGroupOutcome.Suppressed && !automatic.InMaintenance))
            {
                continue;
            }

            var byAlert = alertFacts is not null && automatic.Triggers.Any(t => t.Kind == RunbookTriggerKind.Alert && EventConditions.Matches(t.Conditions, t.Match, alertFacts));
            if (!byAlert && !(incidentFacts is not null && automatic.Triggers.Any(t => t.Kind == RunbookTriggerKind.Incident && IncidentConditions.Matches(t, incidentFacts))))
            {
                continue;
            }

            var target = await RunbookTargets.FindAsync(db, x.Version, entry.TicketId, entry.AlertGroupId, null, cancellationToken);
            var fits = (target.Item is { } item ? RunbookTargets.ItemAllowed(x.Version, item, classes) : x.Version is { ItemIds.Length: 0, ClassIds.Length: 0 })
                && RunbookTargets.GroupAllowed(x.Version, target);
            if (fits && await RunbookTargets.KeepsToClientAsync(db, tenant, x.Version, target, cancellationToken))
            {
                found.Add(new Candidate(x.Runbook, x.Version, automatic, target, byAlert ? RunbookTrigger.Alert : RunbookTrigger.Incident));
            }
        }

        return found;
    }

    private async Task LaunchAsync(RunbookSignalEntry entry, RunbookStart start, Ticket? ticket, CancellationToken cancellationToken)
    {
        var (run, refusal) = start.Version.Risk == RunbookRisk.Low ? await starter.StartAsync(start, cancellationToken) : await approvals.AskAsync(start, cancellationToken);
        if (run is not null)
        {
            if (start.SuggestionId is { } suggestion)
            {
                await db.RunbookSuggestions.Where(s => s.Id == suggestion).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, RunbookSuggestionState.Used)
                    .SetProperty(x => x.RunId, run.Id).SetProperty(x => x.DecidedAt, time.GetUtcNow()), cancellationToken);
            }

            return;
        }

        switch (refusal!.Code)
        {
            case "limit-concurrent" when entry.Attempts < RunbookSignalEntry.MaxAttempts:
                var due = time.GetUtcNow() + Retry;
                await db.RunbookSignals.Where(s => s.Id == entry.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DueAt, due), cancellationToken);
                break;
            case "already-running":
                await RemoveAsync(entry, cancellationToken);
                break;
            default:
                await GiveUpAsync(entry, start.Runbook, ticket, refusal.Code, cancellationToken);
                break;
        }
    }

    private Task<int> RemoveAsync(RunbookSignalEntry entry, CancellationToken cancellationToken) => db.RunbookSignals.Where(s => s.Id == entry.Id).ExecuteDeleteAsync(cancellationToken);

    // A runbook that should have started did not: people get the incident with the reason.
    private async Task GiveUpAsync(RunbookSignalEntry entry, Runbook? runbook, Ticket? ticket, string code, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var ticketId = ticket?.Id ?? (entry.AlertGroupId is { } group && entry.Kind == RunbookSignalKind.EventRule ? await events.RaiseForGroupAsync(group, cancellationToken) : null);
        if (runbook is not null)
        {
            if (ticketId is { } id)
            {
                var language = await LanguageAsync(ticket, cancellationToken);
                var terms = NotificationTexts.For(language).Terms;
                db.TicketComments.Add(new TicketComment
                {
                    TicketId = id, Visibility = CommentVisibility.Internal, Language = language, ByStaff = true, CreatedAt = time.GetUtcNow(),
                    AuthorId = await RunbookStarter.AccountAsync(db, runbook, cancellationToken),
                    Body = terms["runbook.held"].Replace("{{name}}", runbook.Name.GetOrFallback(language) ?? runbook.Key, StringComparison.Ordinal)
                        .Replace("{{reason}}", terms.GetValueOrDefault($"runbook.held.{code}") ?? terms["runbook.held.other"], StringComparison.Ordinal),
                });
            }

            audit.Add(AuditCategory.Change, "runbooks.automatic.refused", "runbook", runbook.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["code"] = code, ["signal"] = entry.Kind.ToString(), ["ruleId"] = entry.RuleId?.ToString(), ["ticketId"] = ticketId?.ToString(), ["alertGroupId"] = entry.AlertGroupId?.ToString(),
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await RemoveAsync(entry, cancellationToken);
    }

    private async Task<string> LanguageAsync(Ticket? ticket, CancellationToken cancellationToken) =>
        ticket?.Requester?.PreferredLanguage is LocalizedText.English or LocalizedText.Arabic ? ticket.Requester.PreferredLanguage!
            : await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken);

    // ---------------------------------------------------------------- the AI's choice

    // Asks the AI once per incident or alert group; answers a start only when the tenant lets the AI start low-risk runbooks.
    private async Task<RunbookStart?> SuggestAsync(List<Candidate> offered, AlertGroup? group, Ticket? ticket, CancellationToken cancellationToken)
    {
        var (groupId, ticketId) = (group?.Id, ticket?.Id);
        if (license?.IsModuleLicensed(LicensedModules.Ai) == false || !await AvailableAsync(cancellationToken)
            || await db.RunbookSuggestions.AnyAsync(s => (ticketId != null && s.TicketId == ticketId) || (groupId != null && s.AlertGroupId == groupId), cancellationToken))
        {
            return null;
        }

        var choice = await chooser.ChooseAsync(await SituationAsync(group, ticket, cancellationToken),
            [.. offered.Select(c => new OfferedRunbook(c.Runbook.Id, Both(c.Runbook.Name), Both(c.Runbook.Description),
                [.. RunbookDocuments.ReadInputs(c.Version.Inputs).Select(i => $"{i.Key} ({i.Type}{(i.Required ? ", required" : string.Empty)}): {(i.Label is { } l ? Both(l) : i.Key)}")]))],
            AgentAssist.People(ticket?.Requester), ticket is null ? "alert_group" : "ticket", ticketId ?? groupId!.Value, cancellationToken);
        if (offered.FirstOrDefault(c => c.Runbook.Id == choice.RunbookId) is not { } chosen)
        {
            return null;
        }

        // Only inputs the runbook has, with values that fit it; the others use their defaults.
        var schema = RunbookDocuments.ReadInputs(chosen.Version.Inputs);
        var values = await RunbookTargets.ValuesAsync(db, chosen.Runbook, chosen.Target, null, cancellationToken);
        var proposed = new JsonObject();
        foreach (var input in schema)
        {
            if (choice.Inputs[input.Key] is JsonValue value
                && RunbookTargets.Inputs([input], new JsonObject { [input.Key] = value.DeepClone() }, values) is { Problems.Count: 0 } check)
            {
                proposed[input.Key] = check.Input[input.Key]?.DeepClone();
            }
        }

        var suggestion = new RunbookSuggestion
        {
            RunbookId = chosen.Runbook.Id, VersionId = chosen.Version.Id, TicketId = ticketId, AlertGroupId = groupId, Inputs = proposed.ToJsonString(), Reason = choice.Reason,
            Confidence = choice.Confidence, AiCallId = choice.Call.CallId, CreatedAt = time.GetUtcNow(),
        };
        db.RunbookSuggestions.Add(suggestion);
        audit.Add(AuditCategory.Ai, "runbooks.suggested", "runbook", chosen.Runbook.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["suggestionId"] = suggestion.Id.ToString(), ["confidence"] = choice.Confidence, ["ticketId"] = ticketId?.ToString(), ["alertGroupId"] = groupId?.ToString(), ["aiCallId"] = choice.Call.CallId,
        });
        await db.SaveChangesAsync(cancellationToken);
        return chosen.Version.Risk == RunbookRisk.Low && (await settings.GetAsync(RunbookSettings.Settings, cancellationToken)).AiMayStartLowRisk
            ? new RunbookStart(chosen.Runbook, chosen.Version, chosen.Target, proposed, RunbookTrigger.Ai, null, SuggestionId: suggestion.Id) : null;
    }

    private async Task<bool> AvailableAsync(CancellationToken cancellationToken) =>
        (await gateway.AvailabilityAsync(cancellationToken)).Any(a => a is { Feature: AiFeatures.RunbookSuggest, Available: true });

    private async Task<string> SituationAsync(AlertGroup? group, Ticket? ticket, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        if (ticket is not null)
        {
            text.AppendLine(ticket.Title).AppendLine(ticket.Description);
            foreach (var name in await db.TicketConfigurationItems.AsNoTracking().Where(l => l.TicketId == ticket.Id)
                .Join(db.ConfigurationItems.AsNoTracking(), l => l.ConfigurationItemId, i => i.Id, (_, i) => i.Name).Take(10).ToListAsync(cancellationToken))
            {
                text.Append("Configuration item: ").AppendLine(name);
            }
        }

        if (group is not null)
        {
            foreach (var alert in await db.MonitoringAlerts.AsNoTracking().Where(a => a.GroupId == group.Id).OrderBy(a => a.Id).Take(10).ToListAsync(cancellationToken))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"Alert ({alert.Severity}) on {alert.Host}: {alert.Summary}");
                text.AppendLine(string.Join(", ", EventEngine.LabelsOf(alert).Take(20).Select(l => $"{l.Key}={l.Value}")));
            }
        }

        return text.ToString();
    }

    private static string Both(LocalizedText text) => string.Join(" / ", new[] { text.En, text.Ar }.Where(t => !string.IsNullOrWhiteSpace(t)));

    // ---------------------------------------------------------------- after a run

    /// <summary>
    /// An automatic run is about to end as <paramref name="status"/>: when it did not help, people
    /// get the incident and are told, and a runbook that failed too often is paused. Queued with the
    /// run's own save, except the incident, which is there first so that the run's note lands on it.
    /// </summary>
    public async Task EndingAsync(RunbookRun run, Runbook runbook, RunbookVersion version, RunbookRunStatus status, CancellationToken cancellationToken)
    {
        if (status == RunbookRunStatus.Succeeded)
        {
            return;
        }

        if (run.TicketId is null && run.AlertGroupId is { } group)
        {
            run.TicketId = await events.RaiseForGroupAsync(group, cancellationToken);
        }

        if (status is not (RunbookRunStatus.Failed or RunbookRunStatus.RolledBack))
        {
            return;
        }

        var ticket = run.TicketId is { } ticketId ? await db.Tickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken) : null;
        var item = run.ConfigurationItemId is { } itemId ? await db.ConfigurationItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken) : null;
        var target = new RunbookTarget(ticket, null, item);
        var managers = await RunbookApprovals.HoldersAsync(db, tenant, Permissions.RunbooksManage, target.Client, cancellationToken);
        var people = ticket?.AssigneeId is { } assignee ? [assignee]
            : ticket?.GroupId is { } team ? await db.SupportGroupMembers.AsNoTracking().Where(m => m.GroupId == team).Select(m => m.UserId).ToListAsync(cancellationToken) : [];
        notifications.Add(new NotificationRequest(NotificationEvents.RunbookFailed, people.Count > 0 ? people : managers, RunbookApprovals.Values(runbook, run, target),
            ticket is null ? $"/runbooks/runs/{run.Id}" : $"/incidents/{ticket.Id}", TicketId: run.TicketId));

        // The circuit breaker: failures in a row since the last success or since a person resumed it.
        var limit = (RunbookDocuments.ReadAutomatic(version.Automatic) ?? RunbookAutomatic.Default).PauseAfterFailures;
        var state = await db.Runbooks.AsNoTracking().Where(r => r.Id == runbook.Id).Select(r => new { r.AutomaticPausedAt, r.AutomaticResumedAt }).SingleAsync(cancellationToken);
        var since = state.AutomaticResumedAt ?? DateTimeOffset.MinValue;
        var before = await db.RunbookRuns.AsNoTracking().Where(r => r.RunbookId == runbook.Id && r.Id != run.Id && !r.DryRun && r.Trigger != RunbookTrigger.Manual && r.FinishedAt > since
                && (r.Status == RunbookRunStatus.Succeeded || r.Status == RunbookRunStatus.Failed || r.Status == RunbookRunStatus.RolledBack))
            .OrderByDescending(r => r.FinishedAt).Take(limit).Select(r => r.Status).ToListAsync(cancellationToken);
        if (state.AutomaticPausedAt is not null || before.TakeWhile(s => s != RunbookRunStatus.Succeeded).Count() + 1 < limit)
        {
            return;
        }

        var now = time.GetUtcNow();
        await db.Runbooks.Where(r => r.Id == runbook.Id && r.AutomaticPausedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AutomaticPausedAt, now).SetProperty(r => r.AutomaticPausedById, (Guid?)null), cancellationToken);
        audit.Add(AuditCategory.Change, "runbooks.automatic.paused", "runbook", runbook.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["failures"] = limit, ["run"] = run.Number, ["by"] = "circuit-breaker" });
        if (managers.Count > 0)
        {
            notifications.Add(new NotificationRequest(NotificationEvents.RunbookPaused, managers, RunbookApprovals.Values(runbook, run, target), $"/runbooks/{runbook.Id}"));
        }
    }
}
