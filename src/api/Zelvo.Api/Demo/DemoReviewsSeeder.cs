using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Incidents;
using Zelvo.Api.Reviews;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Catalog;
using Zelvo.Data.Localization;
using Zelvo.Data.Reviews;
using Zelvo.Data.Tickets;
using Zelvo.Search;
using Zelvo.Tickets;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task P1: a post-incident review in each sample organisation. Last month's outage (the online
/// payment service for the government entity, the VPN for the company) as a closed major incident
/// with two child incidents and its updates; its review, written as the incident manager and the
/// AI would (the demo has AI off, so the texts are sample data without an AI call), sent by the team
/// lead and approved by the administrator, with a task for the team that is open, one that is done,
/// and an action still proposed. Fictional, like everything in the demo.
/// </summary>
internal sealed class DemoReviewsSeeder : IDemoSeeder
{
    public string Key => "p1-reviews";

    // After the directory, the improvement register (p2) and the surveys (p3).
    public int Order => 335;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var g = context.Organisation.Kind == DemoOrganisationKind.Government;
        async Task<Guid?> UserAsync(string persona)
        {
            var email = context.Organisation.User(persona) is { } u ? context.Organisation.UsernameOf(u) : null;
            return email is null ? null : await db.Users.AsNoTracking().Where(x => x.Email == email).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await UserAsync("lead") is not { } lead || await UserAsync("agent") is not { } agent || await UserAsync("requester") is not { } requester)
        {
            return;
        }

        var admin = await UserAsync("admin") ?? lead;
        var groupId = await db.SupportGroupMembers.AsNoTracking().Where(m => m.UserId == lead).Select(m => (Guid?)m.GroupId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var settings = context.Get<TenantSettingsStore>();
        var matrix = await settings.GetAsync(IncidentSettings.PriorityMatrix, cancellationToken).ConfigureAwait(false);
        var prefixes = await settings.GetAsync(IncidentSettings.NumberPrefixes, cancellationToken).ConfigureAwait(false);
        // The same category and location as the B1 outage (every sample incident is classified, B2).
        var place = await db.Tickets.AsNoTracking().Where(t => t.Type == TicketType.Incident && t.Incident!.IsMajor && t.CategoryId != null && t.LocationId != null)
            .Select(t => new { t.CategoryId, t.LocationId }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        var start = now.AddDays(-24).Date.AddHours(6).AddMinutes(10);
        var begun = new DateTimeOffset(start, TimeSpan.Zero);
        // SLA clocks are worked out in the transaction that saves the tickets.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        async Task<Ticket> IncidentAsync(string title, string description, int impact, int urgency, DateTimeOffset at, DateTimeOffset resolved, string notes, bool major, Guid? parent)
        {
            var sequence = await TicketNumbers.NextAsync(db, context.Tenant.Id, TicketType.Incident, cancellationToken).ConfigureAwait(false);
            var ticket = new Ticket
            {
                Type = TicketType.Incident,
                Number = TicketNumbers.Format(TicketNumbers.PrefixOf(prefixes, TicketType.Incident), sequence),
                Sequence = sequence,
                Title = title,
                Description = description,
                Channel = major ? TicketChannel.Phone : TicketChannel.Portal,
                RequesterId = major ? lead : requester,
                AssigneeId = agent,
                GroupId = groupId,
                CategoryId = place?.CategoryId,
                LocationId = place?.LocationId,
                ParentId = parent,
                State = TicketState.Closed,
                ResolutionNotes = notes,
                CreatedAt = at,
                UpdatedAt = resolved.AddDays(5),
                RespondedAt = at.AddMinutes(8),
                ResolvedAt = resolved,
                ClosedAt = resolved.AddDays(5),
            };
            ticket.Incident = new Incident
            {
                TicketId = ticket.Id,
                Impact = impact,
                Urgency = urgency,
                Priority = matrix.PriorityOf(impact, urgency),
                IsMajor = major,
                MajorDeclaredAt = major ? at.AddMinutes(15) : null,
                MajorDeclaredById = major ? lead : null,
            };
            db.Tickets.Add(ticket);
            return ticket;
        }

        var resolvedAt = begun.AddMinutes(155);
        var outage = await IncidentAsync(
            g ? "انقطاع خدمة الدفع الإلكتروني" : "VPN unavailable for remote staff",
            g ? "تعذّر على المتعاملين دفع الرسوم عبر البوابة منذ الصباح الباكر." : "Remote staff could not connect to the VPN from early morning.",
            1, 1, begun, resolvedAt, g ? "أُعيد تشغيل خدمة الربط مع بوابة الدفع بعد تجديد الشهادة." : "Renewed the expired VPN gateway certificate and restarted the gateway.",
            true, null);
        var childA = await IncidentAsync(g ? "رسوم الرخصة لا تُدفع" : "Cannot reach the finance system from home",
            g ? "تظهر رسالة خطأ عند دفع رسوم الرخصة." : "The VPN refuses the connection.", 2, 1, begun.AddMinutes(25), resolvedAt, g ? "حُلّ مع البلاغ الرئيسي." : "Resolved with the parent incident.", false, outage.Id);
        var childB = await IncidentAsync(g ? "لم يصل إيصال الدفع" : "VPN client shows a certificate warning",
            g ? "خُصم المبلغ ولم يصل الإيصال." : "The client warns about the server certificate.", 3, 2, begun.AddMinutes(40), resolvedAt, g ? "حُلّ مع البلاغ الرئيسي." : "Resolved with the parent incident.", false, outage.Id);
        db.MajorIncidentUpdates.AddRange(
            new MajorIncidentUpdate
            {
                TicketId = outage.Id,
                Body = g ? new LocalizedText("Online payments are unavailable; we are working to restore them.", "خدمة الدفع الإلكتروني غير متاحة حاليًا، ونعمل على استعادتها.")
                    : new LocalizedText("The VPN is unavailable; we are working to restore it.", "الشبكة الافتراضية الخاصة غير متاحة حاليًا، ونعمل على استعادتها."),
                Audience = UpdateAudience.Requesters,
                PostedById = lead,
                PostedAt = begun.AddMinutes(30),
            },
            new MajorIncidentUpdate
            {
                TicketId = outage.Id,
                Body = new LocalizedText("Cause found: an expired certificate on the gateway connection.", "تم تحديد السبب: انتهاء صلاحية شهادة على اتصال البوابة."),
                Audience = UpdateAudience.Internal,
                PostedById = lead,
                PostedAt = begun.AddMinutes(95),
            });
        await IncidentEndpoints.IndexAsync(db, context.Get<ISearchIndexer>(), [outage, childA, childB], cancellationToken).ConfigureAwait(false);
        await new Tickets.Sla.SlaTracker(db, context.Get<Data.Auditing.IAuditLog>()).UpdateAsync([outage, childA, childB], now, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // The review, with the timeline and impact Zelvo builds from those records.
        var prefix = (await settings.GetAsync(ReviewSettings.Value, cancellationToken).ConfigureAwait(false)).NumberPrefix;
        var sequence = (await db.Database.SqlQuery<long>($"""
            INSERT INTO review_number_sequences (tenant_id, last_value) VALUES ({context.Tenant.Id}, 1)
            ON CONFLICT (tenant_id) DO UPDATE SET last_value = review_number_sequences.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(cancellationToken).ConfigureAwait(false)).Single();
        var timeline = await ReviewBuilder.TimelineAsync(db, outage, [], cancellationToken).ConfigureAwait(false);
        var impact = await ReviewBuilder.ImpactAsync(db, outage, cancellationToken).ConfigureAwait(false);
        string[] Refs(params string[] kinds) => [.. timeline.Where(e => kinds.Contains(e.Kind)).Select(e => e.Ref).Take(4)];
        var review = new IncidentReview
        {
            Number = TicketNumbers.Format(prefix, sequence),
            Sequence = sequence,
            IncidentId = outage.Id,
            Language = g ? LocalizedText.Arabic : LocalizedText.English,
            Status = ReviewStatus.Approved,
            Title = g ? new LocalizedText("Online payment outage after a certificate expired", "انقطاع الدفع الإلكتروني بعد انتهاء صلاحية شهادة")
                : new LocalizedText("VPN outage after the gateway certificate expired", "انقطاع الشبكة الافتراضية الخاصة بعد انتهاء صلاحية شهادة البوابة"),
            Summary = g
                ? new LocalizedText("For about two and a half hours customers could not pay fees online. The certificate of the connection to the payment gateway had expired; it was renewed and the connection restarted.",
                    "تعذّر على المتعاملين دفع الرسوم إلكترونيًا لمدة ساعتين ونصف تقريبًا، بسبب انتهاء صلاحية شهادة الاتصال ببوابة الدفع، وقد جُددت الشهادة وأُعيد تشغيل الاتصال.")
                : new LocalizedText("For about two and a half hours remote staff could not connect to the VPN. The gateway's certificate had expired; it was renewed and the gateway restarted.",
                    "تعذّر على الموظفين العاملين عن بُعد الاتصال بالشبكة الافتراضية الخاصة لمدة ساعتين ونصف تقريبًا، بسبب انتهاء صلاحية شهادة البوابة، وقد جُددت الشهادة وأُعيد تشغيل البوابة."),
            Impact = g
                ? new LocalizedText("Every online payment failed during the outage; two related incidents were raised by customers.", "فشلت جميع عمليات الدفع الإلكتروني خلال فترة الانقطاع، ورفع المتعاملون بلاغين مرتبطين.")
                : new LocalizedText("All remote staff lost access to internal systems; two related incidents were raised.", "فقد جميع الموظفين العاملين عن بُعد الوصول إلى الأنظمة الداخلية، ورُفع بلاغان مرتبطان."),
            RootCause = new LocalizedText("The certificate expired unnoticed: its expiry date was not monitored and nobody was reminded.",
                "انتهت صلاحية الشهادة دون أن يُلاحظ ذلك، إذ لم يكن تاريخ انتهائها مراقبًا ولم يُرسل أي تذكير."),
            Lessons = new LocalizedText("The updates to requesters went out quickly. Certificate expiry dates need an owner and an alert well before they end.",
                "أُرسلت التحديثات إلى مقدمي الطلبات بسرعة. ويلزم تحديد مسؤول عن تواريخ انتهاء الشهادات وإرسال تنبيه قبل انتهائها بوقت كافٍ."),
            Timeline = ReviewBuilder.WriteTimeline(timeline),
            ImpactFacts = JsonSerializer.Serialize(impact, ReviewBuilder.Json),
            Sources = JsonSerializer.Serialize(new Dictionary<string, string[]>
            {
                ["summary"] = Refs("created", "major", "state"),
                ["impact"] = Refs("child", "update"),
                ["rootCause"] = Refs("update"),
                ["lessons"] = Refs("update"),
            }),
            DraftedLanguages = null,
            CreatedById = lead,
            SubmittedById = lead,
            SubmittedAt = resolvedAt.AddDays(2),
            ApprovedById = admin,
            ApprovedAt = resolvedAt.AddDays(3),
            CreatedAt = resolvedAt.AddDays(1),
            UpdatedAt = resolvedAt.AddDays(3),
        };
        db.IncidentReviews.Add(review);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var due = DateOnly.FromDateTime(now.UtcDateTime).AddDays(10);
        var actions = new[]
        {
            (new LocalizedText("Alert 30 days before certificates expire", "التنبيه قبل انتهاء صلاحية الشهادات بثلاثين يومًا"), RequestTaskState.Open, (DateOnly?)due),
            (new LocalizedText("Renew the remaining gateway certificates", "تجديد شهادات البوابة المتبقية"), RequestTaskState.Done, (DateOnly?)DateOnly.FromDateTime(now.UtcDateTime).AddDays(-5)),
        };
        var position = 0;
        foreach (var (title, state, dueDate) in actions)
        {
            var action = new ReviewAction
            {
                ReviewId = review.Id,
                Position = ++position,
                Title = title,
                Kind = ReviewActionKind.Task,
                State = ReviewActionState.Raised,
                OwnerGroupId = groupId,
                OwnerId = agent,
                DueDate = dueDate,
                Sources = JsonSerializer.Serialize(Refs("update")),
                ProposedByAi = position == 1,
                DecidedById = lead,
                DecidedAt = resolvedAt.AddDays(3),
                CreatedAt = resolvedAt.AddDays(1),
            };
            var task = new RequestTask
            {
                TicketId = outage.Id,
                ReviewId = review.Id,
                Key = $"pir-{action.Id:N}",
                Name = title,
                Position = position,
                GroupId = groupId,
                AssigneeId = agent,
                State = state,
                OpenedAt = resolvedAt.AddDays(3),
                StartedAt = state == RequestTaskState.Done ? resolvedAt.AddDays(4) : null,
                CompletedAt = state == RequestTaskState.Done ? resolvedAt.AddDays(6) : null,
                CompletedById = state == RequestTaskState.Done ? agent : null,
                DueAt = dueDate is { } d ? new DateTimeOffset(d.ToDateTime(new TimeOnly(19, 59)), TimeSpan.Zero) : null,
                CreatedAt = resolvedAt.AddDays(3),
            };
            db.RequestTasks.Add(task);
            action.TaskId = task.Id;
            db.ReviewActions.Add(action);
        }

        db.ReviewActions.Add(new ReviewAction
        {
            ReviewId = review.Id,
            Position = ++position,
            Title = new LocalizedText("Add certificates to the CMDB with their expiry dates", "إضافة الشهادات إلى قاعدة بيانات إدارة التهيئة مع تواريخ انتهائها"),
            Kind = ReviewActionKind.Improvement,
            Sources = JsonSerializer.Serialize(Refs("update")),
            ProposedByAi = true,
            CreatedAt = resolvedAt.AddDays(1),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
