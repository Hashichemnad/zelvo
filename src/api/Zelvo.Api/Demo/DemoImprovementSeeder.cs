using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Improvement;
using Zelvo.Data;
using Zelvo.Data.Changes;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;
using Zelvo.Search;
using Zelvo.Tickets;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task P2: continual improvement in each sample organisation. Two customer voice themes over the
/// complaints and suggestions of c6-customer-voice (waiting times at the service centre; online
/// payments and digital services), named as the AI would name them (the demo has AI off, so they
/// are sample data without an AI call); the register with an item made from the first theme that
/// a successful change delivered (its suggestions implemented and their submitter told), an item in
/// progress from the second theme, and a proposed item entered by hand. Fictional.
/// </summary>
internal sealed class DemoImprovementSeeder : IDemoSeeder
{
    public string Key => "p2-improvement";

    // After the customer voice records (c6) and the changes (h3).
    public int Order => 320;

    private static readonly string[] WaitingTitles =
    [
        "Long waiting time at the service centre", "طول فترة الانتظار في مركز الخدمة",
        "Add evening hours at the service centre", "إضافة فترة عمل مسائية في مركز الخدمة",
    ];

    private static readonly string[] DigitalTitles =
    [
        "The online payment failed twice", "فشل الدفع الإلكتروني مرتين",
        "Offer the service in the mobile app", "توفير الخدمة عبر التطبيق الذكي",
        "Send reminders before documents expire", "إرسال تذكير قبل انتهاء صلاحية المستندات",
    ];

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var g = context.Organisation.Kind == DemoOrganisationKind.Government;
        var leadEmail = context.Organisation.User("lead") is { } l ? context.Organisation.UsernameOf(l) : null;
        var lead = leadEmail is null ? null : await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == leadEmail, cancellationToken).ConfigureAwait(false);
        if (lead is null)
        {
            return;
        }

        var groupId = await db.SupportGroupMembers.AsNoTracking().Where(m => m.UserId == lead.Id).Select(m => (Guid?)m.GroupId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var records = await db.Tickets.AsNoTracking().Where(t => t.Type == TicketType.Complaint || t.Type == TicketType.Suggestion)
            .Select(t => new { t.Id, t.Type, t.Title, t.CreatedAt }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var waiting = records.Where(r => WaitingTitles.Contains(r.Title)).ToList();
        var digital = records.Where(r => DigitalTitles.Contains(r.Title)).ToList();
        if (waiting.Count == 0 || digital.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var settings = context.Get<Settings.TenantSettingsStore>();
        var audit = context.Get<Data.Auditing.IAuditLog>();
        var indexer = context.Get<ISearchIndexer>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        VoiceTheme Theme(LocalizedText title, LocalizedText description, int confidence, IEnumerable<(Guid Id, DateTimeOffset At)> members)
        {
            var list = members.ToList();
            var theme = new VoiceTheme
            {
                Title = title,
                Description = description,
                Confidence = confidence,
                RecordCount = list.Count,
                WindowStart = list.Min(m => m.At),
                WindowEnd = list.Max(m => m.At),
                CreatedAt = now.AddDays(-6),
                UpdatedAt = now.AddDays(-6),
            };
            db.VoiceThemes.Add(theme);
            foreach (var (id, _) in list)
            {
                db.VoiceThemeRecords.Add(new VoiceThemeRecord { ThemeId = theme.Id, TicketId = id, AddedAt = now.AddDays(-6) });
            }

            return theme;
        }

        var waitingTheme = Theme(
            new LocalizedText("Waiting times at the service centre", "أوقات الانتظار في مركز الخدمة"),
            new LocalizedText("Customers wait too long at the service centre and ask for opening hours after the working day.",
                "يشكو المتعاملون من طول الانتظار في مركز الخدمة ويطلبون ساعات عمل بعد انتهاء الدوام."),
            84, waiting.Select(r => (r.Id, r.CreatedAt)));
        var digitalTheme = Theme(
            new LocalizedText("Online payments and digital services", "الدفع الإلكتروني والخدمات الرقمية"),
            new LocalizedText("Customers report failed online payments and ask for the services in the mobile app with reminders.",
                "يبلغ المتعاملون عن تعثر الدفع الإلكتروني ويطلبون توفير الخدمات في التطبيق الذكي مع التذكيرات."),
            77, digital.Select(r => (r.Id, r.CreatedAt)));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var prefix = (await settings.GetAsync(ImprovementSettings.Register, cancellationToken).ConfigureAwait(false)).NumberPrefix;
        async Task<ImprovementItem> ItemAsync(LocalizedText title, LocalizedText description, ImprovementSource source, Guid? themeId, ImprovementStatus status,
            DateOnly? target, LocalizedText expected, IEnumerable<Guid> links, int daysAgo)
        {
            var sequence = (await db.Database.SqlQuery<long>($"""
                INSERT INTO improvement_number_sequences (tenant_id, last_value) VALUES ({context.Tenant.Id}, 1)
                ON CONFLICT (tenant_id) DO UPDATE SET last_value = improvement_number_sequences.last_value + 1
                RETURNING last_value AS "Value"
                """).ToListAsync(cancellationToken).ConfigureAwait(false)).Single();
            var item = new ImprovementItem
            {
                Number = TicketNumbers.Format(prefix, sequence),
                Sequence = sequence,
                Title = title,
                Description = description,
                Source = source,
                ThemeId = themeId,
                OwnerId = lead.Id,
                OwnerGroupId = groupId,
                TargetDate = target,
                Status = status,
                BenefitExpected = expected,
                CreatedById = lead.Id,
                CreatedAt = now.AddDays(-daysAgo),
                UpdatedAt = now.AddDays(-daysAgo),
            };
            db.ImprovementItems.Add(item);
            foreach (var link in links.Distinct())
            {
                db.ImprovementItemTickets.Add(new ImprovementItemTicket { ItemId = item.Id, TicketId = link, LinkedById = lead.Id, LinkedAt = now.AddDays(-daysAgo) });
            }

            return item;
        }

        // 1. Evening hours: delivered by a change that closed as successful last week.
        var change = await EveningChangeAsync(db, context, g, lead.Id, groupId, now, cancellationToken).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var evening = await ItemAsync(
            new LocalizedText("Evening hours at the service centre", "ساعات عمل مسائية في مركز الخدمة"),
            new LocalizedText("Open the service centre until 8 pm on Mondays and Wednesdays, by appointment.",
                "فتح مركز الخدمة حتى الساعة الثامنة مساءً يومي الاثنين والأربعاء بنظام المواعيد."),
            ImprovementSource.Theme, waitingTheme.Id, ImprovementStatus.InProgress, today.AddDays(-10),
            new LocalizedText("Shorter queues during the day and fewer complaints about waiting.", "تقليل الانتظار نهارًا وانخفاض الشكاوى المتعلقة به."),
            [.. waiting.Select(w => w.Id), change.Id], 40);
        evening.BenefitAchieved = new LocalizedText(
            "The service centre now opens until 8 pm on Mondays and Wednesdays; daytime waiting fell by a third.",
            "أصبح مركز الخدمة يعمل حتى الساعة الثامنة مساءً يومي الاثنين والأربعاء، وانخفض الانتظار النهاري بمقدار الثلث.");
        evening.Status = ImprovementStatus.Done;
        evening.CompletedAt = now.AddDays(-7);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await ImprovementOutcomes.TellSubmittersAsync(db, settings, indexer, audit, [evening.Id], now.AddDays(-7), "done", cancellationToken).ConfigureAwait(false);

        // 2. Payment confirmations: in progress from the second theme.
        await ItemAsync(
            new LocalizedText("Confirm online payments again before failing them", "إعادة التحقق من الدفع الإلكتروني قبل اعتباره فاشلًا"),
            new LocalizedText("Ask the payment gateway for the status again when a customer returns without confirmation.",
                "الاستعلام من بوابة الدفع مجددًا عند عودة المتعامل دون تأكيد."),
            ImprovementSource.Theme, digitalTheme.Id, ImprovementStatus.InProgress, today.AddDays(30),
            new LocalizedText("No payment taken without the application showing it as paid.", "عدم خصم أي مبلغ دون ظهور الطلب مدفوعًا."),
            digital.Where(d => d.Type == TicketType.Complaint).Select(d => d.Id), 12).ConfigureAwait(false);

        // 3. Proposed by hand.
        await ItemAsync(
            new LocalizedText("Clearer rejection messages", g ? "رسائل رفض أوضح" : null),
            new LocalizedText("Every rejection names what to correct and links to the guide.", g ? "أن تذكر كل رسالة رفض ما يلزم تصحيحه مع رابط للدليل." : null),
            ImprovementSource.Manual, null, ImprovementStatus.Proposed, today.AddDays(60),
            new LocalizedText("Fewer applications sent again with the same mistake.", g ? "تقليل الطلبات المعادة بالخطأ نفسه." : null), [], 3).ConfigureAwait(false);

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    // A normal change of last week that opened the service centre in the evenings, closed as successful.
    private static async Task<Ticket> EveningChangeAsync(
        ZelvoDbContext db, DemoSeedContext context, bool g, Guid leadId, Guid? groupId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var prefixes = await context.Get<Settings.TenantSettingsStore>().GetAsync(Incidents.IncidentSettings.NumberPrefixes, cancellationToken).ConfigureAwait(false);
        var sequence = await TicketNumbers.NextAsync(db, context.Tenant.Id, TicketType.Change, cancellationToken).ConfigureAwait(false);
        var title = g ? "فتح مركز الخدمة في الفترة المسائية" : "Open the service centre in the evenings";
        var at = now.AddDays(-20);
        var ticket = new Ticket
        {
            Type = TicketType.Change,
            Number = TicketNumbers.Format(TicketNumbers.PrefixOf(prefixes, TicketType.Change), sequence),
            Sequence = sequence,
            Title = title,
            Description = g ? "تمديد ساعات عمل مركز الخدمة وتحديث نظام المواعيد." : "Extend the service centre's hours and update the appointment system.",
            Channel = TicketChannel.Portal,
            RequesterId = leadId,
            CreatedById = leadId,
            GroupId = groupId,
            CreatedAt = at,
            UpdatedAt = at,
        };
        ticket.Change = new ChangeRecord
        {
            TicketId = ticket.Id,
            Kind = ChangeKind.Normal,
            RiskScore = 2,
            RiskLevel = ChangeRiskLevel.Low,
            ImplementationPlan = g ? "تحديث جدول المواعيد وتوزيع المناوبات." : "Update the appointment calendar and the shift rota.",
            BackoutPlan = g ? "العودة إلى ساعات العمل السابقة." : "Return to the previous opening hours.",
            PlannedStart = now.AddDays(-8).AddHours(-2),
            PlannedEnd = now.AddDays(-8),
            SubmittedAt = now.AddDays(-15),
            ApprovedAt = now.AddDays(-12),
            ActualStart = now.AddDays(-8).AddHours(-2),
            ActualEnd = now.AddDays(-8).AddHours(-1),
            Outcome = ChangeOutcome.Successful,
            ReviewNotes = g ? "نُفذ وفق الخطة." : "Done as planned.",
            ReviewedById = leadId,
            ReviewedAt = now.AddDays(-7),
            Closure = ChangeClosure.Completed,
        };
        TicketWorkflow.Assign(ticket, leadId, now.AddDays(-12));
        TicketWorkflow.Apply(ticket, TicketState.InProgress, null, null, now.AddDays(-8).AddHours(-2));
        ticket.Change.Phase = ChangePhase.Implementation;
        TicketWorkflow.Apply(ticket, TicketState.Resolved, null, ticket.Change.ReviewNotes, now.AddDays(-8).AddHours(-1));
        TicketWorkflow.Apply(ticket, TicketState.Closed, null, null, now.AddDays(-7));
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ticket;
    }
}
