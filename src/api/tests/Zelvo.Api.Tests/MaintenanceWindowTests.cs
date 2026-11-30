using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Api.Events;
using Zelvo.Data.Changes;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Connectors;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Tests;

/// <summary>Maintenance windows (module 22, task N2): suppression in change and manual windows, release when they end, against PostgreSQL.</summary>
public sealed class MaintenanceWindowTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private sealed record SetUp(HttpClient Admin, HttpClient Tool, Guid Source, Zelvo.Data.Tenancy.Tenant Tenant, Guid Server, Guid App, Guid Service) : IDisposable
    {
        public void Dispose()
        {
            Admin.Dispose();
            Tool.Dispose();
        }
    }

    private async Task<SetUp> SetUpAsync(string prefix)
    {
        var tenant = await database.CreateTenantAsync(prefix);
        var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var source = Guid.Parse((string)(await admin.SendOkAsync(HttpMethod.Post, "/api/v1/monitoring/sources", new { name = "Ops API", format = "Api", createRule = false }, HttpStatusCode.Created))["source"]!["id"]!);
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/event-rules", new { name = new { en = "Everything", ar = "الكل" }, action = "CreateIncident" }, HttpStatusCode.Created);
        var (key, _) = await admin.CreateApiKeyAsync(BuiltInRoles.TenantAdmin, "events.write");
        var tool = _factory.CreateClient();
        tool.DefaultRequestHeaders.Add("X-Zelvo-Tenant", tenant.Slug);
        tool.DefaultRequestHeaders.Add("X-Api-Key", key);
        var classes = await admin.StandardClassesAsync();
        var types = await admin.TypesAsync();
        var server = await admin.ItemAsync(classes["server"], "srv-maint-01", new { hostName = "srv-maint-01" });
        var app = await admin.ItemAsync(classes["server"], "app-maint-01", new { hostName = "app-maint-01" });
        var service = await admin.ItemAsync(classes["business-service"], "Online payments");
        await admin.RelateAsync(app, types["runs-on"], server);
        await admin.RelateAsync(service, types["depends-on"], app);
        return new SetUp(admin, tool, source, tenant, server, app, service);
    }

    private static async Task<JsonObject> FireAsync(HttpClient tool, Guid source, string key, string host, string status = "firing") =>
        await tool.SendOkAsync(HttpMethod.Post, "/api/v1/events/alerts", new JsonObject
        {
            ["sourceId"] = source.ToString(),
            ["alerts"] = new JsonArray(new JsonObject { ["key"] = key, ["status"] = status, ["summary"] = $"{key} on {host}", ["severity"] = "critical", ["host"] = host }),
        }, HttpStatusCode.Accepted);

    private async Task<Guid> ChangeAsync(SetUp setUp, ChangePhase phase, TicketState state, DateTimeOffset start, DateTimeOffset end, params Guid[] items)
    {
        await using var db = TestData.AppContext(database, setUp.Tenant);
        var requester = await db.Users.Where(u => u.Status == UserStatus.Active).Select(u => u.Id).FirstAsync(Ct);
        var sequence = await db.Tickets.CountAsync(t => t.Type == TicketType.Change, Ct) + 1;
        var ticket = new Ticket
        {
            Type = TicketType.Change, Number = $"CHG-{sequence:000000}", Sequence = sequence, Title = "Patch the servers", Channel = TicketChannel.Portal, RequesterId = requester, State = state,
        };
        ticket.Change = new ChangeRecord { TicketId = ticket.Id, Kind = ChangeKind.Normal, Phase = phase, PlannedStart = start, PlannedEnd = end };
        db.Tickets.Add(ticket);
        foreach (var item in items)
        {
            db.TicketConfigurationItems.Add(new TicketConfigurationItem { TicketId = ticket.Id, ConfigurationItemId = item });
        }

        await db.SaveChangesAsync(Ct);
        return ticket.Id;
    }

    /// <summary>
    /// Runs the tenant's event job. The job answers null while another session holds the tenant's advisory lock
    /// (seen in CI on a busy shared database), so it is tried again for up to ten seconds before giving up.
    /// </summary>
    private async Task<EventJobRun?> JobAsync(SetUp setUp)
    {
        var jobs = _factory.Services.GetRequiredService<EventJobs>();
        for (var attempt = 0; ; attempt++)
        {
            var run = await jobs.RunTenantAsync(setUp.Tenant.Id, setUp.Tenant.Slug, DateTimeOffset.UtcNow, cleanUp: false, Ct);
            if (run is not null || attempt == 40)
            {
                return run;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), Ct);
        }
    }

    [Fact]
    public async Task Alerts_on_what_a_scheduled_change_touches_are_suppressed_and_handled_by_the_rules_when_its_window_ends()
    {
        using var setUp = await SetUpAsync("n2chg");
        var now = DateTimeOffset.UtcNow;
        var change = await ChangeAsync(setUp, ChangePhase.Scheduled, TicketState.Assigned, now.AddMinutes(-10), now.AddHours(1), setUp.Server);

        // The app runs on the server under change: covered through G1's impact traversal.
        var outcome = await FireAsync(setUp.Tool, setUp.Source, "app-down", "app-maint-01");
        Assert.Equal((1, 0), ((int)outcome["suppressed"]!, (int)outcome["incidents"]!));
        // A host the change does not touch raises an incident as usual.
        Assert.Equal(1, (int)(await FireAsync(setUp.Tool, setUp.Source, "other", "elsewhere-01"))["incidents"]!);
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            var alert = await db.MonitoringAlerts.SingleAsync(a => a.Key == "app-down", Ct);
            Assert.Equal((AlertState.Suppressed, change, (Guid?)null), (alert.State, alert.SuppressedByChangeId!.Value, alert.TicketId));
            Assert.Equal(AlertGroupOutcome.Suppressed, (await db.AlertGroups.SingleAsync(g => g.Id == alert.GroupId, Ct)).Outcome);
        }

        var console = (await setUp.Admin.SendOkAsync(HttpMethod.Get, "/api/v1/alert-groups"))["items"]!.AsArray();
        var suppressed = console.Single(g => (string?)g!["outcome"] == "Suppressed")!;
        Assert.Equal(change.ToString(), (string?)suppressed["windows"]![0]!["changeId"]);
        var windows = await setUp.Admin.ArrayAsync("/api/v1/maintenance-windows");
        Assert.Contains(windows, w => (string?)w!["changeId"] == change.ToString() && (bool)w["active"]!);
        Assert.Contains(await setUp.Admin.ArrayAsync($"/api/v1/cmdb/items/{setUp.App}/maintenance-windows"), w => (string?)w!["changeId"] == change.ToString());

        // While the window lasts nothing happens; when it has ended the still firing alert meets the rules.
        Assert.NotNull(await JobAsync(setUp));
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            Assert.Equal(AlertState.Suppressed, (await db.MonitoringAlerts.SingleAsync(a => a.Key == "app-down", Ct)).State);
            var record = await db.Changes.SingleAsync(c => c.TicketId == change, Ct);
            record.PlannedEnd = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync(Ct);
        }

        await JobAsync(setUp);
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            var alert = await db.MonitoringAlerts.SingleAsync(a => a.Key == "app-down", Ct);
            Assert.Equal(AlertState.Firing, alert.State);
            Assert.NotNull(alert.TicketId);
            Assert.Equal(AlertGroupState.Cleared, (await db.AlertGroups.SingleAsync(g => g.Outcome == AlertGroupOutcome.Suppressed, Ct)).State);
            Assert.True(await db.AuditEvents.AnyAsync(a => a.Action == "events.alert-released", Ct));
        }
    }

    [Fact]
    public async Task A_manual_window_on_a_business_service_covers_what_it_runs_on_and_only_managers_add_one()
    {
        using var setUp = await SetUpAsync("n2man");
        var agent = await database.CreateUserAsync(setUp.Tenant, BuiltInRoles.Agent);
        using var agentClient = _factory.ForTenant(setUp.Tenant).As(agent);
        var body = new
        {
            title = new { en = "Payments upgrade", ar = "ترقية المدفوعات" }, reason = "Vendor upgrade",
            startsAt = DateTimeOffset.UtcNow.AddMinutes(-5), endsAt = DateTimeOffset.UtcNow.AddHours(2), configurationItemIds = new[] { setUp.Service },
        };
        using (var refused = await agentClient.SendAsync(HttpMethod.Post, "/api/v1/maintenance-windows", body))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        // Team leads are change managers.
        var lead = await database.CreateUserAsync(setUp.Tenant, BuiltInRoles.TeamLead);
        using var leadClient = _factory.ForTenant(setUp.Tenant).As(lead);
        var window = Guid.Parse((string)(await leadClient.SendOkAsync(HttpMethod.Post, "/api/v1/maintenance-windows", body, HttpStatusCode.Created))["id"]!);
        using (var bad = await leadClient.SendAsync(HttpMethod.Post, "/api/v1/maintenance-windows", new { title = new { en = "x" }, startsAt = DateTimeOffset.UtcNow, endsAt = DateTimeOffset.UtcNow.AddHours(-1) }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        // The server the service runs on (through the app) is covered.
        Assert.Equal(1, (int)(await FireAsync(setUp.Tool, setUp.Source, "disk", "srv-maint-01"))["suppressed"]!);
        // A repeat counts up and stays suppressed; clearing it never touches an incident.
        await FireAsync(setUp.Tool, setUp.Source, "disk", "srv-maint-01");
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            var alert = await db.MonitoringAlerts.SingleAsync(a => a.Key == "disk", Ct);
            Assert.Equal((AlertState.Suppressed, 2, window), (alert.State, alert.Count, alert.SuppressedByWindowId!.Value));
            Assert.Equal(0, await db.Notifications.CountAsync(n => n.EventType == "alert.group-opened", Ct));
            Assert.Equal(0, await db.Tickets.CountAsync(t => t.Type == TicketType.Incident, Ct));
        }

        // Removing the window hands the alert to the rules at the next run of the job.
        using (var removed = await leadClient.SendAsync(HttpMethod.Delete, $"/api/v1/maintenance-windows/{window}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }

        await JobAsync(setUp);
        await using (var db = TestData.AppContext(database, setUp.Tenant))
        {
            Assert.Equal(1, await db.Tickets.CountAsync(t => t.Type == TicketType.Incident, Ct));
        }
    }

    [Fact]
    public async Task A_change_that_ends_failed_lifts_the_suppression_at_once()
    {
        using var setUp = await SetUpAsync("n2fail");
        var now = DateTimeOffset.UtcNow;
        var change = await ChangeAsync(setUp, ChangePhase.Implementation, TicketState.Resolved, now.AddMinutes(-30), now.AddHours(1), setUp.App);
        Assert.Equal(1, (int)(await FireAsync(setUp.Tool, setUp.Source, "app-slow", "app-maint-01"))["suppressed"]!);

        using var get = await setUp.Admin.SendAsync(HttpMethod.Get, $"/api/v1/changes/{change}");
        using var review = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/changes/{change}/review") { Content = JsonContent.Create(new { outcome = "Failed", notes = "Rolled forward failed." }) };
        review.Headers.TryAddWithoutValidation("If-Match", get.Headers.ETag!.Tag);
        using (var reviewed = await setUp.Admin.SendAsync(review, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
        }

        await using var db = TestData.AppContext(database, setUp.Tenant);
        var alert = await db.MonitoringAlerts.SingleAsync(a => a.Key == "app-slow", Ct);
        Assert.Equal(AlertState.Firing, alert.State);
        Assert.NotNull(alert.TicketId);
    }
}
