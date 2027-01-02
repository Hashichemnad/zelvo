using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Clients;
using Zelvo.Api.Incidents;
using Zelvo.Api.Settings;
using Zelvo.Api.Setup;
using Zelvo.Data;
using Zelvo.Data.Branding;
using Zelvo.Data.Clients;
using Zelvo.Data.Directory;
using Zelvo.Data.Identity;
using Zelvo.Data.Knowledge;
using Zelvo.Data.Localization;
using Zelvo.Data.Notifications;
using Zelvo.Data.Sla;
using Zelvo.Data.Tickets;
using Zelvo.Data.Voice;
using Zelvo.Search;
using Zelvo.Tickets;
using Zelvo.Tickets.Sla;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task T2: the sample service provider's two clients (module 30), each with a look, wording, SLA
/// policy, group and people of its own, three months of tickets, and an article the provider offers
/// to both. Deterministic, so every reset shows the same figures; fictional like everything here.
/// </summary>
internal sealed class DemoClientsSeeder : IDemoSeeder
{
    /// <summary>Days of history, also for the time entries of task T3.</summary>
    internal const int Days = 92;

    public string Key => "t2-clients";

    public int Order => 600;

    public bool For(DemoOrganisation organisation) => organisation.Kind == DemoOrganisationKind.ServiceProvider;

    private static readonly (string En, string Ar)[] ClinicTitles =
    [
        ("Appointment system is slow", "نظام المواعيد بطيء"), ("Label printer at reception does not print", "طابعة الملصقات في الاستقبال لا تطبع"),
        ("Cannot open a patient file", "تعذر فتح ملف أحد المرضى"), ("New nurse needs an account", "حساب لممرضة جديدة"),
        ("Wi-Fi is weak on the first floor", "الشبكة اللاسلكية ضعيفة في الطابق الأول"), ("Phone line of the pharmacy is dead", "خط هاتف الصيدلية لا يعمل"),
    ];

    private static readonly (string En, string Ar)[] LogisticsTitles =
    [
        ("Barcode scanners lose their connection", "انقطاع اتصال ماسحات الباركود"), ("Shipment tracking page shows an error", "صفحة تتبع الشحنات تعرض خطأ"),
        ("Driver tablet does not charge", "الجهاز اللوحي للسائق لا يشحن"), ("Email to a customer bounced", "ارتداد بريد إلكتروني إلى أحد العملاء"),
        ("Access to the warehouse system", "صلاحية الدخول إلى نظام المستودع"), ("Laptop replacement for dispatch", "استبدال حاسوب قسم التوزيع"),
    ];

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var settings = context.Get<TenantSettingsStore>();
        await settings.SetAsync(ClientSettings.Mode, new ClientModeValue(true), cancellationToken).ConfigureAwait(false);
        var users = await db.Users.Where(u => u.Email != null).ToDictionaryAsync(u => u.Email!, StringComparer.OrdinalIgnoreCase, cancellationToken).ConfigureAwait(false);
        UserAccount Persona(string persona) => users[context.Organisation.UsernameOf(context.Organisation.User(persona)!)];
        var (agent, lead) = (Persona("agent"), Persona("lead"));
        agent.Languages = ["en", "ar"];
        lead.Languages = ["en", "ar"];

        // The provider's own look and calendar; its service desk serves both clients.
        var look = Look("Falcon Service Desk", "مكتب خدمات فالكون", "#0f4c81", "#8ec5f0", "ibm-plex-sans-arabic");
        db.TenantBrandings.Add(new TenantBranding { Draft = look, Published = look, PublishedAt = DateTimeOffset.UtcNow });
        var hours = new BusinessCalendar { Name = new LocalizedText("Office hours", "ساعات العمل المكتبية"), IsDefault = true };
        foreach (var (day, period) in CalendarTemplate.UaePrivate.Periods)
        {
            hours.Periods.Add(new BusinessCalendarPeriod { CalendarId = hours.Id, Day = day, StartMinute = period.Start, EndMinute = period.End });
        }

        db.BusinessCalendars.Add(hours);
        var categories = new Dictionary<string, Category>(StringComparer.Ordinal);
        foreach (var (en, ar) in new[] { ("Applications", "التطبيقات"), ("Devices", "الأجهزة"), ("Network and phones", "الشبكة والهواتف"), ("Accounts and access", "الحسابات والصلاحيات") })
        {
            db.Categories.Add(categories[en] = new Category { Name = new LocalizedText(en, ar), Depth = 1, Position = categories.Count });
        }

        var desk = Group(db, "Service desk", "مكتب الخدمة", (lead, true), (agent, false));
        var field = Group(db, "Field engineers", "مهندسو الميدان", (lead, true), (agent, false));
        await settings.SetAsync(ServiceDesk.AssignmentSettings.Default, new AssignmentDefault(desk.Id, AssignmentMethod.GroupQueue), cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var clients = new Dictionary<string, ClientOrganisation>(StringComparer.Ordinal);
        foreach (var sample in context.Organisation.Clients)
        {
            var client = clients[sample.Key] = new ClientOrganisation { Key = sample.Key, Name = sample.Name, EmailDomains = [sample.EmailDomain] };
            db.Clients.Add(client);
            db.ClientAccess.Add(new ClientAccess { ClientId = client.Id, GroupId = desk.Id });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var (clinic, logistics) = (clients["palm-clinic"], clients["marina-logistics"]);
        db.ClientAccess.Add(new ClientAccess { ClientId = logistics.Id, GroupId = field.Id });
        foreach (var person in context.Organisation.Users.Where(u => u.Client is not null))
        {
            var account = Persona(person.Persona);
            account.ClientId = clients[person.Client!].Id;
            account.PreferredLanguage = context.Organisation.ClientOf(person)!.Language;
        }

        ClientLook(db, clinic, Look("Palm Clinic IT", "تقنية عيادة النخلة", "#1b6e53", "#7fd6b5", "tajawal"));
        ClientLook(db, logistics, Look("Marina IT Help", "مساعدة تقنية مارينا", "#8a3b12", "#f2b38c", "cairo"));
        db.ClientNotificationTemplates.Add(new ClientNotificationTemplate
        {
            ClientId = clinic.Id, EventType = "incident.received",
            Subject = new LocalizedText("Palm Clinic IT received {{ticket.number}}", "استلم فريق تقنية العيادة البلاغ {{ticket.number}}"),
            InApp = new LocalizedText("We received {{ticket.number}} and will reply within the hour.", "استلمنا البلاغ {{ticket.number}} وسنرد خلال ساعة."),
            Body = new LocalizedText("Dear {{recipient.name}},\n\nThank you. Your report **{{ticket.title}}** has the number {{ticket.number}}. For anything that affects patients, please also call extension 100.",
                "السيد/السيدة {{recipient.name}}،\n\nشكراً لتواصلكم. سُجل بلاغكم **{{ticket.title}}** بالرقم {{ticket.number}}. إذا كان الأمر يؤثر في المرضى فنرجو الاتصال أيضاً بالرقم الداخلي 100."),
            Action = new LocalizedText("Open the report", "فتح البلاغ"),
        });
        var policies = new Dictionary<Guid, SlaPolicy>
        {
            [clinic.Id] = Policy(db, 0, clinic, "Clinic", "العيادة", hours.Id, [(1, 15, 120), (2, 30, 240), (3, 60, 480), (4, 120, 960), (5, 240, 2400)]),
            [logistics.Id] = Policy(db, 1, logistics, "Logistics", "الخدمات اللوجستية", hours.Id, [(1, 30, 240), (2, 60, 480), (3, 240, 1440), (4, 480, 2400), (5, 960, 4800)]),
        };
        await ArticleAsync(db, context, agent, lead.Id, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await TicketsAsync(context, db, settings, clinic, Persona("clinic-requester"), agent, [desk], policies[clinic.Id], [.. categories.Values], ClinicTitles, arabic: true, seed: 311, cancellationToken).ConfigureAwait(false);
        await TicketsAsync(context, db, settings, logistics, Persona("logistics-requester"), agent, [desk, field], policies[logistics.Id], [.. categories.Values], LogisticsTitles, arabic: false, seed: 977, cancellationToken).ConfigureAwait(false);
        await settings.SetAsync(SetupEndpoints.Progress, new SetupProgress(SetupEndpoints.Steps.ToDictionary(s => s, _ => SetupStepStatus.Done), DateTimeOffset.UtcNow, []), cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task TicketsAsync(DemoSeedContext context, ZelvoDbContext db, TenantSettingsStore settings, ClientOrganisation client, UserAccount requester, UserAccount agent,
        SupportGroup[] groups, SlaPolicy policy, Category[] categories, (string En, string Ar)[] titles, bool arabic, int seed, CancellationToken cancellationToken)
    {
        var prefixes = await settings.GetAsync(IncidentSettings.NumberPrefixes, cancellationToken).ConfigureAwait(false);
        var matrix = await settings.GetAsync(IncidentSettings.PriorityMatrix, cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        var random = new Random(seed);
        var made = new List<Ticket>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        for (var day = Days; day >= 0; day--)
        {
            var date = now.AddDays(-day);
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || (day > 0 && random.Next(3) == 0))
            {
                continue;
            }

            var type = random.Next(4) == 0 ? TicketType.ServiceRequest : TicketType.Incident;
            var (impact, urgency) = (1 + random.Next(3), 1 + random.Next(3));
            var priority = type == TicketType.Incident ? matrix.PriorityOf(impact, urgency) : 3;
            var created = day == 0 ? now.AddMinutes(-40) : new DateTimeOffset(date.Date.AddHours(6 + random.Next(6)).AddMinutes(random.Next(60)), TimeSpan.Zero);
            var target = policy.Targets.Single(t => t.Priority == priority);
            var (response, resolution) = (target.ResponseMinutes!.Value, target.ResolutionMinutes!.Value);
            var met = random.NextDouble() < 0.88;
            var responded = created.AddMinutes(response * (met ? 0.2 + (0.6 * random.NextDouble()) : 1.3));
            var resolved = created.AddMinutes(resolution * (met ? 0.2 + (0.7 * random.NextDouble()) : 1.2));
            var open = resolved > now || (day <= 4 && random.Next(2) == 0);
            var (en, ar) = titles[random.Next(titles.Length)];
            var sequence = await TicketNumbers.NextAsync(db, context.Tenant.Id, type, cancellationToken).ConfigureAwait(false);
            var ticket = new Ticket
            {
                Type = type,
                Number = TicketNumbers.Format(TicketNumbers.PrefixOf(prefixes, type), sequence),
                Sequence = sequence,
                ClientId = client.Id,
                Title = arabic ? ar : en,
                Channel = random.Next(3) switch { 0 => TicketChannel.Email, 1 => TicketChannel.Phone, _ => TicketChannel.Portal },
                RequesterId = requester.Id,
                GroupId = groups[random.Next(groups.Length)].Id,
                AssigneeId = open && day == 0 ? null : agent.Id,
                CategoryId = categories[random.Next(categories.Length)].Id,
                State = open ? day == 0 ? TicketState.New : TicketState.InProgress : TicketState.Closed,
                CreatedAt = created,
                UpdatedAt = open ? created : resolved.AddDays(1) < now ? resolved.AddDays(1) : now,
                RespondedAt = responded > now || (open && day == 0) ? null : responded,
                ResolvedAt = open ? null : resolved,
                ClosedAt = open ? null : resolved.AddDays(1) < now ? resolved.AddDays(1) : now,
                ResolutionNotes = open ? null : arabic ? "تمت المعالجة والتأكد من مقدم البلاغ." : "Fixed and confirmed with the requester.",
            };
            if (type == TicketType.Incident)
            {
                ticket.Incident = new Incident { TicketId = ticket.Id, Impact = impact, Urgency = urgency, Priority = priority };
            }

            db.Tickets.Add(ticket);
            db.TicketSlas.Add(DemoReportingSeeder.Clock(ticket, SlaMetric.Response, policy.Id, response, created, ticket.RespondedAt, now));
            db.TicketSlas.Add(DemoReportingSeeder.Clock(ticket, SlaMetric.Resolution, policy.Id, resolution, created, ticket.ResolvedAt, now));
            if (!open && random.Next(2) == 0)
            {
                db.HappinessRatings.Add(new HappinessRating
                {
                    TicketId = ticket.Id, RecordType = type, Channel = ticket.Channel, UserId = requester.Id, ClientId = client.Id,
                    Score = random.Next(5) == 0 ? 2 : 3, Points = 3, CreatedAt = resolved.AddHours(3) < now ? resolved.AddHours(3) : now,
                });
            }

            made.Add(ticket);
        }

        await IncidentEndpoints.IndexAsync(db, context.Get<ISearchIndexer>(), [.. made.Where(t => t.Type == TicketType.Incident)], cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string Look(string en, string ar, string light, string dark, string font) =>
        new BrandingValue { ProductName = new LocalizedText(en, ar), LightColour = light, DarkColour = dark, Font = font }.Write();

    private static void ClientLook(ZelvoDbContext db, ClientOrganisation client, string look) =>
        db.ClientBrandings.Add(new ClientBranding { ClientId = client.Id, Draft = look, Published = look, PublishedAt = DateTimeOffset.UtcNow });

    private static SupportGroup Group(ZelvoDbContext db, string en, string ar, params (UserAccount User, bool IsLead)[] members)
    {
        var group = new SupportGroup { Name = new LocalizedText(en, ar) };
        group.Members.AddRange(members.Select(m => new SupportGroupMember { GroupId = group.Id, UserId = m.User.Id, IsLead = m.IsLead }));
        db.SupportGroups.Add(group);
        return group;
    }

    private static SlaPolicy Policy(ZelvoDbContext db, int position, ClientOrganisation client, string en, string ar, Guid calendar, (int Priority, int Response, int Resolution)[] targets)
    {
        var policy = new SlaPolicy { Name = new LocalizedText(en, ar), Position = position, ClientId = client.Id, CalendarId = calendar };
        policy.Targets.AddRange(targets.Select(t => new SlaPolicyTarget { PolicyId = policy.Id, Priority = t.Priority, ResponseMinutes = t.Response, ResolutionMinutes = t.Resolution }));
        policy.Escalations.Add(new SlaEscalation { PolicyId = policy.Id, Percent = 75, NotifyAssignee = true, NotifyGroupLeads = true });
        db.SlaPolicies.Add(policy);
        return policy;
    }

    // An article of the provider's own, offered to every client.
    private static async Task ArticleAsync(ZelvoDbContext db, DemoSeedContext context, UserAccount author, Guid reviewer, CancellationToken cancellationToken)
    {
        var settings = context.Get<TenantSettingsStore>();
        var at = DateTimeOffset.UtcNow.AddDays(-20);
        var article = new KbArticle
        {
            Number = TicketNumbers.Format(await settings.GetAsync(Knowledge.KnowledgeSettings.NumberPrefix, cancellationToken).ConfigureAwait(false), 1),
            Sequence = 1, State = ArticleState.Published, Visibility = ArticleVisibility.External, CreatedById = author.Id, OfferedTo = [],
            ViewCount = 74, HelpfulCount = 12, NotHelpfulCount = 1, CreatedAt = at, UpdatedAt = at, PublishedAt = at,
        };
        var version = new KbArticleVersion
        {
            ArticleId = article.Id, Number = 1, Visibility = ArticleVisibility.External, State = ArticleVersionState.Published,
            Title = new LocalizedText("How to reach the service desk", "كيف تتواصل مع مكتب الخدمة"),
            Summary = new LocalizedText("Opening hours, and what to have ready.", "ساعات العمل وما يلزم تجهيزه قبل التواصل."),
            Body = new LocalizedText("We answer on working days from 9:00 to 18:00. Have your ticket number or the name of the device ready.",
                "نستقبل طلباتكم في أيام العمل من الساعة 9:00 حتى 18:00. نرجو تجهيز رقم التذكرة أو اسم الجهاز."),
            CreatedById = author.Id, LastEditedById = author.Id, SubmittedById = author.Id, SubmittedAt = at, ReviewedById = reviewer, ReviewedAt = at,
            CreatedAt = at, UpdatedAt = at, PublishedAt = at,
        };
        article.PublishedVersionId = version.Id;
        db.KbArticles.Add(article);
        db.KbArticleVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var audience = await Knowledge.KnowledgeSearch.AudienceAsync(db, settings, cancellationToken).ConfigureAwait(false);
        await Knowledge.KnowledgeSearch.IndexAsync(db, context.Get<ISearchIndexer>(), audience, article, cancellationToken).ConfigureAwait(false);
    }
}
