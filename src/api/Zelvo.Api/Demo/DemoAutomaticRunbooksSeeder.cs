using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Events;
using Zelvo.Api.Incidents;
using Zelvo.Api.Runbooks;
using Zelvo.Api.Settings;
using Zelvo.Connectors;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Search;
using Zelvo.Data;
using Zelvo.Notifications;
using Zelvo.Search;
using Zelvo.Tickets.Sla;
using Zelvo.Tickets;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task R2 (module 29): an event rule that runs "Clear temporary files" when a Prometheus disk
/// alert comes in, with the alert it cleared without an incident; and a high-risk restart the
/// sample agent asked for, waiting for a colleague and a change manager with its dry run.
/// </summary>
internal sealed class DemoAutomaticRunbooksSeeder : IDemoSeeder
{
    public string Key => "r2-automatic-runbooks";

    // After the events (n1) and the runbooks (r1).
    public int Order => 345;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var runbooks = await db.Runbooks.ToListAsync(cancellationToken).ConfigureAwait(false);
        var versions = await db.RunbookVersions.Where(v => v.State == RunbookVersionState.Approved).ToListAsync(cancellationToken).ConfigureAwait(false);
        (Runbook Runbook, RunbookVersion Version)? Of(string key) =>
            runbooks.SingleOrDefault(r => r.Key == key) is { } r && versions.SingleOrDefault(v => v.Id == r.CurrentVersionId) is { } v ? (r, v) : null;
        var prometheus = await db.MonitoringSources.FirstOrDefaultAsync(s => s.Name == "Prometheus", cancellationToken).ConfigureAwait(false);
        if (Of("clear-temporary-files") is not { } clear || Of("restart-web-service") is not { } restart || prometheus is null
            || await db.EventRules.AnyAsync(r => r.Action == EventRuleAction.RunRunbook, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        // Before the rule that raises incidents for Prometheus.
        foreach (var rule in await db.EventRules.Where(r => r.Position >= 1).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            rule.Position++;
        }

        var first = new EventRule
        {
            Name = new LocalizedText("Clear full disks first", "إفراغ الأقراص الممتلئة أولاً"), Position = 1, Action = EventRuleAction.RunRunbook, RunbookId = clear.Runbook.Id, Priority = 2, CloseOnClear = true,
            Conditions = """[{"field":"label.alertname","op":"eq","value":"DiskAlmostFull"}]""",
        };
        db.EventRules.Add(first);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Servers near no other sample alert: a neighbour's would be grouped with it.
        var server = context.Organisation.Kind == DemoOrganisationKind.Government ? "vm-mail-01" : "vm-files-01";
        var audit = context.Get<IAuditLog>();
        var engine = new EventEngine(db, new IncidentIntake(db, context.Get<ISearchIndexer>(), new SlaTracker(db, audit)), audit, TimeProvider.System, new TenantSettingsStore(db));
        IncomingAlert Disk(bool cleared) => new("demo-disk-full", cleared, $"Disk almost full on {server}", "Less than 10 % of the disk is free.", "critical", 1, 2, server,
            Labels: new Dictionary<string, string>(StringComparer.Ordinal) { ["alertname"] = "DiskAlmostFull", ["severity"] = "critical", ["instance"] = $"{server}:9100" });
        await engine.ProcessAsync(prometheus, [Disk(false)], cancellationToken).ConfigureAwait(false);
        // It already ran: the alert is over and nobody had to do anything.
        await db.RunbookSignals.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await engine.ProcessAsync(prometheus, [Disk(true)], cancellationToken).ConfigureAwait(false);
        var group = await db.AlertGroups.AsNoTracking().FirstAsync(g => g.RuleId == first.Id, cancellationToken).ConfigureAwait(false);
        DemoRunbooksSeeder.AddRun(db, clear, dry: false, null, now.AddMinutes(-50), null, group.Id, group.RootConfigurationItemId, server, RunbookTrigger.EventRule, first.Id);

        // The restart the agent asked for on the incident of the sample alert.
        var users = await db.Users.ToListAsync(cancellationToken).ConfigureAwait(false);
        var agent = context.Organisation.User("agent") is { } demo ? users.SingleOrDefault(u => u.Email == context.Organisation.UsernameOf(demo)) : null;
        var alerts = await db.AlertGroups.AsNoTracking().Where(g => g.TicketId != null && g.RootConfigurationItemId != null).OrderBy(g => g.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (agent is not null && alerts is not null)
        {
            var item = await db.ConfigurationItems.SingleAsync(i => i.Id == alerts.RootConfigurationItemId, cancellationToken).ConfigureAwait(false);
            var ticket = await db.Tickets.SingleAsync(t => t.Id == alerts.TicketId, cancellationToken).ConfigureAwait(false);
            var asked = now.AddMinutes(-15);
            var preview = DemoRunbooksSeeder.AddRun(db, restart, dry: true, agent, asked, ticket.Id, null, item.Id, item.Name);
            var run = new RunbookRun
            {
                RunbookId = restart.Runbook.Id, VersionId = restart.Version.Id, Number = $"{restart.Runbook.Number}/{++restart.Runbook.LastRunNumber}", Trigger = RunbookTrigger.Manual,
                Status = RunbookRunStatus.WaitingApproval, TicketId = ticket.Id, ConfigurationItemId = item.Id, ContentHash = restart.Version.ContentHash, RequestedById = agent.Id,
                Input = preview.Input, PreviewRunId = preview.Id, CreatedAt = asked,
                // Samples stay to be looked at; real approvals expire after a day.
                NextAttemptAt = now.AddDays(90),
            };
            db.RunbookRuns.Add(run);
            var position = 0;
            db.RunbookRunSteps.AddRange(RunbookDocuments.ReadSteps(restart.Version.Steps).Select(s => new RunbookRunStep { RunId = run.Id, Phase = RunbookPhase.Forward, Position = position++, StepKey = s.Key }));
            await RunbookApprovals.AddAsync(db, context.Get<ITenantContext>(), new PendingNotifications(), new RunbookStart(restart.Runbook, restart.Version, new RunbookTarget(ticket, null, item), null, RunbookTrigger.Manual, agent), run, asked, cancellationToken)
                .ConfigureAwait(false);
            foreach (var approval in db.McpActions.Local.Where(a => a.RunbookRunId == run.Id))
            {
                db.Entry(approval).Property(a => a.ExpiresAt).CurrentValue = now.AddDays(90);
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
