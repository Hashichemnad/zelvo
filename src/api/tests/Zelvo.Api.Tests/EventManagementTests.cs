using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Api.Events;
using Zelvo.Data.Connectors;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Tests;

/// <summary>Event management (module 22, task N1): intake, deduplication, CI lookup, grouping, event rules, flapping, the console and retention, against PostgreSQL.</summary>
public sealed class EventManagementTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private static JsonObject Alert(string key, string summary, string host, string severity = "critical", string status = "firing", object? labels = null) => new()
    {
        ["key"] = key, ["status"] = status, ["summary"] = summary, ["severity"] = severity, ["host"] = host,
        ["labels"] = labels is null ? new JsonObject() : JsonSerializer.SerializeToNode(labels),
    };

    private async Task<(HttpClient Admin, HttpClient Tool, Guid Source, Zelvo.Data.Tenancy.Tenant Tenant)> SetUpAsync(string prefix)
    {
        var tenant = await database.CreateTenantAsync(prefix);
        var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var source = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/monitoring/sources", new { name = "Ops API", format = "Api", createRule = false }, HttpStatusCode.Created))["source"]!["id"]!;
        var (key, _) = await admin.CreateApiKeyAsync(BuiltInRoles.TenantAdmin, "events.write");
        var tool = _factory.CreateClient();
        tool.DefaultRequestHeaders.Add("X-Zelvo-Tenant", tenant.Slug);
        tool.DefaultRequestHeaders.Add("X-Api-Key", key);
        return (admin, tool, Guid.Parse((string)source!), tenant);
    }

    private static async Task<JsonObject> SendAsync(HttpClient tool, Guid source, params JsonObject[] alerts) =>
        await tool.SendOkAsync(HttpMethod.Post, "/api/v1/events/alerts", new JsonObject { ["sourceId"] = source.ToString(), ["alerts"] = new JsonArray([.. alerts]) }, HttpStatusCode.Accepted);

    [Fact]
    public async Task Related_alerts_are_grouped_by_CMDB_relationships_and_the_first_matching_rule_raises_one_incident_that_resolves_when_the_group_clears()
    {
        var (admin, tool, source, tenant) = await SetUpAsync("n1grp");
        using var _ = admin;
        using var __ = tool;
        var classes = await admin.StandardClassesAsync();
        var types = await admin.TypesAsync();
        var server = await admin.ItemAsync(classes["server"], "db-host-01", new { hostName = "db-host-01" });
        var ordersDb = await admin.ItemAsync(classes["server"], "orders-db", new { hostName = "orders-db.internal" });
        var app = await admin.ItemAsync(classes["application"], "orders-app");
        var unrelated = await admin.ItemAsync(classes["server"], "mail-01", new { hostName = "mail-01" });
        await admin.RelateAsync(ordersDb, types["runs-on"], server);
        await admin.RelateAsync(app, types["depends-on"], ordersDb);

        // Warnings are ignored; critical alerts on the orders platform raise a P1 that resolves itself.
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/event-rules", new
        {
            name = new { en = "Ignore warnings", ar = "تجاهل التحذيرات" }, action = "Ignore",
            conditions = new[] { new { field = "severity", op = "lte", value = (object)"Low" } },
        }, HttpStatusCode.Created);
        var rule = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/event-rules", new
        {
            name = new { en = "Critical alerts", ar = "التنبيهات الحرجة" }, action = "CreateIncident", priority = 1, closeOnClear = true,
            conditions = new object[] { new { field = "source", op = "in", value = new[] { source.ToString() } }, new { field = "severity", op = "gte", value = "High" } },
        }, HttpStatusCode.Created)).Id();
        using (var bad = await admin.SendAsync(HttpMethod.Post, "/api/v1/event-rules", new { name = new { en = "Bad" }, action = "Notify", conditions = new[] { new { field = "nope", op = "in", value = "x" } } }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        var first = await SendAsync(tool, source, Alert("disk-1", "Disk full on db-host-01", "db-host-01"));
        Assert.Equal((1, 1), ((int)first["created"]!, (int)first["incidents"]!));
        // The same key again counts up; a related item's alert joins the same group and incident.
        var again = await SendAsync(tool, source, Alert("disk-1", "Disk full on db-host-01", "db-host-01"), Alert("conn-1", "Orders DB refuses connections", "orders-db.internal"));
        Assert.Equal((1, 1, 0), ((int)again["created"]!, (int)again["updated"]!, (int)again["incidents"]!));
        // A low alert of an unrelated host is ignored by the first rule; an item nobody knows stays unlinked.
        await SendAsync(tool, source, Alert("mail-1", "Mail queue growing", "mail-01", "low"), Alert("x-1", "Unknown host slow", "ghost-99", "medium"));

        await using (var db = TestData.AppContext(database, tenant))
        {
            var groups = await db.AlertGroups.AsNoTracking().ToListAsync(Ct);
            Assert.Equal(3, groups.Count);
            var orders = groups.Single(g => g.TicketId != null);
            Assert.Equal((rule, AlertGroupOutcome.Incident, server, AlertSeverity.Critical), (orders.RuleId!.Value, orders.Outcome, orders.RootConfigurationItemId!.Value, orders.Severity));
            Assert.Equal(AlertGroupOutcome.Ignored, groups.Single(g => g.RootConfigurationItemId == unrelated).Outcome);
            Assert.Equal(AlertGroupOutcome.Unmatched, groups.Single(g => g.Host == "ghost-99").Outcome);
            var alerts = await db.MonitoringAlerts.AsNoTracking().ToListAsync(Ct);
            Assert.Equal(2, alerts.Single(a => a.Key == "disk-1").Count);
            Assert.Equal((CiMatch.Linked, ordersDb), (alerts.Single(a => a.Key == "conn-1").CiMatch, alerts.Single(a => a.Key == "conn-1").ConfigurationItemId!.Value));
            Assert.Equal(CiMatch.None, alerts.Single(a => a.Key == "x-1").CiMatch);
            var ticket = await db.Tickets.Include(t => t.Incident).SingleAsync(t => t.Id == orders.TicketId, Ct);
            Assert.Equal((TicketChannel.Monitoring, 1), (ticket.Channel, ticket.Incident!.Priority));
            Assert.Equal(2, await db.TicketConfigurationItems.CountAsync(l => l.TicketId == ticket.Id, Ct));
        }

        // The console lists open groups; acknowledging needs a note and the group's version.
        var console = (await admin.SendOkAsync(HttpMethod.Get, "/api/v1/alert-groups"))["items"]!.AsArray();
        Assert.Equal(3, console.Count);
        var orderGroup = console.Single(g => g!["ticket"] is not null)!;
        Assert.Equal(2, (int)orderGroup["alertCount"]!);
        using (var noNote = await admin.SendAsync(HttpMethod.Post, $"/api/v1/alert-groups/{orderGroup["id"]}/acknowledge", new { note = "" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noNote.StatusCode);
        }

        using var ack = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/alert-groups/{orderGroup["id"]}/acknowledge") { Content = System.Net.Http.Json.JsonContent.Create(new { note = "DBA on it" }) };
        ack.Headers.TryAddWithoutValidation("If-Match", (string)orderGroup["etag"]!);
        using (var acknowledged = await admin.SendAsync(ack, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, acknowledged.StatusCode);
        }

        var ticketId = Guid.Parse((string)orderGroup["ticket"]!["id"]!);
        var onIncident = await admin.ArrayAsync($"/api/v1/incidents/{ticketId}/alerts");
        Assert.Equal(("Acknowledged", 2), ((string?)onIncident.Single()!["group"]!["state"], onIncident.Single()!["alerts"]!.AsArray().Count));

        // Clearing one alert keeps the group open; clearing the last resolves the incident.
        await SendAsync(tool, source, Alert("disk-1", "Disk full on db-host-01", "db-host-01", status: "resolved"));
        await using (var db = TestData.AppContext(database, tenant))
        {
            Assert.NotEqual(TicketState.Resolved, (await db.Tickets.SingleAsync(t => t.Id == ticketId, Ct)).State);
        }

        await SendAsync(tool, source, Alert("conn-1", "Orders DB refuses connections", "orders-db.internal", status: "resolved"));
        await using (var db = TestData.AppContext(database, tenant))
        {
            Assert.Equal(TicketState.Resolved, (await db.Tickets.SingleAsync(t => t.Id == ticketId, Ct)).State);
            Assert.Equal(AlertGroupState.Cleared, (await db.AlertGroups.SingleAsync(g => g.TicketId == ticketId, Ct)).State);
            Assert.True(await db.AuditEvents.AnyAsync(a => a.Action == "events.group-cleared", Ct));
        }

        // Flapping: firing again within the period reopens the same alert, group and incident.
        var flap = await SendAsync(tool, source, Alert("conn-1", "Orders DB refuses connections", "orders-db.internal"));
        Assert.Equal((0, 1), ((int)flap["created"]!, (int)flap["updated"]!));
        await using (var db = TestData.AppContext(database, tenant))
        {
            Assert.Equal(TicketState.Reopened, (await db.Tickets.SingleAsync(t => t.Id == ticketId, Ct)).State);
            Assert.Equal(1, (await db.MonitoringAlerts.SingleAsync(a => a.Key == "conn-1", Ct)).FlapCount);
            Assert.Equal(AlertGroupState.Open, (await db.AlertGroups.SingleAsync(g => g.TicketId == ticketId, Ct)).State);
        }
    }

    [Fact]
    public async Task A_notify_rule_tells_its_recipients_and_the_events_api_needs_events_write_and_a_source_of_format_api()
    {
        var (admin, tool, source, tenant) = await SetUpAsync("n1ntf");
        using var _ = admin;
        using var __ = tool;
        var lead = await database.CreateUserAsync(tenant, BuiltInRoles.TeamLead);
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/event-rules", new
        {
            name = new { en = "Tell the lead", ar = "إبلاغ القائد" }, action = "Notify", recipients = new[] { $"user:{lead.Id}" },
            conditions = new object[] { new { field = "label.team", op = "eq", value = "payments" } },
        }, HttpStatusCode.Created);

        await SendAsync(tool, source, Alert("pay-1", "Payment gateway latency", "pay-01", "high", labels: new { team = "payments" }));
        await using (var db = TestData.AppContext(database, tenant))
        {
            var group = await db.AlertGroups.SingleAsync(Ct);
            Assert.Equal((AlertGroupOutcome.Notified, (Guid?)null), (group.Outcome, group.TicketId));
            var notification = await db.Notifications.SingleAsync(n => n.EventType == "alert.group-opened", Ct);
            Assert.Equal(lead.Id, notification.RecipientId);
        }

        // People and other permissions cannot send alerts; webhook sources cannot be named.
        using var person = _factory.ForTenant(tenant).As(lead);
        using (var refused = await person.SendAsync(HttpMethod.Post, "/api/v1/events/alerts", new { sourceId = source, alerts = new[] { Alert("a", "b", "c") } }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var webhook = Guid.Parse((string)(await admin.SendOkAsync(HttpMethod.Post, "/api/v1/monitoring/sources", new { name = "Prom", format = "Alertmanager" }, HttpStatusCode.Created))["source"]!["id"]!);
        using (var wrong = await tool.SendAsync(HttpMethod.Post, "/api/v1/events/alerts", new { sourceId = webhook, alerts = new[] { Alert("a", "b", "c") } }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }

        // A new webhook source gets its own rule that raises incidents, as E7 did.
        var rules = await admin.ArrayAsync("/api/v1/event-rules");
        Assert.Contains(rules, r => (string?)r!["action"] == "CreateIncident" && r!["conditions"]!.ToJsonString().Contains(webhook.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Email_alerts_wait_in_the_inbox_for_the_event_job_and_cleared_alerts_are_removed_after_90_days()
    {
        var (admin, tool, _, tenant) = await SetUpAsync("n1mail");
        using var a = admin;
        using var t = tool;
        var mapping = new AlertMapping
        {
            EmailRules = [new EmailAlertRule { Sender = "@monitor.example", SubjectPattern = @"^\[(?<severity>\w+)\] (?<summary>.+) on (?<host>[\w.-]+)$", ClearPattern = @"\bRECOVERED\b" }],
            Severities = new Dictionary<string, AlertLevel>(StringComparer.OrdinalIgnoreCase) { ["crit"] = new(1, 1) },
        };
        var fired = AlertNormaliser.ReadEmail(mapping, "alerts@monitor.example", "[crit] Ping lost on core-sw-01", "Packet loss 100 %");
        Assert.NotNull(fired);
        Assert.Equal(("Ping lost", "core-sw-01", false, AlertSeverity.Critical), (fired.Summary, fired.Host, fired.Cleared, IncomingAlert.SeverityOf(fired.Impact, fired.Urgency)));
        Assert.Null(AlertNormaliser.ReadEmail(mapping, "someone@else.example", "[crit] Ping lost on core-sw-01", null));
        Assert.True(AlertNormaliser.ReadEmail(mapping, "alerts@monitor.example", "[crit] Ping lost on core-sw-01", "RECOVERED")!.Cleared);
        Assert.Equal(fired.Key, AlertNormaliser.ReadEmail(mapping, "alerts@monitor.example", "[crit] Ping lost on core-sw-01", "again")!.Key);

        Guid emailSource;
        await using (var db = TestData.AppContext(database, tenant))
        {
            var account = await Zelvo.Connectors.SystemAccounts.CreateAsync(db, "monitoring", "Email alerts", Ct);
            var source = new MonitoringSource { Name = "Email alerts", Format = AlertFormat.Email, TokenHash = new string('0', 64), Mapping = mapping.Write(), SystemUserId = account.Id };
            db.MonitoringSources.Add(source);
            db.AlertInbox.Add(new AlertInboxEntry { SourceId = source.Id, Alerts = JsonSerializer.Serialize(new[] { fired }, AlertMapping.JsonOptions) });
            await db.SaveChangesAsync(Ct);
            emailSource = source.Id;
        }

        var jobs = _factory.Services.GetRequiredService<EventJobs>();
        var run = await jobs.RunTenantAsync(tenant.Id, tenant.Slug, DateTimeOffset.UtcNow, cleanUp: false, Ct);
        Assert.Equal(1, run!.EmailsProcessed);
        await using (var db = TestData.AppContext(database, tenant))
        {
            var alert = await db.MonitoringAlerts.SingleAsync(x => x.SourceId == emailSource, Ct);
            Assert.Equal(("Ping lost", AlertState.Firing, AlertGroupOutcome.Unmatched), (alert.Summary, alert.State, (await db.AlertGroups.SingleAsync(g => g.Id == alert.GroupId, Ct)).Outcome));
            Assert.NotNull((await db.AlertInbox.SingleAsync(Ct)).ProcessedAt);
            // Long cleared, without an incident: removed by the clean-up.
            alert.State = AlertState.Cleared;
            alert.ClearedAt = DateTimeOffset.UtcNow.AddDays(-91);
            var group = await db.AlertGroups.SingleAsync(g => g.Id == alert.GroupId, Ct);
            group.State = AlertGroupState.Cleared;
            group.ClearedAt = alert.ClearedAt;
            await db.SaveChangesAsync(Ct);
        }

        var cleaned = await jobs.RunTenantAsync(tenant.Id, tenant.Slug, DateTimeOffset.UtcNow, cleanUp: true, Ct);
        Assert.Equal((1, 1), (cleaned!.AlertsRemoved, cleaned.GroupsRemoved));
    }

    [Fact]
    public void Time_of_day_conditions_follow_the_days_and_wrap_past_midnight()
    {
        var night = EventConditions.Window(JsonNode.Parse("""{"from":"22:00","to":"06:00","days":[5]}"""))!;
        Assert.True(night.Holds(new DateTime(2026, 11, 27, 23, 0, 0, DateTimeKind.Unspecified)));   // Friday night
        Assert.True(night.Holds(new DateTime(2026, 11, 28, 3, 0, 0, DateTimeKind.Unspecified)));    // early Saturday
        Assert.False(night.Holds(new DateTime(2026, 11, 28, 23, 0, 0, DateTimeKind.Unspecified)));  // Saturday night
        Assert.Null(EventConditions.Window(JsonNode.Parse("""{"from":"9","to":"10"}""")));
        Assert.Equal((1, 1), EventEngine.LevelsOf(Zelvo.Tickets.PriorityMatrix.Default, 1));
    }
}
