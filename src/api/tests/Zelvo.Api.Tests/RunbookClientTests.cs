using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Data.Identity;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Tests;

/// <summary>Runbooks in an organisation that serves clients (modules 29 and 30): a run works for one client and only people who serve it see, start or approve it.</summary>
public sealed partial class RunbookApiTests
{
    private sealed record TwoClients(Guid Alpha, Guid Beta, HttpClient Lead, HttpClient Other, UserAccountIds Ids, Guid AlphaIncident, Guid BetaIncident) : IDisposable
    {
        public void Dispose()
        {
            Lead.Dispose();
            Other.Dispose();
        }
    }

    private sealed record UserAccountIds(Guid Agent, Guid Lead, Guid Other);

    // The agent and a team lead serve alpha, whose server is the target; another team lead serves beta.
    private async Task<TwoClients> ServeAsync(World w)
    {
        var (alpha, beta) = (await w.Admin.ClientAsync("alpha"), await w.Admin.ClientAsync("beta"));
        var (leadUser, otherUser) = (await _database.CreateUserAsync(w.Tenant, BuiltInRoles.TeamLead), await _database.CreateUserAsync(w.Tenant, BuiltInRoles.TeamLead));
        var agent = Guid.Parse((string)(await w.Agent.SendOkAsync(HttpMethod.Get, "/api/v1/me"))["id"]!);
        await w.Admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{alpha}/access", new { userIds = new[] { agent, leadUser.Id } });
        await w.Admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{beta}/access", new { userIds = new[] { otherUser.Id } });
        await w.Admin.AssignAsync("configuration-item", w.Server, alpha);

        async Task<Guid> Raise(Guid client, string title)
        {
            var person = await _database.CreateUserAsync(w.Tenant, BuiltInRoles.Requester);
            await w.Admin.AssignAsync("user", person.Id, client);
            using var http = _factory.ForTenant(w.Tenant).As(person);
            return (await http.SendOkAsync(HttpMethod.Post, "/api/v1/incidents", new { title }, HttpStatusCode.Created)).Id();
        }

        return new(alpha, beta, _factory.ForTenant(w.Tenant).As(leadUser), _factory.ForTenant(w.Tenant).As(otherUser), new(agent, leadUser.Id, otherUser.Id),
            await Raise(alpha, "Alpha's pages are slow"), await Raise(beta, "Beta's pages are slow"));
    }

    [Fact]
    public async Task A_run_for_a_client_is_seen_started_and_approved_only_by_people_who_serve_it_and_its_change_is_the_clients()
    {
        using var w = await SetUpAsync("rbk-client");
        var id = await CreateAsync(w, "restart-client", [ScriptStep(w), DrainStep(w)], changesSystems: true);
        await ApproveAsync(w, id, "High");
        using var c = await ServeAsync(w);
        // A blackout of the other client is no reason to hold this client's run back.
        await w.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/change-blackouts?client={c.Beta}", new { name = Text("Beta's freeze", "تجميد"), startsAt = DateTimeOffset.UtcNow.AddHours(-1), endsAt = DateTimeOffset.UtcNow.AddHours(5) }, HttpStatusCode.Created);

        // Someone who serves the other client finds neither the incident nor the server.
        foreach (var target in new object[] { new { ticketId = c.AlphaIncident, askApproval = true }, new { configurationItemId = w.Server, askApproval = true } })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await c.Other.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", target)).StatusCode);
        }

        // Nobody mixes two clients, not even an administrator.
        var mixed = await w.Admin.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { ticketId = c.BetaIncident, configurationItemId = w.Server, askApproval = true });
        Assert.Equal((HttpStatusCode.Conflict, "target-not-allowed"), (mixed.StatusCode, (await mixed.ProblemAsync()).Code));

        var run = await StartAsync(w.Agent, id, new { ticketId = c.AlphaIncident, configurationItemId = w.Server, askApproval = true });
        await using var db = TestData.AppContext(_database, w.Tenant);
        var asked = await db.McpActions.AsNoTracking().Where(a => a.RunbookRunId == run).ToListAsync(Ct);
        Assert.Equal(2, asked.Count);
        Assert.All(asked, a => Assert.Equal(c.Alpha, a.ClientId));
        var told = await db.Notifications.AsNoTracking().Where(n => n.EventType == "runbook.approval-requested").Select(n => n.RecipientId).ToListAsync(Ct);
        Assert.Contains(c.Ids.Lead, told);
        Assert.DoesNotContain(c.Ids.Other, told);
        Assert.Empty((await c.Other.SendOkAsync(HttpMethod.Get, "/api/v1/ai/approvals"))["items"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await c.Other.SendAsync(HttpMethod.Get, $"/api/v1/runbook-runs/{run}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Other.SendAsync(HttpMethod.Post, $"/api/v1/runbook-runs/{run}/stop")).StatusCode);

        foreach (var (who, permission) in new[] { (c.Lead, "runbooks.run"), (w.Approver, "changes.manage") })
        {
            await who.SendOkAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{asked.Single(a => a.Permission == permission).Id}/approve", new { note = "Go" });
        }

        Assert.Equal("Succeeded", Status(await FinishAsync(w, run)));
        var change = await db.Tickets.AsNoTracking().SingleAsync(t => t.Type == TicketType.Change, Ct);
        Assert.Equal((c.Alpha, c.Ids.Agent), (change.ClientId!.Value, change.AssigneeId!.Value));

        // Lists: the run is there for those who serve the client, and nowhere for the others.
        static IEnumerable<string> Runs(JsonObject page) => page["items"]!.AsArray().Select(r => (string)r!["id"]!);
        Assert.Contains(run.ToString(), Runs(await c.Lead.SendOkAsync(HttpMethod.Get, "/api/v1/runbook-runs")));
        Assert.Empty(Runs(await c.Other.SendOkAsync(HttpMethod.Get, "/api/v1/runbook-runs")));
        Assert.Contains(run.ToString(), Runs(await w.Admin.SendOkAsync(HttpMethod.Get, $"/api/v1/runbook-runs?client={c.Alpha}")));
        Assert.Empty(Runs(await w.Admin.SendOkAsync(HttpMethod.Get, $"/api/v1/runbook-runs?client={c.Beta}")));
    }

    [Fact]
    public async Task A_runbook_never_uses_another_clients_connector_and_its_script_sees_only_the_runs_client()
    {
        using var w = await SetUpAsync("rbk-client-parts");
        var drain = await CreateAsync(w, "drain-client", [DrainStep(w)]);
        await ApproveAsync(w, drain);
        // The script counts the incidents it can read.
        var role = Guid.Parse((string)(await w.Admin.ArrayAsync("/api/v1/roles")).Single(r => (string)r!["key"]! == BuiltInRoles.Agent)!["id"]!);
        var script = (await w.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "count-incidents", name = Text("Count", "عدّ"),
            draft = new
            {
                code = "function run() { return { titles: zelvo.api.get('/incidents').body.items.map(i => i.title).join('|') }; }", roleId = role, scopes = new[] { "incidents.read" },
                inputs = Array.Empty<object>(), outputs = new[] { new { key = "titles", type = "Text", required = false, label = Text("Titles", "العناوين") } }, hosts = Array.Empty<string>(), timeoutSeconds = 10,
            },
        }, HttpStatusCode.Created)).Id();
        await w.Approver.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{script}/draft/approve");
        var count = await CreateAsync(w, "count", [new { key = "count", type = "Script", name = Text("Count", "عدّ"), inputs = new { }, script = new { scriptId = script } }]);
        await ApproveAsync(w, count);
        using var c = await ServeAsync(w);

        // Started on the server alone: no ticket names the client, the server does.
        var counted = await FinishAsync(w, await StartAsync(w.Agent, count, new { configurationItemId = w.Server }));
        Assert.Equal("Succeeded", Status(counted));
        Assert.Equal("Alpha's pages are slow", (string?)Step(counted, "count")["output"]!["titles"]);

        await w.Admin.AssignAsync("connector", w.Connector, c.Beta);
        foreach (var who in new[] { w.Agent, w.Admin })
        {
            var refused = await who.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{drain}/run", new { configurationItemId = w.Server });
            Assert.Equal((HttpStatusCode.Conflict, "target-not-allowed"), (refused.StatusCode, (await refused.ProblemAsync()).Code));
        }

        Assert.Empty(_systems.RestCalls);
        await w.Admin.AssignAsync("connector", w.Connector, c.Alpha);
        Assert.Equal("Succeeded", Status(await FinishAsync(w, await StartAsync(w.Agent, drain, new { configurationItemId = w.Server }))));
    }
}
