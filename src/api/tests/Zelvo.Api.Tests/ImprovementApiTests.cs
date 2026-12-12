using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Ai;
using Zelvo.Api.Improvement;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Tests;

/// <summary>
/// Customer voice themes and the continual improvement register (module 25, task P2; decisions 17
/// and 18) against PostgreSQL, with a fake AI provider.
/// </summary>
public sealed class ImprovementApiTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database).WithLocalAi().WithSetting("Ai:AllowInsecureHttp", "true")
        .WithSetting("AttachmentScanning:Enabled", "false");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private VoiceThemeJobs Jobs => _factory.Services.GetRequiredService<VoiceThemeJobs>();

    private async Task<HttpClient> AdminWithAiAsync(Tenant tenant, FakeAiProvider fake)
    {
        var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var provider = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/ai/providers",
            new { name = "Local model", kind = "OpenAICompatible", endpoint = new Uri(fake.Url, "v1").ToString() }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/ai/features/{AiFeatures.VoiceThemes}", new { enabled = true, providerId = provider, model = "test-model" });
        return admin;
    }

    private static async Task<Guid> SendAsync(HttpClient client, string type, string title, string description) =>
        (await client.SendOkAsync(HttpMethod.Post, "/api/v1/customer-voice", new { type, title, description }, HttpStatusCode.Created)).Id();

    private static string Named(string exclude = "") =>
        $$"""{"shared": true, "confidence": 82, "title": {"en": "Long queues at the service centre", "ar": "طول الانتظار في مركز الخدمة"}, "description": {"en": "Customers wait too long at the counters.", "ar": "ينتظر المتعاملون طويلًا عند النوافذ."}, "exclude": [{{exclude}}]}""";

    [Fact]
    public async Task Themes_are_grouped_by_Zelvo_named_by_the_AI_in_both_languages_and_kept_and_edited_by_people()
    {
        var tenant = await database.CreateTenantAsync("p2themes");
        await using var fake = await FakeAiProvider.StartAsync();
        using var admin = await AdminWithAiAsync(tenant, fake);
        var person = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        using var requester = _factory.ForTenant(tenant).As(person);
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Agent);
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/improvement/themes", new { minimumRecords = 3 });

        var queue = new List<Guid>
        {
            await SendAsync(requester, "Complaint", "Long queue at the service centre counters", "I waited over an hour at the service centre counters."),
            await SendAsync(requester, "Complaint", "Waited an hour in the service centre queue", "The queue at the service centre counters was very long."),
            await SendAsync(requester, "Suggestion", "Open more counters at the service centre", "The service centre queue is long; more counters would help."),
            await SendAsync(requester, "Complaint", "Service centre queue too long again", "Long queue at the counters of the service centre."),
        };
        var inquiry = await SendAsync(requester, "Inquiry", "Service centre queue opening hours", "When are the service centre counters open?");
        var other = await SendAsync(requester, "Suggestion", "Add dark mode to the portal", "The portal would be easier at night in dark mode.");

        // Agents read themes; only team leads and administrators manage them.
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.SendAsync(HttpMethod.Get, "/api/v1/voice-themes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Post, "/api/v1/voice-themes/detect")).StatusCode);

        fake.Respond = body => body.Contains("Task: voiceThemes.", StringComparison.Ordinal) ? Named() : null;
        var run = await Jobs.RunTenantAsync(tenant.Id, tenant.Slug, DateTimeOffset.UtcNow, Ct);
        Assert.Equal(1, run!.Made);
        Assert.Null(run.Skipped);

        // Records went by reference with their type; requesters were never sent; inquiries are left out.
        var prompt = fake.Received.Single().Body;
        Assert.Contains("r1 (complaint", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(person.Email!, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("opening hours", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("dark mode", prompt, StringComparison.Ordinal);

        var themes = (await agent.SendOkAsync(HttpMethod.Get, "/api/v1/voice-themes"))["items"]!.AsArray();
        var theme = themes.Single()!;
        Assert.Equal("Long queues at the service centre", (string)theme["title"]!["en"]!);
        Assert.Equal("طول الانتظار في مركز الخدمة", (string)theme["title"]!["ar"]!);
        Assert.Equal((4, 3, 1), ((int)theme["recordCount"]!, (int)theme["complaints"]!, (int)theme["suggestions"]!));
        var themeId = Guid.Parse((string)theme["id"]!);
        var detail = await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/voice-themes/{themeId}");
        Assert.True(detail["records"]!.AsArray().Select(r => Guid.Parse((string)r!["id"]!)).ToHashSet().SetEquals(queue));
        Assert.DoesNotContain(inquiry, detail["records"]!.AsArray().Select(r => Guid.Parse((string)r!["id"]!)));
        Assert.Equal(4, (int)detail["trend"]!["records"]!);
        Assert.Equal(4, detail["trend"]!["months"]!.AsArray().Sum(m => (int)m!["count"]!));
        Assert.Equal("Portal", (string)detail["trend"]!["byChannel"]!.AsArray().Single()!["key"]!);

        // A person renames it; the AI never renames it again.
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Patch, $"/api/v1/voice-themes/{themeId}", new { title = new { en = "x" } })).StatusCode);
        var renamed = await admin.SendOkAsync(HttpMethod.Patch, $"/api/v1/voice-themes/{themeId}", new { title = new { en = "Service centre waiting times", ar = "أوقات الانتظار في مركز الخدمة" } });
        Assert.True((bool)renamed["theme"]!["editedByPerson"]!);

        // A new record joins the open theme on the next run without a new AI call.
        var later = await SendAsync(requester, "Complaint", "The service centre queue was long today", "Long queue at the service centre counters this morning.");
        var again = await Jobs.RunTenantAsync(tenant.Id, tenant.Slug, DateTimeOffset.UtcNow, Ct);
        Assert.Equal((0, 1), (again!.Made, again.Joined));
        Assert.Single(fake.Received);
        Assert.Equal(5, (int)(await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/voice-themes/{themeId}"))["theme"]!["recordCount"]!);

        // Split two records off, then merge them back; split and merge are audited.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, $"/api/v1/voice-themes/{themeId}/split",
            new { ticketIds = new[] { other }, title = new { en = "Elsewhere" } })).StatusCode);
        var split = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/voice-themes/{themeId}/split",
            new { ticketIds = new[] { queue[2], later }, title = new { en = "More counters", ar = "زيادة النوافذ" } }, HttpStatusCode.Created);
        var splitId = Guid.Parse((string)split["theme"]!["id"]!);
        Assert.Equal(2, (int)split["theme"]!["recordCount"]!);
        Assert.Equal(3, (int)(await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/voice-themes/{themeId}"))["theme"]!["recordCount"]!);
        var merged = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/voice-themes/{splitId}/merge", new { intoId = themeId });
        Assert.Equal(5, (int)merged["theme"]!["recordCount"]!);
        Assert.Equal("Merged", (string)(await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/voice-themes/{splitId}"))["theme"]!["status"]!);
        Assert.Single((await admin.SendOkAsync(HttpMethod.Get, "/api/v1/voice-themes"))["items"]!.AsArray());

        // The trends of open themes per month, channel, service and department.
        var trends = await agent.SendOkAsync(HttpMethod.Get, "/api/v1/voice-themes/trends");
        Assert.Equal(12, trends["months"]!.AsArray().Count);
        Assert.Equal(5, (int)trends["themes"]!.AsArray().Single()!["records"]!);

        // Dismissing needs a reason; its records are not grouped again.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, $"/api/v1/voice-themes/{themeId}/dismiss", new { reason = "" })).StatusCode);
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/voice-themes/{themeId}/dismiss", new { reason = "Already addressed by the new appointments." });
        await SendAsync(requester, "Complaint", "Queue at the service centre counters", "Long queue at the service centre counters.");
        var third = await admin.SendOkAsync(HttpMethod.Post, "/api/v1/voice-themes/detect");
        Assert.Equal(0, (int)third["made"]!);
        Assert.Empty((await admin.SendOkAsync(HttpMethod.Get, "/api/v1/voice-themes"))["items"]!.AsArray());

        await using var db = TestData.AppContext(database, tenant);
        foreach (var action in new[] { "improvement.theme.made", "improvement.theme.renamed", "improvement.theme.split", "improvement.theme.merged", "improvement.theme.dismissed", "improvement.themes.requested" })
        {
            Assert.True(await db.AuditEvents.AnyAsync(e => e.Action == action, Ct), action);
        }
    }

    [Fact]
    public async Task Without_the_AI_feature_nothing_is_sent_and_the_run_says_why()
    {
        var tenant = await database.CreateTenantAsync("p2noai");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var settings = await admin.SendOkAsync(HttpMethod.Get, "/api/v1/settings/improvement/themes");
        Assert.False((bool)settings["aiAvailable"]!);
        Assert.Equal((90, 5), ((int)settings["windowDays"]!, (int)settings["minimumRecords"]!));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, "/api/v1/settings/improvement/themes", new { windowDays = 10 })).StatusCode);
        var run = await admin.SendOkAsync(HttpMethod.Post, "/api/v1/voice-themes/detect");
        Assert.Equal("ai-off", (string)run["skipped"]!);
    }

    [Fact]
    public async Task The_register_numbers_items_moves_them_by_status_and_tells_submitters_when_done_or_when_a_linked_change_succeeds()
    {
        var tenant = await database.CreateTenantAsync("p2register");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var leadUser = await database.CreateUserAsync(tenant, BuiltInRoles.TeamLead);
        using var lead = _factory.ForTenant(tenant).As(leadUser);
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Agent);
        var person = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        using var requester = _factory.ForTenant(tenant).As(person);

        var parking = await SendAsync(requester, "Suggestion", "More parking for visitors", "Visitors cannot find parking near the building.");
        var signs = await SendAsync(requester, "Suggestion", "Better signs to the entrance", "The entrance is hard to find.");
        var complaint = await SendAsync(requester, "Complaint", "No parking again", "I could not park.");

        // Agents read the register; team leads keep it.
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Post, "/api/v1/improvement-items", new { title = new { en = "x" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.SendAsync(HttpMethod.Get, "/api/v1/improvement-items")).StatusCode);
        var created = await lead.SendOkAsync(HttpMethod.Post, "/api/v1/improvement-items", new
        {
            title = new { en = "Visitor parking", ar = "مواقف الزوار" },
            description = new { en = "Mark twenty visitor spaces." },
            ticketIds = new[] { parking, complaint },
            ownerId = leadUser.Id,
            targetDate = "2027-03-31",
            benefitExpected = new { en = "Fewer parking complaints." },
        }, HttpStatusCode.Created);
        var id = created.Id();
        Assert.Equal("CSI-000001", (string)created["number"]!);
        Assert.Equal(("Proposed", "Suggestion"), ((string)created["status"]!, (string)created["source"]!));
        Assert.Equal(2, created["links"]!.AsArray().Count);
        var second = await lead.SendOkAsync(HttpMethod.Post, "/api/v1/improvement-items", new { title = new { ar = "لافتات المدخل" }, ticketIds = new[] { signs } }, HttpStatusCode.Created);
        Assert.Equal("CSI-000002", (string)second["number"]!);
        Assert.Single((await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/improvement-items?ticketId={parking}"))["items"]!.AsArray());

        // Only allowed moves; rejecting needs a reason.
        Assert.Equal("status-not-allowed", (await (await lead.SendAsync(HttpMethod.Post, $"/api/v1/improvement-items/{id}/transitions", new { status = "Done" })).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.SendAsync(HttpMethod.Post, $"/api/v1/improvement-items/{second.Id()}/transitions", new { status = "Rejected" })).StatusCode);
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/improvement-items/{id}/transitions", new { status = "Approved" });
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/improvement-items/{id}/transitions", new { status = "InProgress" });

        // Done: the linked suggestion is implemented (resolved) with the benefit achieved, and its submitter told.
        var done = await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/improvement-items/{id}/transitions",
            new { status = "Done", benefitAchieved = new { en = "Twenty visitor spaces are now marked." } });
        Assert.Equal("Done", (string)done["status"]!);
        Assert.NotNull(done["completedAt"]);
        var suggestion = await requester.SendOkAsync(HttpMethod.Get, $"/api/v1/customer-voice/{parking}");
        Assert.Equal(("Implemented", "Resolved"), ((string)suggestion["review"]!, (string)suggestion["state"]!));
        Assert.Equal("Twenty visitor spaces are now marked.", (string)suggestion["reviewFeedback"]!);
        Assert.NotEqual("Resolved", (string)(await requester.SendOkAsync(HttpMethod.Get, $"/api/v1/customer-voice/{complaint}"))["state"]!);
        await _factory.DeliverNotificationsAsync(tenant);
        Assert.Contains("suggestion.reviewed", (await requester.InboxAsync()).Events());

        // A change linked to the second item, closed as successful, implements its suggestion too.
        var change = (await lead.SendOkAsync(HttpMethod.Post, "/api/v1/changes", new
        {
            kind = "Normal", title = "Install entrance signs", plannedStart = DateTimeOffset.UtcNow.AddDays(1), plannedEnd = DateTimeOffset.UtcNow.AddDays(1).AddHours(2),
            implementationPlan = "Put up the signs.", backoutPlan = "Take them down.",
        }, HttpStatusCode.Created));
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/improvement-items/{second.Id()}/links", new { number = (string)change["number"]! });
        Assert.Equal(HttpStatusCode.Conflict, (await lead.SendAsync(HttpMethod.Post, $"/api/v1/improvement-items/{second.Id()}/links", new { ticketId = change.Id() })).StatusCode);
        await database.ExecuteAsOwnerAsync("UPDATE tickets SET state = 'Resolved', resolved_at = now() WHERE id = @id", ("id", change.Id()));
        await database.ExecuteAsOwnerAsync("UPDATE changes SET phase = 'Implementation' WHERE ticket_id = @id", ("id", change.Id()));
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/changes/{change.Id()}/review", new { outcome = "Successful" });
        var signsNow = await requester.SendOkAsync(HttpMethod.Get, $"/api/v1/customer-voice/{signs}");
        Assert.Equal("Implemented", (string)signsNow["review"]!);
        Assert.Equal("لافتات المدخل", (string)signsNow["reviewFeedback"]!);

        // Exports: CSV and Excel for improvement.read, a PDF made by the worker.
        using var csv = await agent.SendAsync(HttpMethod.Get, "/api/v1/improvement-items/export?format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var text = await csv.Content.ReadAsStringAsync(Ct);
        Assert.Contains("CSI-000001", text, StringComparison.Ordinal);
        Assert.Contains("Done", text, StringComparison.Ordinal);
        using var xlsx = await agent.SendAsync(HttpMethod.Get, "/api/v1/improvement-items/export?format=xlsx");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
        var pdf = await lead.SendOkAsync(HttpMethod.Post, "/api/v1/improvement-items/exports", new { language = "ar" }, HttpStatusCode.Accepted);
        await using (var db = TestData.AppContext(database, tenant))
        {
            var export = await db.DocumentExports.AsNoTracking().SingleAsync(e => e.Id == Guid.Parse((string)pdf["id"]!), Ct);
            Assert.Equal(Data.Branding.ExportKind.ImprovementRegister, export.Kind);
            var sheet = Zelvo.Tickets.Reports.RegisterSheet.Read(export.Parameters)!;

            // Leave nothing pending for other tests' export jobs, which run across every tenant.
            await db.DocumentExports.Where(e => e.Id == export.Id).ExecuteDeleteAsync(Ct);
            Assert.Equal(2, sheet.Rows.Count);
            Assert.Equal("منجز", sheet.Rows[0].Status);
            var html = Zelvo.Tickets.Reports.RegisterDocument.Html(Data.Branding.BrandingValue.Default, new Data.Localization.LocalizedText("Org", "جهة"), null, sheet, "ar", null);
            Assert.Contains("dir=\"rtl\"", html, StringComparison.Ordinal);
            Assert.Contains("CSI-000002", html, StringComparison.Ordinal);

            foreach (var action in new[] { "improvement.item.created", "improvement.item.status-changed", "improvement.submitter-told", "improvement.item.linked", "improvement.register.exported" })
            {
                Assert.True(await db.AuditEvents.AnyAsync(e => e.Action == action, Ct), action);
            }
        }

        // The improvement dashboard: register figures for the whole tenant.
        var report = await admin.SendOkAsync(HttpMethod.Get, "/api/v1/reports/improvement");
        Assert.Equal(2, (int)report["register"]!["total"]!);
        Assert.Equal(1, (int)report["register"]!["done"]!);
    }

    [Fact]
    public async Task Owners_are_told_once_when_an_item_is_due_and_once_when_it_is_overdue()
    {
        // Task M4 (decision 22): improvement.due within 7 days of the target date, improvement.overdue after it.
        var tenant = await database.CreateTenantAsync("m4due");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var ownerUser = await database.CreateUserAsync(tenant, BuiltInRoles.TeamLead);
        var leadUser = await database.CreateUserAsync(tenant, BuiltInRoles.TeamLead);
        var memberUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        var group = await admin.GroupAsync("Improvement team", leadUser, memberUser);
        await database.ExecuteAsOwnerAsync("UPDATE support_group_members SET is_lead = true WHERE user_id = @u", ("u", leadUser.Id));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        string Day(int days) => today.AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        async Task<Guid> ItemAsync(string title, int days, Guid? ownerId, Guid? ownerGroupId) =>
            (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/improvement-items",
                new { title = new { en = title }, targetDate = Day(days), ownerId, ownerGroupId }, HttpStatusCode.Created)).Id();

        var due = await ItemAsync("Shorter forms", 3, ownerUser.Id, group);
        var overdue = await ItemAsync("Signs at the entrance", -2, null, group);
        await ItemAsync("Later work", 30, ownerUser.Id, null);
        var done = await ItemAsync("Delivered work", -5, ownerUser.Id, null);
        await database.ExecuteAsOwnerAsync("UPDATE improvement_items SET status = 'Done', completed_at = now() WHERE id = @i", ("i", done));

        var jobs = _factory.Services.GetRequiredService<ImprovementJobs>();
        Assert.Equal(2, await jobs.RunTenantAsync(tenant.Id, tenant.Slug, today, Ct));
        Assert.Equal(0, await jobs.RunTenantAsync(tenant.Id, tenant.Slug, today, Ct));

        await using (var db = TestData.AppContext(database, tenant))
        {
            var sent = await db.Notifications.AsNoTracking().Where(n => n.EventType.StartsWith("improvement."))
                .Select(n => new { n.EventType, n.RecipientId }).ToListAsync(Ct);
            // The owner, else the owner group's team leads (never its other members).
            Assert.Equal(2, sent.Count);
            Assert.Contains(sent, n => n.EventType == "improvement.due" && n.RecipientId == ownerUser.Id);
            Assert.Contains(sent, n => n.EventType == "improvement.overdue" && n.RecipientId == leadUser.Id);
            Assert.DoesNotContain(sent, n => n.RecipientId == memberUser.Id);
            Assert.Equal(2, await db.AuditEvents.CountAsync(e => e.Action == "improvement.item.due-alerted" || e.Action == "improvement.item.overdue-alerted", Ct));
        }

        // Once its date has passed, the item due earlier is told it is overdue; a new target date is told again.
        Assert.Equal(1, await jobs.RunTenantAsync(tenant.Id, tenant.Slug, today.AddDays(4), Ct));
        await admin.SendOkAsync(HttpMethod.Patch, $"/api/v1/improvement-items/{overdue}", new { targetDate = Day(5) });
        Assert.Equal(1, await jobs.RunTenantAsync(tenant.Id, tenant.Slug, today, Ct));
        await using var check = TestData.AppContext(database, tenant);
        Assert.Equal(2, await check.Notifications.CountAsync(n => n.EventType == "improvement.due", Ct));
        Assert.Equal(2, await check.Notifications.CountAsync(n => n.EventType == "improvement.overdue", Ct));
        Assert.True(await check.Notifications.AnyAsync(n => n.EventType == "improvement.overdue" && n.LinkPath == $"/improvement/{due}", Ct));
    }

}
