using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Events;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Changes;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;
using Zelvo.Search;
using Zelvo.Tickets;
using Zelvo.Tickets.Sla;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task N2: maintenance windows in each sample organisation. A standard change scheduled now on a
/// web server (the government entity) or the floor switch (the company), whose Prometheus alert is
/// kept as suppressed while the change's window lasts, and a manual window next week on a
/// business service. Fictional.
/// </summary>
internal sealed class DemoMaintenanceSeeder : IDemoSeeder
{
    public string Key => "n2-maintenance";

    // After the changes (h3) and the events (n1).
    public int Order => 312;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var g = context.Organisation.Kind == DemoOrganisationKind.Government;
        var prometheus = await db.MonitoringSources.FirstOrDefaultAsync(s => s.Name == "Prometheus", cancellationToken).ConfigureAwait(false);
        var leadEmail = context.Organisation.User("lead") is { } l ? context.Organisation.UsernameOf(l) : null;
        var lead = leadEmail is null ? null : await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == leadEmail, cancellationToken).ConfigureAwait(false);
        var host = g ? "srv-web-01" : "sw-hq-12";
        var item = await db.ConfigurationItems.AsNoTracking().FirstOrDefaultAsync(i => i.Name == host, cancellationToken).ConfigureAwait(false);
        if (prometheus is null || lead is null || item is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var prefixes = await TicketSettingKeys.ReadAsync<IReadOnlyDictionary<TicketType, string>>(db, TicketSettingKeys.NumberPrefixes,
            TicketNumbers.DefaultPrefixes, TicketNumbers.AreValid, cancellationToken).ConfigureAwait(false);
        var groupId = await db.SupportGroups.AsNoTracking().OrderBy(x => x.CreatedAt).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            var sequence = await TicketNumbers.NextAsync(db, context.Tenant.Id, TicketType.Change, cancellationToken).ConfigureAwait(false);
            var ticket = new Ticket
            {
                Type = TicketType.Change, Number = TicketNumbers.Format(TicketNumbers.PrefixOf(prefixes, TicketType.Change), sequence), Sequence = sequence,
                Title = g ? "تحديث أمني لخادم الويب srv-web-01" : "Firmware update of the floor 12 switch",
                Description = g ? "تثبيت تحديثات النظام الأمنية الشهرية وإعادة تشغيل الخادم." : "Install the vendor's firmware update and restart the switch.",
                Channel = TicketChannel.Portal, RequesterId = lead.Id, CreatedById = lead.Id, GroupId = groupId, CreatedAt = now.AddDays(-2), UpdatedAt = now.AddDays(-2),
            };
            ticket.Change = new ChangeRecord
            {
                TicketId = ticket.Id, Kind = ChangeKind.Standard, Phase = ChangePhase.Scheduled, RiskLevel = ChangeRiskLevel.Low,
                PlannedStart = now.AddMinutes(-15), PlannedEnd = now.AddHours(2), SubmittedAt = now.AddDays(-2), ApprovedAt = now.AddDays(-2),
                ImplementationPlan = g ? "تثبيت التحديثات ثم إعادة التشغيل." : "Upload the firmware, then restart.",
                BackoutPlan = g ? "استعادة اللقطة السابقة للخادم." : "Boot the previous firmware image.",
            };
            TicketWorkflow.Assign(ticket, lead.Id, now.AddDays(-2));
            db.Tickets.Add(ticket);
            db.TicketConfigurationItems.Add(new TicketConfigurationItem { TicketId = ticket.Id, ConfigurationItemId = item.Id, AddedById = lead.Id });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            context.Get<ISearchIndexer>().Upsert(ChangeSearch.Document(ticket, await ChangeSearch.StaffRolesAsync(db, cancellationToken).ConfigureAwait(false)));
        }

        // Next week: a manual window on the organisation's main business service.
        var service = await db.ConfigurationItems.AsNoTracking()
            .Join(db.CiClasses.AsNoTracking().Where(c => c.Family == CiFamily.BusinessService), i => i.ClassId, c => c.Id, (i, c) => i)
            .OrderBy(i => i.Sequence).Select(i => (Guid?)i.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (service is { } serviceId)
        {
            db.MaintenanceWindows.Add(new MaintenanceWindow
            {
                Title = new LocalizedText("Supplier maintenance of the hosting platform", "صيانة المورّد لمنصة الاستضافة"),
                Reason = g ? "صيانة مجدولة من المورّد خارج ساعات العمل." : "The supplier's scheduled maintenance outside working hours.",
                StartsAt = now.Date.AddDays(7).AddHours(20), EndsAt = now.Date.AddDays(7).AddHours(23), ConfigurationItemIds = $"[\"{serviceId}\"]", CreatedById = lead.Id,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        // Prometheus reports the server during the change: kept as suppressed.
        var audit = context.Get<IAuditLog>();
        var engine = new EventEngine(db, new IncidentIntake(db, context.Get<ISearchIndexer>(), new SlaTracker(db, audit)), audit, TimeProvider.System, new TenantSettingsStore(db));
        await engine.ProcessAsync(prometheus,
        [
            new IncomingAlert("demo-maintenance-down", false, $"{host} is not responding", "The target did not answer three scrapes in a row.", "critical", 1, 1, host,
                Labels: new Dictionary<string, string>(StringComparer.Ordinal) { ["alertname"] = "TargetDown", ["severity"] = "critical", ["instance"] = $"{host}:9100" }),
        ], cancellationToken).ConfigureAwait(false);
    }
}
