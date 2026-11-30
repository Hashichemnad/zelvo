using System.Net;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Api.Settings;
using Zelvo.Api.StatusPage;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Directory;
using Zelvo.Data.Identity;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Tests;

/// <summary>The public status page (module 26, task N3): components, suggestions, notices, the public summary and feed, and the portal's outage notice, against PostgreSQL.</summary>
public sealed class StatusPageTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private sealed record SetUp(HttpClient Admin, HttpClient Visitor, Zelvo.Data.Tenancy.Tenant Tenant, Guid Server, Guid Service, Guid Component) : IDisposable
    {
        public void Dispose()
        {
            Admin.Dispose();
            Visitor.Dispose();
        }
    }

    private async Task<SetUp> SetUpAsync(string prefix, bool enabled = true)
    {
        var tenant = await database.CreateTenantAsync(prefix);
        var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var classes = await admin.StandardClassesAsync();
        var types = await admin.TypesAsync();
        var server = await admin.ItemAsync(classes["server"], $"srv-{prefix}-01", new { hostName = $"srv-{prefix}-01" });
        var service = await admin.ItemAsync(classes["business-service"], "Online payments");
        await admin.RelateAsync(service, types["depends-on"], server);

        // Only business services and applications can be components.
        var refused = await admin.SendAsync(HttpMethod.Post, "/api/v1/status-page/components", new { configurationItemId = server });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var component = Guid.Parse((string)(await admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-page/components", new
        {
            configurationItemId = service,
            name = new { en = "Online payments", ar = "المدفوعات الإلكترونية" },
            description = new { en = "Paying fees online.", ar = "دفع الرسوم إلكترونيًا." },
            group = new { en = "Customer services", ar = "خدمات المتعاملين" },
        }, HttpStatusCode.Created))["id"]!);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.SendAsync(HttpMethod.Post, "/api/v1/status-page/components", new { configurationItemId = service })).StatusCode);
        if (enabled)
        {
            await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/status-page", new { enabled = true });
        }

        return new SetUp(admin, _factory.ForTenant(tenant), tenant, server, service, component);
    }

    private async Task<Guid> MajorIncidentAsync(SetUp setUp, int priority, Guid? item, Guid? categoryId = null, Guid? requesterId = null)
    {
        await using var db = TestData.AppContext(database, setUp.Tenant);
        var requester = requesterId ?? await db.Users.Where(u => u.Status == UserStatus.Active).Select(u => u.Id).FirstAsync(Ct);
        var group = new SupportGroup { Name = new LocalizedText($"Service desk {Guid.NewGuid():N}"[..20], null) };
        db.SupportGroups.Add(group);
        var sequence = await db.Tickets.CountAsync(t => t.Type == TicketType.Incident, Ct) + 1;
        var ticket = new Ticket
        {
            Type = TicketType.Incident, Number = $"INC-9{sequence:00000}", Sequence = 900_000 + sequence, Title = "Payments are failing for everyone", Channel = TicketChannel.Portal,
            RequesterId = requester, State = TicketState.InProgress, CategoryId = categoryId, GroupId = group.Id,
        };
        ticket.Incident = new Incident { TicketId = ticket.Id, Impact = 1, Urgency = priority, Priority = priority, IsMajor = true, MajorDeclaredAt = DateTimeOffset.UtcNow };
        db.Tickets.Add(ticket);
        if (item is { } id)
        {
            db.TicketConfigurationItems.Add(new TicketConfigurationItem { TicketId = ticket.Id, ConfigurationItemId = id });
        }

        await db.SaveChangesAsync(Ct);
        return ticket.Id;
    }

    private async Task SetStateAsync(SetUp setUp, Guid ticketId, TicketState state)
    {
        await using var db = TestData.AppContext(database, setUp.Tenant);
        var ticket = await db.Tickets.SingleAsync(t => t.Id == ticketId, Ct);
        ticket.State = state;
        await db.SaveChangesAsync(Ct);
    }

    private static async Task<JsonObject> ComponentAsync(SetUp setUp) =>
        (JsonObject)(await setUp.Admin.ArrayAsync("/api/v1/status-page/components")).Single(c => (string?)c!["id"] == setUp.Component.ToString())!;

    private Task<StatusJobRun?> JobAsync(SetUp setUp, DateTimeOffset? now = null) =>
        _factory.Services.GetRequiredService<StatusPageJobs>().RunTenantAsync(setUp.Tenant.Id, setUp.Tenant.Slug, now ?? DateTimeOffset.UtcNow, Ct);

    [Fact]
    public async Task Major_incidents_suggest_a_status_that_a_person_publishes_or_dismisses_and_automatic_publishing_skips_the_person()
    {
        using var setUp = await SetUpAsync("n3sug");
        var major = await MajorIncidentAsync(setUp, 1, setUp.Server);

        // The incident is on the server; the business service depends on it, so its component is touched.
        await setUp.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-page/refresh");
        var component = await ComponentAsync(setUp);
        Assert.Equal(("Operational", "MajorOutage", major.ToString()), ((string?)component["status"], (string?)component["suggestion"]!["status"], (string?)component["suggestion"]!["ticketId"]));
        // Nothing is published until a person accepts it.
        Assert.Equal("Operational", (string?)(await setUp.Visitor.SendOkAsync(HttpMethod.Get, "/api/v1/public/status"))["overall"]);
        await setUp.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/status-page/components/{setUp.Component}/suggestion", new { accept = true });
        var summary = await setUp.Visitor.SendOkAsync(HttpMethod.Get, "/api/v1/public/status");
        Assert.Equal("MajorOutage", (string?)summary["overall"]);
        var shown = summary["groups"]![0]!;
        Assert.Equal(("Customer services", "المدفوعات الإلكترونية", "MajorOutage"),
            ((string?)shown["name"]!["en"], (string?)shown["components"]![0]!["name"]!["ar"], (string?)shown["components"]![0]!["status"]));
        // No personal data or internal details reach visitors.
        Assert.DoesNotContain("Payments are failing", summary.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("@", summary.ToJsonString(), StringComparison.Ordinal);

        // The incident is resolved: Zelvo suggests operational again; dismissed, it is not suggested again.
        await SetStateAsync(setUp, major, TicketState.Resolved);
        await JobAsync(setUp);
        Assert.Equal("Operational", (string?)(await ComponentAsync(setUp))["suggestion"]!["status"]);
        await setUp.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/status-page/components/{setUp.Component}/suggestion", new { accept = false });
        await JobAsync(setUp);
        component = await ComponentAsync(setUp);
        Assert.Equal(("MajorOutage", true), ((string?)component["status"], component["suggestion"] is null));
        Assert.Equal(HttpStatusCode.Conflict, (await setUp.Admin.SendAsync(HttpMethod.Post, $"/api/v1/status-page/components/{setUp.Component}/suggestion", new { accept = true })).StatusCode);

        // A person publishes a status directly.
        var etag = (string)component["etag"]!;
        using var publish = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/status-page/components/{setUp.Component}/status") { Content = System.Net.Http.Json.JsonContent.Create(new { status = "Operational" }) };
        publish.Headers.TryAddWithoutValidation("If-Match", etag);
        Assert.Equal(HttpStatusCode.OK, (await setUp.Admin.SendAsync(publish, Ct)).StatusCode);

        // With automatic publishing, Zelvo publishes a new P2 incident's partial outage itself.
        await setUp.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/status-page", new { enabled = true, automaticPublishing = true });
        await MajorIncidentAsync(setUp, 2, setUp.Server);
        Assert.Equal(1, (await JobAsync(setUp))!.Published);
        component = await ComponentAsync(setUp);
        Assert.Equal(("PartialOutage", true), ((string?)component["status"], component["suggestion"] is null));

        var audit = await database.AuditAsync(setUp.Tenant);
        Assert.Contains(audit, e => e.Action == "statuspage.suggestion-accepted");
        Assert.Contains(audit, e => e.Action == "statuspage.suggestion-dismissed");
        Assert.Contains(audit, e => e.Action == "statuspage.status-published");
    }

    [Fact]
    public async Task Status_incidents_and_maintenance_set_their_components_and_reach_the_public_page_and_feed()
    {
        using var setUp = await SetUpAsync("n3inc");
        var created = await setUp.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-incidents", new
        {
            title = new { en = "Online payments unavailable", ar = "تعذّر الدفع الإلكتروني" },
            body = new { en = "We are looking into it.", ar = "نعمل على التحقق من المشكلة." },
            impact = "MajorOutage",
            componentIds = new[] { setUp.Component },
        }, HttpStatusCode.Created);
        var id = (string)created["id"]!;
        Assert.Equal("MajorOutage", (string?)(await ComponentAsync(setUp))["status"]);

        var summary = await setUp.Visitor.SendOkAsync(HttpMethod.Get, "/api/v1/public/status");
        var active = summary["active"]!.AsArray().Single()!;
        Assert.Equal(("Investigating", "نعمل على التحقق من المشكلة."), ((string?)active["state"], (string?)active["updates"]![0]!["body"]!["ar"]));

        var feed = await setUp.Visitor.GetAsync(new Uri("/api/v1/public/status/feed?lang=ar", UriKind.Relative), Ct);
        Assert.Equal("application/atom+xml", feed.Content.Headers.ContentType?.MediaType);
        var atom = XDocument.Parse(await feed.Content.ReadAsStringAsync(Ct));
        XNamespace ns = "http://www.w3.org/2005/Atom";
        Assert.Equal("ar", (string?)atom.Root!.Attribute(XNamespace.Xml + "lang"));
        Assert.Contains(atom.Root.Elements(ns + "entry"), e => ((string?)e.Element(ns + "title"))!.StartsWith("تعذّر الدفع الإلكتروني", StringComparison.Ordinal));

        await setUp.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/status-incidents/{id}/updates", new { state = "Resolved", body = new { en = "Payments work again." } }, HttpStatusCode.Created);
        Assert.Equal("Operational", (string?)(await ComponentAsync(setUp))["status"]);
        summary = await setUp.Visitor.SendOkAsync(HttpMethod.Get, "/api/v1/public/status");
        Assert.Empty(summary["active"]!.AsArray());
        Assert.Equal(id, (string?)summary["history"]![0]!["id"]);
        Assert.Contains(summary["groups"]![0]!["components"]![0]!["days"]!.AsArray(), d => (string?)d!["status"] == "MajorOutage");
        // A maintenance state does not fit an incident.
        Assert.Equal(HttpStatusCode.BadRequest, (await setUp.Admin.SendAsync(HttpMethod.Post, $"/api/v1/status-incidents/{id}/updates", new { state = "Completed", body = new { en = "x" } })).StatusCode);

        // Planned maintenance starts and ends at its planned times.
        var now = DateTimeOffset.UtcNow;
        var maintenance = (string)(await setUp.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-incidents", new
        {
            kind = "Maintenance",
            title = new { en = "Payment gateway upgrade", ar = "ترقية بوابة الدفع" },
            body = new { en = "The gateway will be upgraded." },
            componentIds = new[] { setUp.Component },
            scheduledStart = now.AddMinutes(30),
            scheduledEnd = now.AddHours(2),
        }, HttpStatusCode.Created))["id"]!;
        Assert.Equal("Payment gateway upgrade", (string?)(await setUp.Visitor.SendOkAsync(HttpMethod.Get, "/api/v1/public/status"))["upcoming"]![0]!["title"]!["en"]);
        var run = await JobAsync(setUp, now.AddMinutes(31));
        Assert.Equal(1, run!.Started);
        Assert.Equal("Maintenance", (string?)(await ComponentAsync(setUp))["status"]);
        Assert.Equal(1, (await JobAsync(setUp, now.AddHours(3)))!.Completed);
        var done = await setUp.Admin.SendOkAsync(HttpMethod.Get, $"/api/v1/status-incidents/{maintenance}");
        Assert.Equal(("Completed", "اكتملت أعمال الصيانة المجدولة."), ((string?)done["state"], (string?)done["updates"]![0]!["body"]!["ar"]));
        Assert.Equal("Operational", (string?)(await ComponentAsync(setUp))["status"]);

        // Off, the page is not shown.
        await setUp.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/status-page", new { enabled = false });
        var off = await setUp.Visitor.GetAsync(new Uri("/api/v1/public/status", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
        Assert.Equal("urn:zelvo:problem:status-page-off", (string?)(await off.JsonAsync())["type"]);
        // A host must be a verified custom domain.
        Assert.Equal(HttpStatusCode.BadRequest, (await setUp.Admin.SendAsync(HttpMethod.Put, "/api/v1/settings/status-page", new { enabled = true, host = "status.example.test" })).StatusCode);
    }

    [Fact]
    public async Task Major_incident_updates_for_requesters_can_be_posted_to_the_status_page_too()
    {
        using var setUp = await SetUpAsync("n3maj");
        var major = await MajorIncidentAsync(setUp, 1, setUp.Server);
        var notice = await setUp.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-incidents", new
        {
            title = new { en = "Payments unavailable" }, body = new { en = "Investigating." }, ticketId = major,
        }, HttpStatusCode.Created);
        // Its components default to those the incident's items touch.
        Assert.Equal(setUp.Component.ToString(), (string?)notice["components"]![0]!["id"]);
        Assert.Equal("PartialOutage", (string?)(await ComponentAsync(setUp))["status"]);

        await setUp.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/incidents/{major}/updates",
            new { en = "A fix is being deployed.", ar = "جارٍ تطبيق الإصلاح.", audience = "Requesters", statusPage = true }, HttpStatusCode.Created);
        await setUp.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/incidents/{major}/updates", new { en = "Internal only.", audience = "Internal", statusPage = true }, HttpStatusCode.Created);
        var updates = (await setUp.Admin.SendOkAsync(HttpMethod.Get, $"/api/v1/status-incidents/{notice["id"]}"))["updates"]!.AsArray();
        Assert.Equal(2, updates.Count);
        Assert.Equal(("جارٍ تطبيق الإصلاح.", true), ((string?)updates[0]!["body"]!["ar"], (bool)updates[0]!["fromMajorIncident"]!));
        Assert.Single(await setUp.Admin.ArrayAsync($"/api/v1/status-incidents?ticketId={major}"));
    }

    [Fact]
    public async Task The_portal_shows_matching_outages_and_people_join_the_major_incident_once()
    {
        using var setUp = await SetUpAsync("n3por");
        Guid it, email, other;
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            var root = new Category { Name = new LocalizedText("IT", "تقنية المعلومات") };
            var child = new Category { Name = new LocalizedText("Email", "البريد"), ParentId = root.Id, Depth = 2 };
            var unrelated = new Category { Name = new LocalizedText("Facilities", "المرافق") };
            db.Categories.AddRange(root, child, unrelated);
            await db.SaveChangesAsync(Ct);
            (it, email, other) = (root.Id, child.Id, unrelated.Id);
        }

        var major = await MajorIncidentAsync(setUp, 1, setUp.Server, it);
        var requester = await database.CreateUserAsync(setUp.Tenant, BuiltInRoles.Requester);
        using var person = _factory.ForTenant(setUp.Tenant).As(requester);
        var notice = (string)(await setUp.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/status-incidents", new
        {
            title = new { en = "Email delayed", ar = "تأخر البريد" }, body = new { en = "We are on it." }, ticketId = major,
        }, HttpStatusCode.Created))["id"]!;

        var visitorView = (await setUp.Visitor.ArrayAsync("/api/v1/portal/outages")).Single()!;
        Assert.Equal(("Email delayed", false), ((string?)visitorView["title"]!["en"], (bool)visitorView["canJoin"]!));
        // A category below the outage's matches; one elsewhere in the tree does not; so does an item its fault reaches.
        Assert.Single(await person.ArrayAsync($"/api/v1/portal/outages?categoryId={email}"));
        Assert.Empty(await person.ArrayAsync($"/api/v1/portal/outages?categoryId={other}"));
        Assert.Single(await person.ArrayAsync($"/api/v1/portal/outages?configurationItemId={setUp.Service}"));
        Assert.True((bool)(await person.ArrayAsync("/api/v1/portal/outages")).Single()!["canJoin"]!);

        var joined = await person.SendOkAsync(HttpMethod.Post, $"/api/v1/portal/outages/{notice}/affected", null, HttpStatusCode.Created);
        var again = await person.SendOkAsync(HttpMethod.Post, $"/api/v1/portal/outages/{notice}/affected");
        Assert.Equal(((string?)joined["number"], false), ((string?)again["number"], (bool)again["created"]!));
        Assert.Equal((string?)joined["number"], (string?)(await person.ArrayAsync("/api/v1/portal/outages")).Single()!["joinedNumber"]);
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            var child = await db.Tickets.Include(t => t.Incident).SingleAsync(t => t.Number == (string)joined["number"]!, Ct);
            var parent = await db.Tickets.SingleAsync(t => t.Id == major, Ct);
            Assert.Equal((major, parent.GroupId, it, 1, requester.Id), (child.ParentId!.Value, child.GroupId, child.CategoryId!.Value, child.Incident!.Priority, child.RequesterId));
        }

        // The virtual agent names the outage first in the chat's language.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<Zelvo.Data.Tenancy.ITenantContext>().SetTenant(setUp.Tenant.Id, setUp.Tenant.Slug);
            var text = await StatusPagePublicEndpoints.AssistantNoticeAsync(
                scope.ServiceProvider.GetRequiredService<Zelvo.Data.ZelvoDbContext>(), scope.ServiceProvider.GetRequiredService<TenantSettingsStore>(), LocalizedText.Arabic, Ct);
            Assert.Contains("تأخر البريد", text, StringComparison.Ordinal);
        }

        // Over, the outage is not shown and cannot be joined.
        await setUp.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/status-incidents/{notice}/updates", new { state = "Resolved", body = new { en = "Fixed." } }, HttpStatusCode.Created);
        Assert.Empty(await person.ArrayAsync("/api/v1/portal/outages"));
        Assert.Equal(HttpStatusCode.Conflict, (await person.SendAsync(HttpMethod.Post, $"/api/v1/portal/outages/{notice}/affected")).StatusCode);
        Assert.Contains(await database.AuditAsync(setUp.Tenant), e => e.Action == "statuspage.affected-too");
    }

    [Fact]
    public async Task Only_holders_of_statuspage_manage_change_the_page()
    {
        using var setUp = await SetUpAsync("n3acc", enabled: false);
        using var agent = await _factory.ForTenant(setUp.Tenant).SignedInAsync(database, setUp.Tenant, BuiltInRoles.Agent);
        using var lead = await _factory.ForTenant(setUp.Tenant).SignedInAsync(database, setUp.Tenant, BuiltInRoles.TeamLead);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync(new Uri("/api/v1/status-page/components", UriKind.Relative), Ct)).StatusCode);
        Assert.Single(await lead.ArrayAsync("/api/v1/status-page/components"));
        // While the page is off, the portal shows no outages.
        Assert.Empty(await setUp.Visitor.ArrayAsync("/api/v1/portal/outages"));
        await using var db = TestData.AppContext(database, setUp.Tenant);
        Assert.Equal(ComponentStatus.Operational, (await db.StatusComponents.SingleAsync(Ct)).Status);
    }
}
