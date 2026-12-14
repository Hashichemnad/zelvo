using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Api.Cobrowse;
using Zelvo.Data.Cobrowse;
using Zelvo.Data.Identity;

namespace Zelvo.Api.Tests;

/// <summary>
/// Co-browse of the portal (module 31, task S2; decisions 16–18): an agent asks from a ticket or
/// joins the requester's "Get help" code, the requester accepts, their page's batches are relayed,
/// the agent highlights, control needs a second consent, and nothing of the page stays after the end.
/// </summary>
public sealed class CobrowseApiTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private static object Batch(bool snapshot = false, string path = "/en/catalog") =>
        new { events = new object[] { new { type = snapshot ? 2 : 3, timestamp = 1, data = new { source = 0 } } }, path, masked = false, snapshot };

    [Fact]
    public async Task An_agent_asks_from_a_ticket_the_requester_accepts_and_control_needs_a_second_consent()
    {
        var tenant = await database.CreateTenantAsync("cob");
        using var requester = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Requester);
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Agent);
        using var other = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Agent);
        var incident = IncidentApi.IdOf(await requester.CreateAsync(new { title = "I cannot find the leave form" }));

        // Requesters cannot ask; integrations never (people only); the agent asks from the ticket.
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.SendAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { ticketId = incident })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agent.SendAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { })).StatusCode);
        var started = await agent.SendOkAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { ticketId = incident }, HttpStatusCode.Created);
        var id = (string)started["id"]!;
        Assert.Equal("Requested", (string?)started["state"]);
        Assert.Equal("cobrowse-busy", (await (await other.SendAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { ticketId = incident })).ProblemAsync()).Code);

        // The requester sees who asks, and nothing is relayed before they accept.
        var mine = await requester.SendOkAsync(HttpMethod.Get, "/api/v1/me/cobrowse");
        Assert.Equal((id, "Requested"), ((string?)mine["id"], (string?)mine["state"]));
        Assert.False(string.IsNullOrEmpty((string?)mine["agentName"]));
        Assert.Empty((await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{id}/events", Batch(true)))["items"]!.AsArray());
        Assert.Empty((await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/cobrowse/sessions/{id}/events"))["items"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Get, $"/api/v1/cobrowse/sessions/{id}/events")).StatusCode);

        Assert.Equal("Active", (string?)(await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{id}/accept"))["state"]);
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{id}/events", Batch(true));
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{id}/events", Batch());
        var events = (await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/cobrowse/sessions/{id}/events"))["items"]!.AsArray();
        Assert.Equal(2, events.Count);
        Assert.Equal("/en/catalog", (string?)events[0]!["payload"]!["path"]);
        // A new full snapshot replaces the batches before it.
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{id}/events", Batch(true, "/en/help"));
        var replaced = (await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/cobrowse/sessions/{id}/events"))["items"]!.AsArray();
        Assert.Equal("/en/help", (string?)Assert.Single(replaced)!["payload"]!["path"]);

        // Highlights reach the requester's page; clicks need control, which needs a second consent.
        await agent.SendOkAsync(HttpMethod.Post, $"/api/v1/cobrowse/sessions/{id}/commands", new { kind = "highlight", nodeId = 12 }, HttpStatusCode.Accepted);
        Assert.Equal("control-not-granted", (await (await agent.SendAsync(HttpMethod.Post, $"/api/v1/cobrowse/sessions/{id}/commands", new { kind = "click", nodeId = 12 })).ProblemAsync()).Code);
        Assert.Equal("control-not-requested", (await (await requester.SendAsync(HttpMethod.Put, $"/api/v1/me/cobrowse/{id}/control", new { granted = true })).ProblemAsync()).Code);
        Assert.Equal("Requested", (string?)(await agent.SendOkAsync(HttpMethod.Post, $"/api/v1/cobrowse/sessions/{id}/control"))["control"]);
        Assert.Equal("Granted", (string?)(await requester.SendOkAsync(HttpMethod.Put, $"/api/v1/me/cobrowse/{id}/control", new { granted = true }))["control"]);
        await agent.SendOkAsync(HttpMethod.Post, $"/api/v1/cobrowse/sessions/{id}/commands", new { kind = "type", nodeId = 14, text = "Annual leave" }, HttpStatusCode.Accepted);
        Assert.Equal(HttpStatusCode.BadRequest, (await agent.SendAsync(HttpMethod.Post, $"/api/v1/cobrowse/sessions/{id}/commands", new { kind = "pointer", x = 2, y = 0 })).StatusCode);
        var commands = (await requester.SendOkAsync(HttpMethod.Get, $"/api/v1/me/cobrowse/{id}/commands"))["items"]!.AsArray();
        Assert.Equal(["highlight", "type"], commands.Select(c => (string?)c!["payload"]!["kind"]));
        var last = (long)commands[^1]!["sequence"]!;
        Assert.Empty((await requester.SendOkAsync(HttpMethod.Get, $"/api/v1/me/cobrowse/{id}/commands?after={last}"))["items"]!.AsArray());

        // Withdrawn at any time; the requester stops the session and nothing of the page stays.
        Assert.Equal("None", (string?)(await requester.SendOkAsync(HttpMethod.Put, $"/api/v1/me/cobrowse/{id}/control", new { granted = false }))["control"]);
        Assert.Equal("Ended", (string?)(await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{id}/end", new { leftPortal = false }))["state"]);
        Assert.Equal(HttpStatusCode.NoContent, (await requester.SendAsync(HttpMethod.Get, "/api/v1/me/cobrowse")).StatusCode);
        await using (var db = TestData.AppContext(database, tenant))
        {
            Assert.False(await db.CobrowseEvents.AnyAsync(Ct));
            Assert.Equal(CobrowseEndReason.Requester, (await db.CobrowseSessions.SingleAsync(Ct)).EndReason);
        }

        // The agent's note is the only content kept; team leads see every session.
        await agent.SendOkAsync(HttpMethod.Put, $"/api/v1/cobrowse/sessions/{id}/note", new { note = "Showed where the leave form is." });
        using var lead = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TeamLead);
        var all = await lead.GetFromJsonAsync<JsonArray>(new Uri("/api/v1/cobrowse/sessions", UriKind.Relative), Ct);
        Assert.Equal("Showed where the leave form is.", (string?)Assert.Single(all!)!["agentNote"]);
        Assert.Empty((await other.GetFromJsonAsync<JsonArray>(new Uri("/api/v1/cobrowse/sessions", UriKind.Relative), Ct))!);

        var audit = (await database.AuditAsync(tenant)).Select(e => e.Action).ToList();
        foreach (var action in new[] { "cobrowse.requested", "cobrowse.accepted", "cobrowse.control-requested", "cobrowse.control-granted", "cobrowse.control-withdrawn", "cobrowse.ended", "cobrowse.note" })
        {
            Assert.Contains(action, audit);
        }
    }

    [Fact]
    public async Task The_requesters_code_lets_an_agent_join_and_unanswered_or_idle_sessions_end()
    {
        var tenant = await database.CreateTenantAsync("cobcode");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        using var requester = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Requester);
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Agent);

        var issued = await requester.SendOkAsync(HttpMethod.Post, "/api/v1/me/cobrowse/code", expected: HttpStatusCode.Created);
        var code = (string)issued["code"]!;
        Assert.Matches("^[0-9]{6}$", code);
        await using (var db = TestData.AppContext(database, tenant))
        {
            // Only the hash is kept.
            Assert.Equal(CobrowseEndpoints.CodeHash(code), (await db.CobrowseSessions.SingleAsync(Ct)).CodeHash);
        }

        // Wrong codes are limited per agent.
        var wrong = code == "000000" ? "000001" : "000000";
        for (var i = 0; i < CobrowseEndpoints.MaxCodeTries; i++)
        {
            Assert.Equal("cobrowse-code-unknown", (await (await agent.SendAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { code = wrong })).ProblemAsync()).Code);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await agent.SendAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { code })).StatusCode);
        using var lead = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TeamLead);
        var joined = await lead.SendOkAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { code }, HttpStatusCode.Created);
        Assert.Equal("Requested", (string?)joined["state"]);
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{(string)joined["id"]!}/accept");

        // Idle for 30 minutes: the job ends it.
        var jobs = _factory.Services.GetRequiredService<CobrowseJobs>();
        Assert.Equal(1, await jobs.RunTenantAsync(tenant.Id, tenant.Slug, DateTimeOffset.UtcNow.AddMinutes(31), Ct));
        await using (var db = TestData.AppContext(database, tenant))
        {
            Assert.Equal(CobrowseEndReason.Idle, (await db.CobrowseSessions.SingleAsync(Ct)).EndReason);
        }

        // Turned off in Settings: neither side can start one.
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/recording", new { cobrowseEnabled = false });
        Assert.Equal("cobrowse-off", (await (await requester.SendAsync(HttpMethod.Post, "/api/v1/me/cobrowse/code")).ProblemAsync()).Code);
        Assert.Contains(await database.AuditAsync(tenant), e => e.Action == "cobrowse.code-failed");
    }
}
