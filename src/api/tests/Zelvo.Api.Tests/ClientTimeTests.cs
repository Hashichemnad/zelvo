using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;
using Zelvo.Notifications;
using Zelvo.Tickets.Exports;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Tests;

/// <summary>Working time, contracted hours and the client service report (module 30, task T3).</summary>
public sealed class ClientTimeTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly CapturingEmailSender _email = new();
    private ApiFactory? _factory;

    private ApiFactory Factory => _factory ??= ApiFactory.ForDatabase(database).WithEmailSender(_email);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory?.DisposeAsync() ?? ValueTask.CompletedTask;

    private sealed record World(Tenant Tenant, HttpClient Admin, Guid Alpha, Guid Beta, HttpClient Requester, TestUser AgentUser, HttpClient Agent, HttpClient Lead, TestUser BossUser, HttpClient Boss,
        Guid Ticket, Guid BetaTicket);

    // Two clients with a ticket each; an agent and their team lead serve alpha only.
    private async Task<World> WorldAsync(string slug)
    {
        var tenant = await database.CreateTenantAsync(slug);
        var admin = await Factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var alpha = await admin.ClientAsync("alpha");
        var beta = await admin.ClientAsync("beta");
        async Task<(TestUser User, HttpClient Http)> Person(string role, Guid? client)
        {
            var user = await database.CreateUserAsync(tenant, role);
            if (client is not null)
            {
                await admin.AssignAsync("user", user.Id, client);
            }

            return (user, Factory.ForTenant(tenant).As(user));
        }

        var (_, requester) = await Person(BuiltInRoles.Requester, alpha);
        var (_, betaRequester) = await Person(BuiltInRoles.Requester, beta);
        var (bossUser, boss) = await Person(BuiltInRoles.ClientAdmin, alpha);
        var (agentUser, agent) = await Person(BuiltInRoles.Agent, null);
        var (leadUser, lead) = await Person(BuiltInRoles.TeamLead, null);
        var desk = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/groups", new { name = new { en = "Alpha desk", ar = "مكتب ألفا" } }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/groups/{desk}/members/{agentUser.Id}", new { isLead = false });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/groups/{desk}/members/{leadUser.Id}", new { isLead = true });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{alpha}/access", new { groupIds = new[] { desk } });
        var ticket = IncidentApi.IdOf(await requester.CreateAsync(new { title = "Alpha printer" }));
        var other = IncidentApi.IdOf(await betaRequester.CreateAsync(new { title = "Beta printer" }));
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{ticket}/assignment", new { groupId = desk, assigneeId = agentUser.Id });
        return new World(tenant, admin, alpha, beta, requester, agentUser, agent, lead, bossUser, boss, ticket, other);
    }

    private static Task<JsonObject> LogAsync(HttpClient http, object body) => http.SendOkAsync(HttpMethod.Post, "/api/v1/time-entries", body, HttpStatusCode.Created);

    private static async Task RefusedAsync(HttpStatusCode status, string? code, HttpClient http, HttpMethod method, string path, object? body = null)
    {
        using var response = await http.SendAsync(method, path, body);
        Assert.Equal((path, status), (path, response.StatusCode));
        if (code is not null)
        {
            Assert.Equal(code, (await response.ProblemAsync()).Code);
        }
    }

    // The tenant's days: the default time zone of a new tenant.
    private static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Dubai")).DateTime);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public async Task People_log_and_change_their_own_time_for_some_days_and_team_leads_theirs_at_any_time()
    {
        var w = await WorldAsync("t3time");
        var entry = await LogAsync(w.Agent, new { ticketId = w.Ticket, minutes = 45, workType = "remote-support", note = "Restarted it" });
        Assert.Equal((45, true, "Remote support", true), ((int)entry["minutes"]!, (bool)entry["billable"]!, (string)entry["workTypeName"]!["en"]!, (bool)entry["canEdit"]!));
        // Travel starts as not billable; a choice wins over it.
        Assert.False((bool)(await LogAsync(w.Agent, new { ticketId = w.Ticket, minutes = 30, workType = "travel", date = Iso(Today().AddDays(-3)) }))["billable"]!);
        Assert.True((bool)(await LogAsync(w.Agent, new { ticketId = w.Ticket, minutes = 15, workType = "travel", billable = true }))["billable"]!);

        foreach (object bad in new object[]
        {
            new { ticketId = w.Ticket, minutes = 0, workType = "travel" }, new { ticketId = w.Ticket, minutes = 1441, workType = "travel" },
            new { ticketId = w.Ticket, minutes = 5, workType = "nothing" }, new { ticketId = w.Ticket, minutes = 5, workType = "travel", date = Iso(Today().AddDays(2)) },
            new { ticketId = w.Ticket, minutes = 5, workType = "travel", date = Iso(Today().AddDays(-9)) }, new { ticketId = w.Ticket, minutes = 5, workType = "travel", taskId = Guid.NewGuid() },
        })
        {
            await RefusedAsync(HttpStatusCode.BadRequest, null, w.Agent, HttpMethod.Post, "/api/v1/time-entries", bad);
        }

        // Neither a client they do not serve nor requesters.
        await RefusedAsync(HttpStatusCode.NotFound, "ticket-not-found", w.Agent, HttpMethod.Post, "/api/v1/time-entries", new { ticketId = w.BetaTicket, minutes = 5, workType = "travel" });
        foreach (var http in new[] { w.Requester, w.Boss })
        {
            await RefusedAsync(HttpStatusCode.Forbidden, null, http, HttpMethod.Get, $"/api/v1/tickets/{w.Ticket}/time");
            await RefusedAsync(HttpStatusCode.Forbidden, null, http, HttpMethod.Get, "/api/v1/time-entries");
        }

        // The ticket's time and one's own; the lead sees the group's, another agent only their own.
        var onTicket = await w.Lead.SendOkAsync(HttpMethod.Get, $"/api/v1/tickets/{w.Ticket}/time");
        Assert.Equal((3, 60, 30, 90), (onTicket["items"]!.AsArray().Count, (int)onTicket["total"]!["billableMinutes"]!, (int)onTicket["total"]!["nonBillableMinutes"]!, (int)onTicket["total"]!["minutes"]!));
        Assert.Equal(3, (int)(await w.Lead.SendOkAsync(HttpMethod.Get, "/api/v1/time-entries"))["totalCount"]!);
        using var colleague = await Factory.ForTenant(w.Tenant).SignedInAsync(database, w.Tenant, BuiltInRoles.Agent);
        Assert.Equal(0, (int)(await colleague.SendOkAsync(HttpMethod.Get, "/api/v1/time-entries"))["totalCount"]!);

        // Changes check the version; a stale one is refused.
        var path = $"/api/v1/time-entries/{entry.Id()}";
        using (var stale = new HttpRequestMessage(HttpMethod.Patch, new Uri(path, UriKind.Relative)) { Content = JsonContentOf(new { minutes = 50 }) })
        {
            stale.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
            Assert.Equal(HttpStatusCode.PreconditionFailed, (await w.Agent.SendAsync(stale, Ct)).StatusCode);
        }

        var changed = await w.Agent.SendOkAsync(HttpMethod.Patch, path, new { minutes = 50, note = "" });
        Assert.Equal((50, null), ((int)changed["minutes"]!, (string?)changed["note"]));

        // With no days left yesterday's time is locked for its author, not for their lead.
        var yesterday = (await LogAsync(w.Agent, new { ticketId = w.Ticket, minutes = 20, workType = "on-site", date = Iso(Today().AddDays(-1)) })).Id();
        await w.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/time", new { editDays = 0 });
        await RefusedAsync(HttpStatusCode.Conflict, "time-locked", w.Agent, HttpMethod.Patch, $"/api/v1/time-entries/{yesterday}", new { minutes = 25 });
        await w.Lead.SendOkAsync(HttpMethod.Patch, $"/api/v1/time-entries/{yesterday}", new { minutes = 25 });
        Assert.Equal(HttpStatusCode.NoContent, (await w.Lead.SendAsync(HttpMethod.Delete, $"/api/v1/time-entries/{yesterday}")).StatusCode);
        await RefusedAsync(HttpStatusCode.NotFound, "time-entry-not-found", w.Agent, HttpMethod.Delete, $"/api/v1/time-entries/{yesterday}");

        // Kinds of work with time are made inactive, not removed.
        static object Kind(string key, bool active) => new { key, name = new { en = key }, billable = true, active };
        await RefusedAsync(HttpStatusCode.Forbidden, null, w.Agent, HttpMethod.Put, "/api/v1/settings/time", new { editDays = 5 });
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Admin, HttpMethod.Put, "/api/v1/settings/time", new { workTypes = new[] { Kind("travel", true) } });
        await w.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/time", new { workTypes = new[] { Kind("travel", true), Kind("remote-support", false) } });
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Agent, HttpMethod.Post, "/api/v1/time-entries", new { ticketId = w.Ticket, minutes = 5, workType = "remote-support" });
        await w.Agent.SendOkAsync(HttpMethod.Patch, path, new { minutes = 55 });
        await using var db = TestData.AppContext(database, w.Tenant);
        var id = entry.Id().ToString();
        Assert.True(await db.AuditEvents.CountAsync(e => e.EntityId == id, Ct) >= 3);
    }

    [Fact]
    public async Task The_timer_runs_on_the_server_once_per_person_and_logs_what_it_ran()
    {
        var w = await WorldAsync("t3timer");
        Assert.Equal(HttpStatusCode.NoContent, (await w.Agent.SendAsync(HttpMethod.Get, "/api/v1/me/timer")).StatusCode);
        await RefusedAsync(HttpStatusCode.Conflict, "timer-not-running", w.Agent, HttpMethod.Post, "/api/v1/me/timer/stop", new { workType = "on-site" });
        await RefusedAsync(HttpStatusCode.NotFound, "ticket-not-found", w.Agent, HttpMethod.Post, "/api/v1/me/timer", new { ticketId = w.BetaTicket });
        await w.Agent.SendOkAsync(HttpMethod.Post, "/api/v1/me/timer", new { ticketId = w.Ticket }, HttpStatusCode.Created);
        await RefusedAsync(HttpStatusCode.Conflict, "timer-running", w.Agent, HttpMethod.Post, "/api/v1/me/timer", new { ticketId = w.Ticket });
        await w.Lead.SendOkAsync(HttpMethod.Post, "/api/v1/me/timer", new { ticketId = w.Ticket }, HttpStatusCode.Created);

        await database.ExecuteAsOwnerAsync("UPDATE time_timers SET started_at = now() - interval '89 minutes 30 seconds' WHERE person_id = @p", ("p", w.AgentUser.Id));
        Assert.Equal("Alpha printer", (string)(await w.Agent.SendOkAsync(HttpMethod.Get, "/api/v1/me/timer"))["ticket"]!["title"]!);
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Agent, HttpMethod.Post, "/api/v1/me/timer/stop", new { workType = "on-site", minutes = 200 });
        var logged = await w.Agent.SendOkAsync(HttpMethod.Post, "/api/v1/me/timer/stop", new { workType = "on-site", note = "Visit" }, HttpStatusCode.Created);
        Assert.Equal((90, "Visit"), ((int)logged["minutes"]!, (string)logged["note"]!));
        Assert.Equal(HttpStatusCode.NoContent, (await w.Agent.SendAsync(HttpMethod.Get, "/api/v1/me/timer")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await w.Lead.SendAsync(HttpMethod.Delete, "/api/v1/me/timer")).StatusCode);
        Assert.Equal(1, (int)(await w.Lead.SendOkAsync(HttpMethod.Get, "/api/v1/time-entries"))["totalCount"]!);
    }

    [Fact]
    public async Task The_client_report_counts_the_months_time_against_the_contract_for_those_who_may_read_it()
    {
        var w = await WorldAsync("t3bill");
        var today = Today();
        var month = today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        await LogAsync(w.Agent, new { ticketId = w.Ticket, minutes = 90, workType = "on-site", note = "ONLYSTAFF" });
        await LogAsync(w.Agent, new { ticketId = w.Ticket, minutes = 30, workType = "travel" });
        await LogAsync(w.Admin, new { ticketId = w.BetaTicket, minutes = 600, workType = "on-site" });

        // The contract: only administrators change it; each change from its month on.
        var contracts = $"/api/v1/clients/{w.Alpha}/contracts";
        await RefusedAsync(HttpStatusCode.Forbidden, null, w.Agent, HttpMethod.Put, $"{contracts}/2025-01", new { hoursPerMonth = 1 });
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Admin, HttpMethod.Put, $"{contracts}/2025-13", new { hoursPerMonth = 1 });
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Admin, HttpMethod.Put, $"{contracts}/2025-01", new { hoursPerMonth = -1 });
        Assert.Equal(HttpStatusCode.OK, (await w.Admin.SendAsync(HttpMethod.Put, $"{contracts}/2025-01", new { hoursPerMonth = 1, overageNote = new { en = "By agreement", ar = "بالاتفاق" } })).StatusCode);

        async Task<JsonObject> BillingAsync(HttpClient http, Guid client, string of) => await http.SendOkAsync(HttpMethod.Get, $"/api/v1/clients/{client}/billing?month={of}");
        var report = await BillingAsync(w.Admin, w.Alpha, month);
        Assert.Equal((1, 90, 30), ((int)report["created"]!, (int)report["time"]!["billableMinutes"]!, (int)report["time"]!["nonBillableMinutes"]!));
        Assert.Equal((90, 150.0, 30), ((int)report["contract"]!["usedMinutes"]!, (double)report["contract"]!["usedPercent"]!, (int)report["contract"]!["overMinutes"]!));
        Assert.Equal("On-site visit", (string)report["timeByWorkType"]![0]!["name"]!["en"]!);
        Assert.Single(report["timeByPerson"]!.AsArray());
        Assert.Equal(600, (int)(await BillingAsync(w.Admin, w.Beta, month))["time"]!["billableMinutes"]!);
        // Earlier months keep what applied then.
        Assert.Null((await BillingAsync(w.Admin, w.Alpha, "2024-12"))["contract"]);
        await w.Admin.SendAsync(HttpMethod.Put, $"{contracts}/{month}", new { });
        Assert.Null((await BillingAsync(w.Admin, w.Alpha, month))["contract"]);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Admin.SendAsync(HttpMethod.Delete, $"{contracts}/{month}")).StatusCode);
        Assert.Equal(1m, (decimal)(await BillingAsync(w.Admin, w.Alpha, month))["contract"]!["hoursPerMonth"]!);

        // The client's administrator: their own client, teams and never agents or notes.
        var own = await w.Boss.SendOkAsync(HttpMethod.Get, $"/api/v1/reports/billing?from={month}-01");
        Assert.Equal(90, (int)own["time"]!["billableMinutes"]!);
        Assert.Null(own["timeByPerson"]);
        Assert.DoesNotContain("ONLYSTAFF", own.ToJsonString(), StringComparison.Ordinal);
        await RefusedAsync(HttpStatusCode.NotFound, null, w.Boss, HttpMethod.Get, $"/api/v1/clients/{w.Beta}/billing");
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Boss, HttpMethod.Get, $"/api/v1/reports/billing?client={w.Beta}");
        foreach (var http in new[] { w.Agent, w.Lead, w.Requester })
        {
            await RefusedAsync(HttpStatusCode.Forbidden, null, http, HttpMethod.Get, $"/api/v1/clients/{w.Alpha}/billing");
        }

        // The organisation's billing system: only the clients its integration serves.
        var (key, integration) = await w.Admin.CreateApiKeyAsync(BuiltInRoles.ExecutiveAuditor, "billing.read");
        await w.Admin.SendOkAsync(HttpMethod.Put, $"/api/v1/client-assignments/integration/{integration}", new { access = "Listed", clientIds = new[] { w.Alpha } });
        using var system = Factory.ForTenant(w.Tenant).WithApiKey(key);
        Assert.Equal(90, (int)(await BillingAsync(system, w.Alpha, month))["time"]!["billableMinutes"]!);
        await RefusedAsync(HttpStatusCode.NotFound, null, system, HttpMethod.Get, $"/api/v1/clients/{w.Beta}/billing");

        // Tables: every section in one file, nothing about people in the client's.
        async Task<string> CsvAsync(HttpClient http) => await (await http.GetAsync(new Uri($"/api/v1/reports/billing/table?client={w.Alpha}&from={month}-01", UriKind.Relative), Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("person", await CsvAsync(w.Admin), StringComparison.Ordinal);
        var csv = await CsvAsync(w.Boss);
        Assert.Contains("on-site", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("person", csv, StringComparison.Ordinal);
        Assert.Contains(await database.AuditAsync(w.Tenant), e => e.Action == "report.viewed" && e.Metadata!.Contains(w.Alpha.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_client_report_is_a_pdf_in_the_clients_look_and_goes_out_every_month()
    {
        var w = await WorldAsync("t3send");
        var month = Today().ToString("yyyy-MM", CultureInfo.InvariantCulture);
        await LogAsync(w.Agent, new { ticketId = w.Ticket, minutes = 90, workType = "on-site", date = Iso(Today()) });
        await w.Admin.SendOkAsync(HttpMethod.Put, $"/api/v1/settings/branding?client={w.Alpha}",
            new { productName = new { en = "Alpha help", ar = "عون ألفا" }, lightColour = "#7a1f3d", darkColour = "#f2b8c6", font = "cairo" });
        await w.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/settings/branding/publish?client={w.Alpha}", new { });

        var renderer = new RecordingRenderer();
        await w.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/reports/billing/exports?language=ar&client={w.Alpha}&from={month}-01", null, HttpStatusCode.Accepted);
        var job = new DocumentExportJob(Factory.Services.GetRequiredService<IServiceScopeFactory>(), renderer, new PdfOptions(), NullLogger<DocumentExportJob>.Instance, TimeProvider.System);
        Assert.True(await job.RunOnceAsync(Ct) >= 1);
        var html = renderer.Html.Single(h => h.Contains("العميل alpha", StringComparison.Ordinal));
        Assert.Contains("dir=\"rtl\"", html, StringComparison.Ordinal);
        Assert.Contains("عون ألفا", html, StringComparison.Ordinal);
        Assert.Contains("زيارة ميدانية", html, StringComparison.Ordinal);
        Assert.Contains("بتقنية زيلفو", html, StringComparison.Ordinal);

        // Monthly, of one client, to people who may read it; a client's people get their own client's only.
        object Schedule(string frequency, Guid? client, params Guid[] recipients) =>
            new { name = "Monthly service report", report = "Billing", frequency, dayOfWeek = 1, dayOfMonth = 1, time = "08:00", client, recipientIds = recipients };
        const string Schedules = "/api/v1/reports/schedules";
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Admin, HttpMethod.Post, Schedules, Schedule("Monthly", null, w.BossUser.Id));
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Admin, HttpMethod.Post, Schedules, Schedule("Weekly", w.Alpha, w.BossUser.Id));
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Admin, HttpMethod.Post, Schedules, Schedule("Monthly", w.Beta, w.BossUser.Id));
        await RefusedAsync(HttpStatusCode.BadRequest, null, w.Admin, HttpMethod.Post, Schedules, Schedule("Monthly", w.Alpha, w.AgentUser.Id));
        var made = await w.Admin.SendOkAsync(HttpMethod.Post, Schedules, Schedule("Monthly", w.Alpha, w.BossUser.Id), HttpStatusCode.Created);
        await database.ExecuteAsOwnerAsync("UPDATE report_schedules SET next_run_at = now() - interval '1 minute' WHERE id = @id", ("id", made.Id()));
        renderer.Html.Clear();
        var sender = new ReportScheduleJob(Factory.Services.GetRequiredService<IServiceScopeFactory>(), Factory.Services.GetRequiredService<NotificationOptions>(), renderer, new PdfOptions(),
            NullLogger<ReportScheduleJob>.Instance, TimeProvider.System);
        Assert.True(await sender.RunOnceAsync(Ct) >= 1);
        Assert.Equal("application/pdf", _email.To(w.BossUser).Single().Attachments.Single().ContentType);
        Assert.Contains(renderer.Html, h => h.Contains("Client alpha", StringComparison.Ordinal) && h.Contains("Alpha help", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Dashboards_narrow_to_one_client_and_show_the_time_of_agents()
    {
        var w = await WorldAsync("t3dash");
        await LogAsync(w.Agent, new { ticketId = w.Ticket, minutes = 40, workType = "on-site" });
        async Task<int> CreatedAsync(string query) => (int)(await w.Admin.SendOkAsync(HttpMethod.Get, $"/api/v1/reports/overview{query}"))["created"]!;
        Assert.Equal((2, 1, 0), (await CreatedAsync(""), await CreatedAsync($"?client={w.Alpha}"), await CreatedAsync("?client=own")));
        var agents = await w.Admin.SendOkAsync(HttpMethod.Get, "/api/v1/reports/agents");
        Assert.Contains(agents["agents"]!.AsArray(), a => (int)a!["minutesLogged"]! == 40);
    }

    private static System.Net.Http.Json.JsonContent JsonContentOf(object value) => System.Net.Http.Json.JsonContent.Create(value);

    private sealed class RecordingRenderer : IPdfRenderer
    {
        public List<string> Html { get; } = [];

        public Task<byte[]> RenderAsync(string html, CancellationToken cancellationToken)
        {
            lock (Html)
            {
                Html.Add(html);
            }

            return Task.FromResult("%PDF-1.7 test"u8.ToArray());
        }
    }
}
