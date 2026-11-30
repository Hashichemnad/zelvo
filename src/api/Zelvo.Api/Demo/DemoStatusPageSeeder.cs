using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Settings;
using Zelvo.Api.StatusPage;
using Zelvo.Data;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task N3: each sample organisation's public status page. Its business services as components
/// with public names in English and Arabic, the outage of H1 (the e-services portal for the
/// government entity, email for the company) as an earlier status incident that was resolved, and a
/// planned maintenance next week. The major incident still open makes Zelvo suggest a status for a
/// person to publish. Fictional.
/// </summary>
internal sealed class DemoStatusPageSeeder : IDemoSeeder
{
    private static readonly Dictionary<string, string> ArabicNames = new(StringComparer.Ordinal)
    {
        ["E-services portal"] = "بوابة الخدمات الإلكترونية",
        ["Building permits"] = "رخص البناء",
        ["Staff email"] = "البريد الإلكتروني للموظفين",
        ["Email"] = "البريد الإلكتروني",
        ["Customer billing"] = "فواتير المتعاملين",
        ["Remote access (VPN)"] = "الوصول عن بُعد (VPN)",
    };

    public string Key => "n3-status-page";

    // After the CMDB (g1), the problems (h1) and the maintenance windows (n2).
    public int Order => 314;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var g = context.Organisation.Kind == DemoOrganisationKind.Government;
        var leadEmail = context.Organisation.User("lead") is { } l ? context.Organisation.UsernameOf(l) : null;
        var lead = leadEmail is null ? null : await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == leadEmail, cancellationToken).ConfigureAwait(false);
        var services = await db.ConfigurationItems.AsNoTracking()
            .Join(db.CiClasses.AsNoTracking().Where(c => c.Family == CiFamily.BusinessService), i => i.ClassId, c => c.Id, (i, c) => i)
            .Where(i => i.Status != CiStatus.Retired).OrderBy(i => i.Sequence).Take(6).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (lead is null || services.Count == 0)
        {
            return;
        }

        var settings = new TenantSettingsStore(db);
        await settings.SetAsync(StatusPageSettings.Page, new StatusPageSettingsValue(true, false, null), cancellationToken).ConfigureAwait(false);
        var order = 0;
        foreach (var service in services)
        {
            db.StatusComponents.Add(new StatusComponent
            {
                ConfigurationItemId = service.Id,
                Name = new LocalizedText(service.Name, ArabicNames.GetValueOrDefault(service.Name)),
                Description = service.Description,
                Group = g ? new LocalizedText("Digital services", "الخدمات الرقمية") : new LocalizedText("Company services", "خدمات الشركة"),
                SortOrder = order++,
            });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var major = await db.Tickets.AsNoTracking().Where(t => t.Type == TicketType.Incident && t.Incident!.IsMajor).OrderBy(t => t.Sequence).FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        var touched = major is null ? [] : await StatusPageCore.ComponentsOfTicketAsync(db, major.Id, cancellationToken).ConfigureAwait(false);
        var components = await db.StatusComponents.AsNoTracking().OrderBy(c => c.SortOrder).Select(c => c.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var outageComponents = touched.Count > 0 ? touched : [components[0]];

        // The earlier outage, resolved three days ago.
        var started = now.AddDays(-3).AddHours(-5);
        var outage = new StatusIncident
        {
            Kind = StatusIncidentKind.Incident,
            Title = g ? new LocalizedText("E-services portal unavailable", "تعذّر الوصول إلى بوابة الخدمات الإلكترونية")
                : new LocalizedText("Email delivery delayed", "تأخر وصول البريد الإلكتروني"),
            State = StatusIncidentState.Resolved,
            Impact = ComponentStatus.MajorOutage,
            ComponentIds = StatusPageCore.Json(outageComponents),
            TicketId = major?.Id,
            StartedAt = started,
            ResolvedAt = started.AddHours(3),
            CreatedById = lead.Id,
        };
        db.StatusIncidents.Add(outage);
        db.StatusIncidentUpdates.AddRange(
            Update(outage, StatusIncidentState.Investigating, started,
                g ? new LocalizedText("We are aware that the e-services portal is unavailable and are working to restore it.", "نعلم بتعذّر الوصول إلى بوابة الخدمات الإلكترونية، ونعمل على استعادتها في أقرب وقت.")
                  : new LocalizedText("We are aware of delayed email and are working with our provider to restore normal delivery.", "نعلم بتأخر وصول البريد الإلكتروني، ونعمل مع مزوّد الخدمة على إعادته إلى وضعه الطبيعي.")),
            Update(outage, StatusIncidentState.Identified, started.AddHours(1),
                new LocalizedText("The cause is known and a fix is being applied.", "تم تحديد السبب، وجارٍ تطبيق الإصلاح.")),
            Update(outage, StatusIncidentState.Resolved, started.AddHours(3),
                new LocalizedText("The service works normally again. Thank you for your patience.", "عادت الخدمة إلى العمل بشكل طبيعي. نشكركم على صبركم.")));

        // Planned maintenance next week, on the last component.
        var start = new DateTimeOffset(now.UtcDateTime.Date.AddDays(7).AddHours(18), TimeSpan.Zero);
        var maintenance = new StatusIncident
        {
            Kind = StatusIncidentKind.Maintenance,
            Title = new LocalizedText("Planned maintenance of the hosting platform", "صيانة مجدولة لمنصة الاستضافة"),
            State = StatusIncidentState.Scheduled,
            Impact = ComponentStatus.Maintenance,
            ComponentIds = StatusPageCore.Json([components[^1]]),
            ScheduledStart = start,
            ScheduledEnd = start.AddHours(3),
            StartedAt = start,
            CreatedById = lead.Id,
        };
        db.StatusIncidents.Add(maintenance);
        db.StatusIncidentUpdates.Add(Update(maintenance, StatusIncidentState.Scheduled, now,
            new LocalizedText("The service may be unavailable for short periods during the maintenance.", "قد تتعذّر الخدمة لفترات قصيرة أثناء أعمال الصيانة.")));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // The major incident still open: Zelvo suggests a status for a person to publish.
        await StatusPageCore.RefreshAsync(db, settings, now, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static StatusIncidentUpdate Update(StatusIncident notice, StatusIncidentState state, DateTimeOffset at, LocalizedText body) =>
        new() { StatusIncidentId = notice.Id, State = state, Body = body, PostedAt = at };
}
