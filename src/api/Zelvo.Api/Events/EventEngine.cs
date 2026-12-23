using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Clients;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Connectors;
using Zelvo.Data.Directory;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Notifications;
using Zelvo.Tickets;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Events;

/// <summary>What one intake call did (task N1).</summary>
/// <param name="Created">New alerts.</param>
/// <param name="Updated">Repeats of open alerts, and alerts firing again within the flapping period.</param>
/// <param name="Resolved">Alerts that cleared.</param>
/// <param name="Ignored">Alerts without a key, and clears of alerts that were not open.</param>
/// <param name="Incidents">Incidents raised.</param>
/// <param name="Suppressed">Task N2: new alerts that came in a maintenance window.</param>
public sealed record AlertOutcome(int Created, int Updated, int Resolved, int Ignored, int Incidents = 0, int Suppressed = 0);

/// <summary>The tenant's grouping and flapping settings (task N1).</summary>
internal static class EventSettings
{
    /// <summary>Alerts within this many minutes on related items join one group (decision 10: 10 minutes).</summary>
    public static SettingDefinition<int> GroupingWindowMinutes { get; } = new("events.groupingWindowMinutes", 10, Identity.Permissions.EventsManage, m => m is >= 1 and <= 240);

    /// <summary>An alert that clears and fires again within this many minutes counts as the same alert (0: off).</summary>
    public static SettingDefinition<int> FlapMinutes { get; } = new("events.flapMinutes", 15, Identity.Permissions.EventsManage, m => m is >= 0 and <= 240);

    /// <summary>Relationship steps between items whose alerts group together (decision 10).</summary>
    public const int GroupingSteps = 2;

    /// <summary>Steps followed to find the business services an item's fault reaches.</summary>
    public const int ServiceDepth = 10;
}

/// <summary>
/// The event engine (module 22, task N1): every intake (E7's webhooks, Alerts mailboxes, the
/// events API) hands it normalised alerts. It deduplicates by key, counts flapping alerts as one,
/// finds each new alert's configuration item with G2's identifiers, groups related alerts
/// (decision 10: the same item or items within two relationship steps, within the grouping
/// window; the group's root is the item furthest down the impact chain), and lets the first
/// matching event rule decide once per group: raise an incident, add to the group's incident,
/// notify or ignore. When every alert of a group cleared, the group clears and, when its rule
/// says so, its incident is resolved. One tenant's alerts are processed one call at a time.
/// </summary>
internal sealed class EventEngine(
    ZelvoDbContext db, IncidentIntake incidents, IAuditLog audit, TimeProvider time, TenantSettingsStore settings, PendingNotifications? notifications = null, ITenantContext? tenant = null,
    Zelvo.Licensing.ILicenseService? license = null)
{
    private sealed class Run
    {
        public required MonitoringSource Source { get; init; }

        public required DateTimeOffset Now { get; init; }

        public required int WindowMinutes { get; init; }

        public required int FlapMinutes { get; init; }

        public required string Language { get; init; }

        public required IReadOnlyDictionary<string, string> Terms { get; init; }

        public required PriorityMatrix Matrix { get; init; }

        public required List<EventRule> Rules { get; init; }

        public TimeZoneInfo? Zone { get; set; }

        public CiClassIndex? Classes { get; set; }

        /// <summary>Task N2: the maintenance windows in force.</summary>
        public MaintenanceCoverage? Coverage { get; set; }

        public int Suppressed { get; set; }

        public int Created { get; set; }

        public int Updated { get; set; }

        public int Resolved { get; set; }

        public int Ignored { get; set; }

        public int Incidents { get; set; }
    }

    /// <summary>Processes <paramref name="alerts"/> of <paramref name="source"/>; run with the source's tenant set.</summary>
    public async Task<AlertOutcome> ProcessAsync(MonitoringSource source, IReadOnlyList<IncomingAlert> alerts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(alerts);
        // Task T1: a client's source finds only the client's items; the organisation's finds every client's.
        await using var clients = await ClientWork.UseSourceAsync(tenant, db, source.ClientId, cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        // One call per tenant at a time: grouping looks at what the call before it made.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('zelvo.events'), hashtext({source.TenantId.ToString()}))", cancellationToken)
            .ConfigureAwait(false);
        var run = await RunAsync(source, cancellationToken).ConfigureAwait(false);

        foreach (var alert in alerts)
        {
            if (alert.Key is not { Length: > 0 } key)
            {
                run.Ignored++;
                continue;
            }

            key = key.Length <= MonitoringAlert.KeyMaxLength ? key : key[..MonitoringAlert.KeyMaxLength];
            await ProcessOneAsync(run, alert, key, cancellationToken).ConfigureAwait(false);
        }

        if (db.Entry(source).State == EntityState.Detached)
        {
            db.MonitoringSources.Attach(source);
        }

        source.LastAlertAt = run.Now;
        audit.Add(AuditCategory.Change, "events.alerts.received", "monitoring_source", source.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["created"] = run.Created, ["updated"] = run.Updated, ["resolved"] = run.Resolved, ["ignored"] = run.Ignored, ["incidents"] = run.Incidents, ["suppressed"] = run.Suppressed,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new AlertOutcome(run.Created, run.Updated, run.Resolved, run.Ignored, run.Incidents, run.Suppressed);
    }

    /// <summary>
    /// Task N2: suppressed alerts whose maintenance window ended (or was removed, or whose change
    /// ended Failed or Backed out) while they still fire are handled by the event rules now, as if
    /// they had just come. Alerts still covered by a window keep it (or the next one). Returns how
    /// many were released.
    /// </summary>
    public async Task<int> ReleaseEndedAsync(CancellationToken cancellationToken)
    {
        var suppressed = await db.MonitoringAlerts.AsNoTracking().Where(a => a.State == AlertState.Suppressed).Select(a => a.TenantId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (suppressed == Guid.Empty)
        {
            return 0;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('zelvo.events'), hashtext({suppressed.ToString()}))", cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var coverage = await MaintenanceCoverage.AtAsync(db, now, cancellationToken).ConfigureAwait(false);
        var alerts = await db.MonitoringAlerts.Where(a => a.State == AlertState.Suppressed).OrderBy(a => a.Id).Take(500).ToListAsync(cancellationToken).ConfigureAwait(false);
        var runs = new Dictionary<Guid, Run>();
        var released = 0;
        foreach (var alert in alerts)
        {
            if (await coverage.CoveringAsync(alert.ConfigurationItemId, cancellationToken).ConfigureAwait(false) is { } still)
            {
                alert.SuppressedByChangeId = still.ChangeId;
                alert.SuppressedByWindowId = still.WindowId;
                continue;
            }

            if (!runs.TryGetValue(alert.SourceId, out var run))
            {
                var source = await db.MonitoringSources.SingleAsync(s => s.Id == alert.SourceId, cancellationToken).ConfigureAwait(false);
                run = await RunAsync(source, cancellationToken).ConfigureAwait(false);
                run.Coverage = coverage;
                runs[alert.SourceId] = run;
            }

            var previous = alert.GroupId is { } g ? await db.AlertGroups.SingleOrDefaultAsync(x => x.Id == g, cancellationToken).ConfigureAwait(false) : null;
            alert.State = AlertState.Firing;
            alert.SuppressedByChangeId = null;
            alert.SuppressedByWindowId = null;
            alert.GroupId = null;
            alert.TicketId = null;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            audit.Add(AuditCategory.Change, "events.alert-released", "monitoring_alert", alert.Id.ToString(CultureInfo.InvariantCulture));
            await PlaceAsync(run, alert, cancellationToken).ConfigureAwait(false);
            if (previous is not null)
            {
                await ClearGroupAsync(run, previous, null, cancellationToken).ConfigureAwait(false);
            }

            released++;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return released;
    }

    private async Task<Run> RunAsync(MonitoringSource source, CancellationToken cancellationToken)
    {
        var language = await db.TenantSettings.AsNoTracking().Where(s => s.Key == "localization.defaultLanguage").Select(s => s.Value).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            is "\"ar\"" ? LocalizedText.Arabic : LocalizedText.English;
        return new Run
        {
            Source = source,
            Now = time.GetUtcNow(),
            WindowMinutes = await settings.GetAsync(EventSettings.GroupingWindowMinutes, cancellationToken).ConfigureAwait(false),
            FlapMinutes = await settings.GetAsync(EventSettings.FlapMinutes, cancellationToken).ConfigureAwait(false),
            Language = language,
            Terms = NotificationTexts.For(language).Terms,
            Matrix = await TicketSettingKeys.ReadAsync(db, TicketSettingKeys.PriorityMatrix, PriorityMatrix.Default, m => m.IsValid(), cancellationToken).ConfigureAwait(false),
            Rules = await db.EventRules.AsNoTracking().Where(r => r.Active).OrderBy(r => r.Position).ThenBy(r => r.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false),
        };
    }

    private async Task ProcessOneAsync(Run run, IncomingAlert incoming, string key, CancellationToken cancellationToken)
    {
        var now = run.Now;
        var source = run.Source;
        var open = await db.MonitoringAlerts.FirstOrDefaultAsync(a => a.SourceId == source.Id && a.Key == key && a.State != AlertState.Cleared, cancellationToken)
            .ConfigureAwait(false);
        var group = open?.GroupId is { } gid ? await db.AlertGroups.FirstOrDefaultAsync(g => g.Id == gid, cancellationToken).ConfigureAwait(false) : null;
        var ticket = await TicketOfAsync(group, cancellationToken).ConfigureAwait(false);
        if (open is not null && ticket is { State: TicketState.Closed })
        {
            // Its incident is closed: the alert's next firing starts over.
            open.State = AlertState.Cleared;
            open.ClearedAt = now;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await ClearGroupAsync(run, group!, null, cancellationToken).ConfigureAwait(false);
            open = null;
            group = null;
            ticket = null;
        }

        if (incoming.Cleared)
        {
            if (open is null)
            {
                run.Ignored++;
                return;
            }

            open.State = AlertState.Cleared;
            open.ClearedAt = now;
            open.LastSeenAt = now;
            if (ticket is not null)
            {
                Note(source, ticket, $"{run.Terms.GetValueOrDefault("monitoring.resolved")}: {open.Summary}", run.Language, now);
                ticket.UpdatedAt = now;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (group is not null)
            {
                await ClearGroupAsync(run, group, ticket, cancellationToken).ConfigureAwait(false);
            }

            run.Resolved++;
            return;
        }

        if (open is not null)
        {
            open.Count++;
            open.LastSeenAt = now;
            Refresh(open, incoming);
            if (group is not null)
            {
                group.LastAlertAt = now;
            }

            if (ticket is not null && open.State != AlertState.Suppressed)
            {
                Note(source, ticket, $"{(run.Terms.GetValueOrDefault("monitoring.fired-again") ?? string.Empty).Replace("{count}", open.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)}: {open.Summary}",
                    run.Language, now);
                ticket.UpdatedAt = now;
            }

            run.Updated++;
            return;
        }

        // Flapping: cleared a moment ago and firing again counts as the same alert.
        if (run.FlapMinutes > 0)
        {
            var since = now.AddMinutes(-run.FlapMinutes);
            var flapping = await db.MonitoringAlerts.Where(a => a.SourceId == source.Id && a.Key == key && a.State == AlertState.Cleared && a.ClearedAt >= since)
                .OrderByDescending(a => a.ClearedAt).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (flapping is not null && await ReopenAsync(run, flapping, incoming, cancellationToken).ConfigureAwait(false))
            {
                run.Updated++;
                return;
            }
        }

        await NewAlertAsync(run, incoming, key, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> ReopenAsync(Run run, MonitoringAlert alert, IncomingAlert incoming, CancellationToken cancellationToken)
    {
        var group = alert.GroupId is { } gid ? await db.AlertGroups.FirstOrDefaultAsync(g => g.Id == gid, cancellationToken).ConfigureAwait(false) : null;
        var ticket = await TicketOfAsync(group, cancellationToken).ConfigureAwait(false);
        if (ticket is { State: TicketState.Closed } || group?.Outcome == AlertGroupOutcome.Suppressed)
        {
            return false;
        }

        alert.State = group?.State == AlertGroupState.Acknowledged ? AlertState.Acknowledged : AlertState.Firing;
        alert.ClearedAt = null;
        alert.Count++;
        alert.FlapCount++;
        alert.LastSeenAt = run.Now;
        Refresh(alert, incoming);
        if (group is not null)
        {
            group.LastAlertAt = run.Now;
            if (group.State == AlertGroupState.Cleared)
            {
                group.State = AlertGroupState.Open;
                group.ClearedAt = null;
            }
        }

        if (ticket is not null)
        {
            Note(run.Source, ticket, $"{(run.Terms.GetValueOrDefault("monitoring.flapping") ?? string.Empty).Replace("{count}", alert.FlapCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)}: {alert.Summary}",
                run.Language, run.Now);
            if (ticket.State == TicketState.Resolved && TicketWorkflow.Check(ticket, TicketState.Reopened, null, null) == TransitionError.None)
            {
                TicketWorkflow.Apply(ticket, TicketState.Reopened, null, null, run.Now);
                await incidents.UpdateClocksAsync([ticket], run.Now, cancellationToken).ConfigureAwait(false);
                await incidents.IndexAsync([ticket], cancellationToken).ConfigureAwait(false);
            }

            ticket.UpdatedAt = run.Now;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task NewAlertAsync(Run run, IncomingAlert incoming, string key, CancellationToken cancellationToken)
    {
        var now = run.Now;
        var (itemId, match) = await FindItemAsync(incoming, cancellationToken).ConfigureAwait(false);
        var alert = new MonitoringAlert
        {
            TenantId = run.Source.TenantId,
            SourceId = run.Source.Id,
            Key = key,
            State = AlertState.Firing,
            FirstSeenAt = now,
            LastSeenAt = now,
            ConfigurationItemId = itemId,
            CiMatch = match,
        };
        Refresh(alert, incoming);
        db.MonitoringAlerts.Add(alert);
        run.Created++;

        // Task N2: an alert on an item under planned change is kept as suppressed: no incident, no notification.
        run.Coverage ??= await MaintenanceCoverage.AtAsync(db, now, cancellationToken).ConfigureAwait(false);
        if (await run.Coverage.CoveringAsync(alert.ConfigurationItemId, cancellationToken).ConfigureAwait(false) is { } window)
        {
            await SuppressAsync(run, alert, window, cancellationToken).ConfigureAwait(false);
            return;
        }

        await PlaceAsync(run, alert, cancellationToken).ConfigureAwait(false);
    }

    private async Task SuppressAsync(Run run, MonitoringAlert alert, ActiveWindow window, CancellationToken cancellationToken)
    {
        alert.State = AlertState.Suppressed;
        alert.SuppressedByChangeId = window.ChangeId;
        alert.SuppressedByWindowId = window.WindowId;
        run.Suppressed++;
        var clientId = await ClientOfAsync(run, alert, cancellationToken).ConfigureAwait(false);
        var group = await FindGroupAsync(run, alert, clientId, suppressed: true, cancellationToken).ConfigureAwait(false);
        if (group is null)
        {
            group = new AlertGroup
            {
                TenantId = run.Source.TenantId, ClientId = clientId, Title = alert.Summary.Length <= AlertGroup.TitleMaxLength ? alert.Summary : alert.Summary[..AlertGroup.TitleMaxLength],
                Severity = alert.Severity, State = AlertGroupState.Open, Outcome = AlertGroupOutcome.Suppressed, RootConfigurationItemId = alert.ConfigurationItemId, Host = alert.Host,
                OpenedAt = run.Now, LastAlertAt = run.Now,
            };
            db.AlertGroups.Add(group);
            // Task R2: only for runbooks that allow it in maintenance windows.
            await SignalRunbooksAsync(group, null, run.Now, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            group.LastAlertAt = run.Now;
            if (alert.Severity < group.Severity)
            {
                group.Severity = alert.Severity;
            }
        }

        alert.GroupId = group.Id;
        audit.Add(AuditCategory.Change, "events.alert-suppressed", "alert_group", group.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["change"] = window.ChangeId, ["window"] = window.WindowId,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Puts a firing alert into a group (an existing one, or a new one the event rules decide on).</summary>
    private async Task PlaceAsync(Run run, MonitoringAlert alert, CancellationToken cancellationToken)
    {
        var now = run.Now;
        var clientId = await ClientOfAsync(run, alert, cancellationToken).ConfigureAwait(false);
        var group = await FindGroupAsync(run, alert, clientId, suppressed: false, cancellationToken).ConfigureAwait(false);
        if (group is not null)
        {
            alert.GroupId = group.Id;
            if (group.State == AlertGroupState.Acknowledged)
            {
                alert.State = AlertState.Acknowledged;
            }

            group.LastAlertAt = now;
            if (alert.Severity < group.Severity)
            {
                group.Severity = alert.Severity;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (alert.ConfigurationItemId is not null)
            {
                await UpdateRootAsync(group, cancellationToken).ConfigureAwait(false);
            }

            var ticket = await TicketOfAsync(group, cancellationToken).ConfigureAwait(false);
            if (ticket is { State: not TicketState.Closed } && group.Outcome == AlertGroupOutcome.Incident)
            {
                alert.TicketId = ticket.Id;
                Note(run.Source, ticket, $"{run.Terms.GetValueOrDefault("monitoring.related")}: {alert.Summary}{Where(alert)}", run.Language, now);
                await LinkItemAsync(ticket, alert.ConfigurationItemId, cancellationToken).ConfigureAwait(false);
                ticket.UpdatedAt = now;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        group = new AlertGroup
        {
            TenantId = run.Source.TenantId,
            ClientId = clientId,
            Title = alert.Summary.Length <= AlertGroup.TitleMaxLength ? alert.Summary : alert.Summary[..AlertGroup.TitleMaxLength],
            Severity = alert.Severity,
            State = AlertGroupState.Open,
            RootConfigurationItemId = alert.ConfigurationItemId,
            Host = alert.Host,
            OpenedAt = now,
            LastAlertAt = now,
        };
        db.AlertGroups.Add(group);
        alert.GroupId = group.Id;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var facts = await FactsAsync(run, alert, cancellationToken).ConfigureAwait(false);
        var rule = run.Rules.FirstOrDefault(r => EventConditions.Matches(EventConditions.Read(r.Conditions), r.Match, facts));
        group.RuleId = rule?.Id;
        group.CloseOnClear = rule?.CloseOnClear ?? false;
        // Task R2: without module 29 nothing would run the runbook, so people get the incident at once.
        var raise = rule is { Action: EventRuleAction.CreateIncident }
            || (rule is { Action: EventRuleAction.RunRunbook } && license?.IsModuleLicensed(Zelvo.Licensing.LicensedModules.Runbooks) == false);
        group.Outcome = raise ? AlertGroupOutcome.Incident : rule?.Action switch
        {
            null => AlertGroupOutcome.Unmatched,
            EventRuleAction.Ignore => AlertGroupOutcome.Ignored,
            EventRuleAction.Notify => AlertGroupOutcome.Notified,
            EventRuleAction.AddToIncident => AlertGroupOutcome.Waiting,
            EventRuleAction.RunRunbook => AlertGroupOutcome.Runbook,
            _ => AlertGroupOutcome.Incident,
        };
        if (raise)
        {
            var ticket = await RaiseAsync(run, rule!, alert, cancellationToken).ConfigureAwait(false);
            group.TicketId = ticket.Id;
            alert.TicketId = ticket.Id;
            run.Incidents++;
        }

        if (rule?.Action != EventRuleAction.Ignore)
        {
            await SignalRunbooksAsync(group, rule, now, cancellationToken).ConfigureAwait(false);
        }

        if (rule is { Action: not EventRuleAction.Ignore })
        {
            await NotifyAsync(run, rule, group, alert, cancellationToken).ConfigureAwait(false);
        }

        audit.Add(AuditCategory.Create, "events.group-opened", "alert_group", group.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["source"] = run.Source.Id, ["rule"] = rule?.Id, ["outcome"] = group.Outcome.ToString(), ["ticket"] = group.TicketId,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Task R2: the runbook the rule named, or every runbook with triggers, is looked at by the
    /// runbook job a moment after this change is saved.
    /// </summary>
    private async Task SignalRunbooksAsync(AlertGroup group, EventRule? rule, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (rule?.RunbookId is null && !await db.Runbooks.AnyAsync(r => r.Active && r.HasTriggers, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        db.RunbookSignals.Add(new Data.Runbooks.RunbookSignalEntry
        {
            TenantId = group.TenantId, Kind = rule?.RunbookId is null ? Data.Runbooks.RunbookSignalKind.AlertGroup : Data.Runbooks.RunbookSignalKind.EventRule,
            AlertGroupId = group.Id, TicketId = group.TicketId, RunbookId = rule?.RunbookId, RuleId = rule?.RunbookId is null ? null : rule.Id, CreatedAt = now, DueAt = now,
        });
    }

    /// <summary>Task R2: what the conditions of runbook triggers look at for <paramref name="group"/>: its first alert.</summary>
    internal async Task<AlertFacts?> FactsAsync(AlertGroup group, CancellationToken cancellationToken)
    {
        var alert = await db.MonitoringAlerts.AsNoTracking().Where(a => a.GroupId == group.Id).OrderBy(a => a.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (alert is null)
        {
            return null;
        }

        var source = await db.MonitoringSources.AsNoTracking().SingleAsync(s => s.Id == alert.SourceId, cancellationToken).ConfigureAwait(false);
        return await FactsAsync(await RunAsync(source, cancellationToken).ConfigureAwait(false), alert, cancellationToken, always: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Task R2: raises the incident of a group whose rule ran a runbook that did not help, with the
    /// rule's group, category, location and priority. Null when the group cleared or has one already.
    /// </summary>
    internal async Task<Guid?> RaiseForGroupAsync(Guid groupId, CancellationToken cancellationToken)
    {
        var tenant = await db.AlertGroups.AsNoTracking().Where(g => g.Id == groupId).Select(g => g.TenantId).SingleAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('zelvo.events'), hashtext({tenant.ToString()}))", cancellationToken).ConfigureAwait(false);
        var group = await db.AlertGroups.SingleAsync(g => g.Id == groupId, cancellationToken).ConfigureAwait(false);
        await db.Entry(group).ReloadAsync(cancellationToken).ConfigureAwait(false);
        var rule = group.RuleId is { } r ? await db.EventRules.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r, cancellationToken).ConfigureAwait(false) : null;
        if (group.TicketId is not null || group.State == AlertGroupState.Cleared || group.Outcome != AlertGroupOutcome.Runbook || rule is null)
        {
            return group.TicketId;
        }

        var alerts = await db.MonitoringAlerts.Where(a => a.GroupId == groupId && a.State != AlertState.Cleared).OrderBy(a => a.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var first = alerts[0];
        var source = await db.MonitoringSources.SingleAsync(s => s.Id == first.SourceId, cancellationToken).ConfigureAwait(false);
        var ticket = await RaiseAsync(await RunAsync(source, cancellationToken).ConfigureAwait(false), rule, first, cancellationToken).ConfigureAwait(false);
        group.TicketId = ticket.Id;
        group.Outcome = AlertGroupOutcome.Incident;
        foreach (var alert in alerts)
        {
            alert.TicketId = ticket.Id;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return ticket.Id;
    }

    private async Task<Ticket> RaiseAsync(Run run, EventRule rule, MonitoringAlert alert, CancellationToken cancellationToken)
    {
        var description = string.Join("\n\n", new[] { alert.Description, Where(alert).TrimStart(' ', '(').TrimEnd(')') }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var ticket = await incidents.CreateAsync(run.Source.TenantId, new IncidentIntakeRequest(
            alert.Summary, description, TicketChannel.Monitoring, run.Source.SystemUserId, CategoryId: rule.CategoryId, GroupId: rule.GroupId,
            ClientId: await ClientOfAsync(run, alert, cancellationToken).ConfigureAwait(false)), run.Now, cancellationToken).ConfigureAwait(false);
        // Saved first: the severity changes the priority, and the clocks follow it.
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        ticket.LocationId = rule.LocationId;
        var (impact, urgency) = rule.Priority is { } fixedPriority ? LevelsOf(run.Matrix, fixedPriority) : (alert.Impact, alert.Urgency);
        ticket.Incident!.Impact = Math.Clamp(impact, 1, run.Matrix.Impacts.Count);
        ticket.Incident.Urgency = Math.Clamp(urgency, 1, run.Matrix.Urgencies.Count);
        ticket.Incident.Priority = run.Matrix.PriorityOf(ticket.Incident.Impact, ticket.Incident.Urgency);
        await LinkItemAsync(ticket, alert.ConfigurationItemId, cancellationToken).ConfigureAwait(false);
        await incidents.UpdateClocksAsync([ticket], run.Now, cancellationToken).ConfigureAwait(false);
        return ticket;
    }

    /// <summary>The first impact and urgency the matrix gives <paramref name="priority"/> (the closest when none does).</summary>
    internal static (int Impact, int Urgency) LevelsOf(PriorityMatrix matrix, int priority)
    {
        (int, int, int) best = (int.MaxValue, 2, 2);
        for (var i = 1; i <= matrix.Impacts.Count; i++)
        {
            for (var u = 1; u <= matrix.Urgencies.Count; u++)
            {
                var distance = Math.Abs(matrix.PriorityOf(i, u) - priority);
                if (distance < best.Item1)
                {
                    best = (distance, i, u);
                }
            }
        }

        return (best.Item2, best.Item3);
    }

    private async Task NotifyAsync(Run run, EventRule rule, AlertGroup group, MonitoringAlert alert, CancellationToken cancellationToken)
    {
        if (notifications is null)
        {
            return;
        }

        var recipients = new HashSet<Guid>();
        foreach (var recipient in RecipientsOf(rule))
        {
            switch (recipient)
            {
                case "group" when rule.GroupId is { } g:
                    recipients.UnionWith(await MembersAsync(g, false, cancellationToken).ConfigureAwait(false));
                    break;
                case "groupLeads" when rule.GroupId is { } g:
                    recipients.UnionWith(await MembersAsync(g, true, cancellationToken).ConfigureAwait(false));
                    break;
                case { } r when r.StartsWith("user:", StringComparison.Ordinal) && Guid.TryParse(r[5..], out var user):
                    recipients.Add(user);
                    break;
                case { } r when r.StartsWith("group:", StringComparison.Ordinal) && Guid.TryParse(r[6..], out var other):
                    recipients.UnionWith(await MembersAsync(other, false, cancellationToken).ConfigureAwait(false));
                    break;
                case { } r when r.StartsWith("groupLeads:", StringComparison.Ordinal) && Guid.TryParse(r[11..], out var led):
                    recipients.UnionWith(await MembersAsync(led, true, cancellationToken).ConfigureAwait(false));
                    break;
                case { } r when r.StartsWith("role:", StringComparison.Ordinal):
                    var key = r[5..];
                    recipients.UnionWith(await db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active && u.ErasedAt == null && u.Roles.Any(x => x.Role!.Key == key))
                        .Select(u => u.Id).Take(200).ToListAsync(cancellationToken).ConfigureAwait(false));
                    break;
            }
        }

        // Only staff who may see the event console.
        var staff = recipients.Count == 0 ? [] : await db.Users.AsNoTracking()
            .Where(u => recipients.Contains(u.Id) && u.Status == UserStatus.Active && u.ErasedAt == null
                && u.Roles.Any(r => r.Role!.Permissions.Any(p => p.Permission == Identity.Permissions.EventsRead)))
            .Select(u => u.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (staff.Count == 0)
        {
            return;
        }

        var item = alert.ConfigurationItemId is { } id
            ? await db.ConfigurationItems.AsNoTracking().Where(i => i.Id == id).Select(i => i.Number + " " + i.Name).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            : alert.Host;
        notifications.Add(new NotificationRequest(NotificationEvents.AlertGroupOpened, staff, new Dictionary<string, PlaceholderValue>(StringComparer.Ordinal)
        {
            [Placeholders.AlertTitle] = PlaceholderValue.OfText(group.Title),
            [Placeholders.AlertSeverity] = PlaceholderValue.OfTerm($"alert.severity.{group.Severity}"),
            [Placeholders.AlertSource] = PlaceholderValue.OfText(run.Source.Name),
            [Placeholders.AlertItem] = PlaceholderValue.OfText(item ?? "-"),
        }, $"/events?group={group.Id}", TicketId: group.TicketId));
    }

    /// <summary>The recipients a rule names.</summary>
    internal static List<string> RecipientsOf(EventRule rule)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(rule.Recipients) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private Task<List<Guid>> MembersAsync(Guid group, bool leads, CancellationToken cancellationToken) =>
        db.SupportGroupMembers.AsNoTracking().Where(m => m.GroupId == group && (!leads || m.IsLead)).Select(m => m.UserId).ToListAsync(cancellationToken);

    /// <summary>
    /// Clears <paramref name="group"/> when none of its alerts is open any more: a note on its
    /// incident and, when its rule said so, the incident resolved.
    /// </summary>
    private async Task ClearGroupAsync(Run run, AlertGroup group, Ticket? ticket, CancellationToken cancellationToken)
    {
        if (await db.MonitoringAlerts.AnyAsync(a => a.GroupId == group.Id && a.State != AlertState.Cleared, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        group.State = AlertGroupState.Cleared;
        group.ClearedAt = run.Now;
        group.LastAlertAt = run.Now;
        audit.Add(AuditCategory.Change, "events.group-cleared", "alert_group", group.Id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ticket"] = group.TicketId, ["resolve"] = group.CloseOnClear,
        });
        if (ticket is null || ticket.State == TicketState.Closed)
        {
            return;
        }

        var notes = $"{run.Terms.GetValueOrDefault("monitoring.group-cleared")}: {group.Title}";
        if (group.CloseOnClear && TicketWorkflow.Check(ticket, TicketState.Resolved, null, notes) == TransitionError.None)
        {
            TicketWorkflow.Apply(ticket, TicketState.Resolved, null, notes, run.Now);
            await incidents.UpdateClocksAsync([ticket], run.Now, cancellationToken).ConfigureAwait(false);
        }

        ticket.UpdatedAt = run.Now;
        await incidents.IndexAsync([ticket], cancellationToken).ConfigureAwait(false);
    }

    private async Task<Ticket?> TicketOfAsync(AlertGroup? group, CancellationToken cancellationToken) =>
        group?.TicketId is { } id ? await db.Tickets.Include(t => t.Incident).FirstOrDefaultAsync(t => t.Id == id, cancellationToken).ConfigureAwait(false) : null;

    /// <summary>
    /// The configuration item an alert names, by G2's identifiers: host name, then IP address, then
    /// resource id, then an item named like the host. One match links; several leave it unlinked.
    /// </summary>
    private async Task<(Guid? Item, CiMatch Match)> FindItemAsync(IncomingAlert alert, CancellationToken cancellationToken)
    {
        var tries = new List<string>();
        if (CmdbIdentification.Identifier("hostName", alert.Host) is { } host)
        {
            tries.Add(host);
        }

        if (CmdbIdentification.Identifier("ipAddress", alert.IpAddress) is { } ip)
        {
            tries.Add(ip);
        }

        if (CmdbIdentification.Identifier("resourceId", alert.ResourceId) is { } resource)
        {
            tries.Add(resource);
        }

        var ambiguous = false;
        foreach (var identifier in tries)
        {
            var found = await db.Database.SqlQuery<Guid>($"""
                SELECT id AS "Value" FROM configuration_items
                WHERE identifiers @> {new[] { identifier }} AND status <> 'Retired' AND merged_into_id IS NULL
                ORDER BY sequence LIMIT 2
                """).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (found.Count == 1)
            {
                return (found[0], CiMatch.Linked);
            }

            ambiguous |= found.Count > 1;
        }

        if (!ambiguous && alert.Host is { Length: > 0 } name)
        {
            var pattern = Like(name);
            var named = await db.ConfigurationItems.AsNoTracking().Where(i => EF.Functions.ILike(i.Name, pattern) && i.Status != CiStatus.Retired && i.MergedIntoId == null)
                .Select(i => i.Id).Take(2).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (named.Count == 1)
            {
                return (named[0], CiMatch.Linked);
            }

            ambiguous = named.Count > 1;
        }

        return (null, ambiguous ? CiMatch.Ambiguous : CiMatch.None);
    }

    /// <summary>
    /// An open group the new alert joins (decision 10): its last alert within the grouping window,
    /// and on the same item, on an item within two relationship steps, or (alerts without an item)
    /// on the same host. The most recently active such group.
    /// </summary>
    private async Task<AlertGroup?> FindGroupAsync(Run run, MonitoringAlert alert, Guid? clientId, bool suppressed, CancellationToken cancellationToken)
    {
        var since = run.Now.AddMinutes(-run.WindowMinutes);
        if (alert.ConfigurationItemId is { } item)
        {
            var near = await NeighboursAsync(item, EventSettings.GroupingSteps, cancellationToken).ConfigureAwait(false);
            var nearIds = near.ToList();
            var groupIds = await db.MonitoringAlerts.AsNoTracking()
                .Where(a => a.GroupId != null && a.ConfigurationItemId != null && nearIds.Contains(a.ConfigurationItemId.Value) && a.LastSeenAt >= since)
                .Select(a => a.GroupId!.Value).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
            return await OpenGroupAsync(groupIds, since, clientId, suppressed, cancellationToken).ConfigureAwait(false);
        }

        if (alert.Host is { Length: > 0 } host)
        {
            var pattern = Like(host);
            var groupIds = await db.MonitoringAlerts.AsNoTracking()
                .Where(a => a.GroupId != null && a.ConfigurationItemId == null && a.Host != null && EF.Functions.ILike(a.Host, pattern) && a.LastSeenAt >= since)
                .Select(a => a.GroupId!.Value).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
            return await OpenGroupAsync(groupIds, since, clientId, suppressed, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    // Whose alert it is (task T1): the source's client, else the client of the item it is about.
    private async Task<Guid?> ClientOfAsync(Run run, MonitoringAlert alert, CancellationToken cancellationToken) =>
        run.Source.ClientId ?? (alert.ConfigurationItemId is { } item
            ? await db.ConfigurationItems.AsNoTracking().Where(i => i.Id == item).Select(i => i.ClientId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            : null);

    private async Task<AlertGroup?> OpenGroupAsync(List<Guid> ids, DateTimeOffset since, Guid? clientId, bool suppressed, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return null;
        }

        // Task N2: suppressed alerts group only with suppressed ones, and the others never with them.
        var groups = await db.AlertGroups.Where(g => ids.Contains(g.Id) && g.ClientId == clientId && g.State != AlertGroupState.Cleared && g.LastAlertAt >= since
                && (g.Outcome == AlertGroupOutcome.Suppressed) == suppressed)
            .OrderByDescending(g => g.LastAlertAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var group in groups)
        {
            // A group whose incident was closed takes no more alerts.
            if (group.TicketId is { } t && await db.Tickets.AnyAsync(x => x.Id == t && x.State == TicketState.Closed, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            return group;
        }

        return null;
    }

    /// <summary>Items within <paramref name="steps"/> relationships of <paramref name="item"/>, either way, and the item itself.</summary>
    internal async Task<HashSet<Guid>> NeighboursAsync(Guid item, int steps, CancellationToken cancellationToken)
    {
        var seen = new HashSet<Guid> { item };
        var frontier = new List<Guid> { item };
        for (var step = 0; step < steps && frontier.Count > 0; step++)
        {
            var edges = await db.CiRelationships.AsNoTracking()
                .Where(r => r.TargetCiId != null && (frontier.Contains(r.SourceId) || frontier.Contains(r.TargetCiId.Value)))
                .Select(r => new { r.SourceId, Target = r.TargetCiId!.Value }).Take(5000).ToListAsync(cancellationToken).ConfigureAwait(false);
            frontier = [];
            foreach (var e in edges)
            {
                foreach (var id in new[] { e.SourceId, e.Target })
                {
                    if (seen.Add(id))
                    {
                        frontier.Add(id);
                    }
                }
            }
        }

        return seen;
    }

    /// <summary>The group's root: the item whose fault reaches most of the group's other items (the first alert's on a tie).</summary>
    private async Task UpdateRootAsync(AlertGroup group, CancellationToken cancellationToken)
    {
        var items = await db.MonitoringAlerts.AsNoTracking().Where(a => a.GroupId == group.Id && a.ConfigurationItemId != null)
            .OrderBy(a => a.FirstSeenAt).ThenBy(a => a.Id).Select(a => a.ConfigurationItemId!.Value).ToListAsync(cancellationToken).ConfigureAwait(false);
        var distinct = items.Distinct().Take(20).ToList();
        if (distinct.Count <= 1)
        {
            group.RootConfigurationItemId = distinct.FirstOrDefault() is var only && only != Guid.Empty ? only : group.RootConfigurationItemId;
            return;
        }

        await CmdbRelationshipDefaults.EnsureAsync(db, cancellationToken).ConfigureAwait(false);
        Guid? best = null;
        var bestCount = -1;
        foreach (var candidate in distinct)
        {
            var impact = await CmdbGraph.ImpactAsync(db, [candidate], 3, cancellationToken).ConfigureAwait(false);
            var reached = impact.Items.Select(i => i.Id).ToHashSet();
            var count = distinct.Count(i => i != candidate && reached.Contains(i));
            if (count > bestCount)
            {
                best = candidate;
                bestCount = count;
            }
        }

        group.RootConfigurationItemId = best;
    }

    private async Task<AlertFacts> FactsAsync(Run run, MonitoringAlert alert, CancellationToken cancellationToken, bool always = false)
    {
        run.Zone ??= await new ReportBuilder(db).TimeZoneAsync(cancellationToken).ConfigureAwait(false);
        var local = TimeZoneInfo.ConvertTime(run.Now, run.Zone).DateTime;
        var classes = new HashSet<Guid>();
        var reached = new HashSet<Guid>();
        var needsGraph = always || run.Rules.Any(r => EventConditions.Read(r.Conditions).Any(c => c.Field is EventConditions.CiClass or EventConditions.BusinessService));
        if (alert.ConfigurationItemId is { } item && needsGraph)
        {
            reached.Add(item);
            var classId = await db.ConfigurationItems.AsNoTracking().Where(i => i.Id == item).Select(i => i.ClassId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            run.Classes ??= await CiClassIndex.LoadAsync(db, cancellationToken).ConfigureAwait(false);
            classes.UnionWith(run.Classes.Lineage(classId).Select(c => c.Id));
            if (always || run.Rules.Any(r => EventConditions.Read(r.Conditions).Any(c => c.Field == EventConditions.BusinessService)))
            {
                await CmdbRelationshipDefaults.EnsureAsync(db, cancellationToken).ConfigureAwait(false);
                var impact = await CmdbGraph.ImpactAsync(db, [item], EventSettings.ServiceDepth, cancellationToken).ConfigureAwait(false);
                reached.UnionWith(impact.Items.Select(i => i.Id));
            }
        }

        return new AlertFacts(run.Source.Id, alert.Severity, LabelsOf(alert), classes, reached, local, alert.Summary, alert.Host);
    }

    /// <summary>The labels of an alert.</summary>
    internal static Dictionary<string, string> LabelsOf(MonitoringAlert alert)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(alert.Labels) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task LinkItemAsync(Ticket ticket, Guid? item, CancellationToken cancellationToken)
    {
        if (item is not { } id || db.TicketConfigurationItems.Local.Any(l => l.TicketId == ticket.Id && l.ConfigurationItemId == id)
            || await db.TicketConfigurationItems.AnyAsync(l => l.TicketId == ticket.Id && l.ConfigurationItemId == id, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        db.TicketConfigurationItems.Add(new TicketConfigurationItem { TenantId = ticket.TenantId, TicketId = ticket.Id, ConfigurationItemId = id, AddedAt = ticket.UpdatedAt });
    }

    private static void Refresh(MonitoringAlert alert, IncomingAlert incoming)
    {
        alert.Summary = Cut(incoming.Summary, MonitoringAlert.SummaryMaxLength) ?? "alert";
        alert.Description = Cut(incoming.Description, MonitoringAlert.DescriptionMaxLength);
        alert.Severity = IncomingAlert.SeverityOf(incoming.Impact, incoming.Urgency);
        alert.SeverityText = Cut(incoming.SeverityText, 100);
        alert.Host = Cut(incoming.Host, MonitoringAlert.HostMaxLength);
        alert.IpAddress = Cut(incoming.IpAddress, MonitoringAlert.HostMaxLength);
        alert.ResourceId = Cut(incoming.ResourceId, MonitoringAlert.HostMaxLength);
        alert.Labels = JsonSerializer.Serialize(incoming.Labels ?? new Dictionary<string, string>());
        alert.Impact = Math.Clamp(incoming.Impact, 1, 3);
        alert.Urgency = Math.Clamp(incoming.Urgency, 1, 3);
    }

    /// <summary>A case-insensitive exact match for ILIKE.</summary>
    private static string Like(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];

    private static string Where(MonitoringAlert alert) => alert.Host is { Length: > 0 } host ? $" ({host})" : string.Empty;

    private void Note(MonitoringSource source, Ticket ticket, string text, string language, DateTimeOffset now) =>
        db.TicketComments.Add(new TicketComment
        {
            TenantId = source.TenantId, TicketId = ticket.Id, Visibility = CommentVisibility.Internal, Body = IncidentIntake.Clean(text, TicketComment.BodyMaxLength), Language = language,
            AuthorId = source.SystemUserId, ByStaff = true, CreatedAt = now,
        });
}
