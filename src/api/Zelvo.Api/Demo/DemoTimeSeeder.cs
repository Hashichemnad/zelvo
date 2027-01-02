using Microsoft.EntityFrameworkCore;
using Zelvo.Data;
using Zelvo.Data.Clients;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.Reports;
using Zelvo.Data.Tickets;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task T3: three months of time on the sample clients' tickets, a contract for each (the clinic's
/// just covers its hours, the logistics company's runs over), and the clinic's report sent monthly
/// to its administrator and the provider's. Deterministic.
/// </summary>
internal sealed class DemoTimeSeeder : IDemoSeeder
{
    public string Key => "t3-time";

    public int Order => 610;

    public bool For(DemoOrganisation organisation) => organisation.Kind == DemoOrganisationKind.ServiceProvider;

    private static readonly (string En, string Ar)[] Notes =
    [
        ("Checked the logs and restarted the service", "مراجعة السجلات وإعادة تشغيل الخدمة"), ("Call with the requester", "اتصال مع مقدم البلاغ"),
        ("Replaced the cable and tested", "استبدال الكابل والتحقق من عمله"), ("Updated the settings", "تحديث الإعدادات"),
    ];

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var zone = await new ReportBuilder(db).TimeZoneAsync(cancellationToken).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        var clients = await db.Clients.OrderBy(c => c.Key).ToListAsync(cancellationToken).ConfigureAwait(false);
        var tickets = await db.Tickets.AsNoTracking().Where(t => t.ClientId != null && t.AssigneeId != null).OrderBy(t => t.CreatedAt).ThenBy(t => t.Number)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var random = new Random(4021);
        foreach (var ticket in tickets)
        {
            var start = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ticket.CreatedAt, zone).DateTime);
            var arabic = clients.Single(c => c.Id == ticket.ClientId).Key == "palm-clinic";
            for (var i = 1 + random.Next(2); i > 0; i--)
            {
                var date = start.AddDays(random.Next(2));
                var type = random.Next(10) switch { < 5 => "remote-support", < 7 => "on-site", 7 => "installation", 8 => "travel", _ => "internal" };
                var (en, ar) = Notes[random.Next(Notes.Length)];
                db.TimeEntries.Add(new TimeEntry
                {
                    TicketId = ticket.Id, PersonId = ticket.AssigneeId!.Value, Date = date > today ? today : date, Minutes = 15 * (1 + random.Next(8)),
                    WorkType = type, Billable = type is not ("travel" or "internal"), Note = arabic ? ar : en,
                });
            }
        }

        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-3);
        foreach (var client in clients)
        {
            db.ClientContracts.Add(new ClientContract
            {
                ClientId = client.Id, FromMonth = from, HoursPerMonth = client.Key == "palm-clinic" ? 30 : 10,
                OverageNote = new LocalizedText("Further hours are agreed with the account manager.", "تُعتمد الساعات الإضافية بالاتفاق مع مدير الحساب."),
            });
        }

        var clinic = clients.Single(c => c.Key == "palm-clinic");
        var administrators = await db.Users.Where(u => u.Status == UserStatus.Active && u.Roles.Any(r => r.Role!.Key == BuiltInRoles.TenantAdmin || r.Role.Key == BuiltInRoles.ClientAdmin)
            && (u.ClientId == null || u.ClientId == clinic.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (administrators.FirstOrDefault(a => a.ClientId is null) is { } owner)
        {
            var schedule = new ReportSchedule
            {
                Name = "Palm Clinic: monthly service report", Report = nameof(ReportKind.Billing), ClientId = clinic.Id, OwnerId = owner.Id,
                Filters = (ScheduleFilters.None with { Client = clinic.Id }).ToJson(), Frequency = ReportFrequency.Monthly, DayOfMonth = 1, TimeOfDay = 8 * 60, Active = true,
                NextRunAt = ReportScheduleTimes.NextRun(ReportFrequency.Monthly, null, 1, 8 * 60, zone, DateTimeOffset.UtcNow),
            };
            schedule.Recipients.AddRange(administrators.Select(a => new ReportScheduleRecipient { ScheduleId = schedule.Id, UserId = a.Id }));
            db.ReportSchedules.Add(schedule);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
