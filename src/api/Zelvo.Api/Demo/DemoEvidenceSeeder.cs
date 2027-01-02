using Microsoft.EntityFrameworkCore;
using Zelvo.Data;
using Zelvo.Data.Identity;
using Zelvo.Data.Reports;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task Q2: the ISO/IEC 20000-1 evidence pack of each organisation, sent every quarter to its
/// executive. The evidence itself is the records the earlier seeders made.
/// </summary>
internal sealed class DemoEvidenceSeeder : IDemoSeeder
{
    public string Key => "q2-evidence";

    public int Order => 620;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var zone = await new ReportBuilder(db).TimeZoneAsync(cancellationToken).ConfigureAwait(false);
        var people = await db.Users.Where(u => u.Status == UserStatus.Active && u.ClientId == null).Select(u => new { u.Id, Roles = u.Roles.Select(r => r.Role!.Key).ToList() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var owner = people.FirstOrDefault(p => p.Roles.Contains(BuiltInRoles.TenantAdmin));
        var executive = people.FirstOrDefault(p => p.Roles.Contains(BuiltInRoles.ExecutiveAuditor)) ?? owner;
        if (owner is null)
        {
            return;
        }

        // The sample services were seeded without a review: the team lead wrote them, the administrator approved them (four-eyes).
        if (people.FirstOrDefault(p => p.Roles.Contains(BuiltInRoles.TeamLead)) is { } lead)
        {
            await db.CatalogServiceVersions.Where(v => v.PublishedAt != null && v.ReviewedById == null).ExecuteUpdateAsync(u => u
                .SetProperty(v => v.CreatedById, lead.Id).SetProperty(v => v.LastEditedById, lead.Id).SetProperty(v => v.SubmittedById, lead.Id)
                .SetProperty(v => v.SubmittedAt, v => v.PublishedAt).SetProperty(v => v.ReviewedById, owner.Id), cancellationToken).ConfigureAwait(false);
        }

        var schedule = new ReportSchedule
        {
            Name = "ISO/IEC 20000 evidence pack", Report = nameof(ReportKind.Evidence), OwnerId = owner.Id, Filters = ScheduleFilters.None.ToJson(),
            Frequency = ReportFrequency.Quarterly, DayOfMonth = 5, TimeOfDay = 8 * 60, Active = true,
            NextRunAt = ReportScheduleTimes.NextRun(ReportFrequency.Quarterly, null, 5, 8 * 60, zone, DateTimeOffset.UtcNow),
        };
        schedule.Recipients.Add(new ReportScheduleRecipient { ScheduleId = schedule.Id, UserId = executive!.Id });
        db.ReportSchedules.Add(schedule);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
