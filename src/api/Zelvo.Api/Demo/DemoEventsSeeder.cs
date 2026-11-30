using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Events;
using Zelvo.Api.Settings;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;
using Zelvo.Search;
using Zelvo.Tickets;
using Zelvo.Tickets.Sla;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task N1: event management in each sample organisation. Next to E7's Prometheus source an email
/// source (parsing rules per sender) and the events API; rules that ignore warnings and raise
/// incidents for the email alerts; and alerts on the sample servers sent through the event engine
/// itself: a critical Prometheus alert on the database server and an email alert on the database
/// that runs on it, grouped together (the CMDB relationship) under one incident, and a warning on
/// a host the CMDB does not know, which the first rule ignores. Fictional.
/// </summary>
internal sealed class DemoEventsSeeder : IDemoSeeder
{
    public string Key => "n1-events";

    // After the connectors (e7) and the CMDB (g1).
    public int Order => 310;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var government = context.Organisation.Kind == DemoOrganisationKind.Government;
        var prometheus = await db.MonitoringSources.FirstOrDefaultAsync(s => s.Name == "Prometheus", cancellationToken).ConfigureAwait(false);
        if (prometheus is null)
        {
            return;
        }

        var emailAccount = await SystemAccounts.CreateAsync(db, "monitoring", "Monitoring email", cancellationToken).ConfigureAwait(false);
        var mapping = new AlertMapping
        {
            EmailRules =
            [
                new EmailAlertRule
                {
                    Sender = "@monitoring.example", SubjectPattern = @"^\[(?<severity>\w+)\] (?<summary>.+) on (?<host>[\w.-]+)$", ClearPattern = @"\b(RECOVERED|OK)\b",
                },
            ],
            Severities = new Dictionary<string, AlertLevel>(StringComparer.OrdinalIgnoreCase) { ["critical"] = new(1, 1), ["major"] = new(1, 2), ["warning"] = new(2, 2) },
        };
        var email = new MonitoringSource
        {
            Name = "Monitoring email", Format = AlertFormat.Email, Mapping = mapping.Write(), SystemUserId = emailAccount.Id,
            TokenHash = AlertIntake.Hash(Guid.NewGuid().ToString("N")),
        };
        var apiAccount = await SystemAccounts.CreateAsync(db, "monitoring", "Events API", cancellationToken).ConfigureAwait(false);
        db.MonitoringSources.AddRange(email, new MonitoringSource
        {
            Name = "Events API", Format = AlertFormat.Api, SystemUserId = apiAccount.Id, TokenHash = AlertIntake.Hash(Guid.NewGuid().ToString("N")),
        });

        var group = await db.SupportGroups.AsNoTracking().OrderBy(g => g.CreatedAt).Select(g => (Guid?)g.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        // Sample incidents are classified: the Prometheus rule of e7 gets a category and location like the other samples.
        var like = await db.Tickets.AsNoTracking().Where(t => t.CategoryId != null && t.LocationId != null).OrderBy(t => t.Sequence)
            .Select(t => new { t.CategoryId, t.LocationId }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        foreach (var existing in await db.EventRules.ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            existing.CategoryId ??= like?.CategoryId;
            existing.LocationId ??= like?.LocationId;
        }

        db.EventRules.AddRange(
            new EventRule
            {
                Name = new LocalizedText("Ignore warnings", "تجاهل التحذيرات"), Position = 0, Action = EventRuleAction.Ignore,
                Conditions = """[{"field":"severity","op":"lte","value":"Medium"}]""",
            },
            new EventRule
            {
                Name = new LocalizedText("Alerts by email", "التنبيهات عبر البريد الإلكتروني"), Position = 2, Action = EventRuleAction.CreateIncident, GroupId = group, CloseOnClear = true,
                CategoryId = like?.CategoryId, LocationId = like?.LocationId,
                Conditions = $$"""[{"field":"source","op":"in","value":["{{email.Id}}"]}]""",
                Recipients = """["groupLeads"]""",
            });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var audit = context.Get<IAuditLog>();
        var engine = new EventEngine(db, new IncidentIntake(db, context.Get<ISearchIndexer>(), new SlaTracker(db, audit)), audit, TimeProvider.System, new TenantSettingsStore(db));
        var (server, database, web) = government ? ("srv-db-01", "permits-db", "lab-kiosk-07") : ("vm-billing-01", "billing-db", "vm-mailgw-01");
        await engine.ProcessAsync(prometheus,
        [
            new IncomingAlert("demo-io-latency", false, $"Disk I/O latency high on {server}", "Average write latency above 200 ms for 10 minutes.", "critical", 1, 1, server,
                Labels: new Dictionary<string, string>(StringComparer.Ordinal) { ["alertname"] = "DiskLatencyHigh", ["severity"] = "critical", ["instance"] = $"{server}:9100" }),
        ], cancellationToken).ConfigureAwait(false);
        var parsed = AlertNormaliser.ReadEmail(mapping, "alerts@monitoring.example", $"[major] Database connection errors on {database}", "Connection pool exhausted; 37 refused connections in 5 minutes.");
        if (parsed is not null)
        {
            await engine.ProcessAsync(email, [parsed], cancellationToken).ConfigureAwait(false);
        }

        await engine.ProcessAsync(prometheus,
        [
            new IncomingAlert("demo-memory", false, $"Memory usage above 80 % on {web}", null, "warning", 2, 2, web,
                Labels: new Dictionary<string, string>(StringComparer.Ordinal) { ["alertname"] = "MemoryHigh", ["severity"] = "warning", ["instance"] = $"{web}:9100" }),
        ], cancellationToken).ConfigureAwait(false);
    }
}
