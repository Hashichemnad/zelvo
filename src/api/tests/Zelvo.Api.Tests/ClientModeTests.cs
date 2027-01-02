using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Zelvo.Data.Clients;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Tests;

/// <summary>Multi-client (MSP) mode (module 30, task T1): client mode, clients, access, whose a record is, routing and the switcher.</summary>
public sealed class ClientModeTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database).WithMasterKey().WithSetting("AttachmentScanning:Enabled", "false");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private static List<string?> Titles(JsonObject page) => [.. page["items"]!.AsArray().Select(i => (string?)i!["title"]).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task Client_mode_is_off_by_default_and_clients_are_added_only_while_it_is_on()
    {
        var tenant = await database.CreateTenantAsync("t1mode");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        using var lead = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TeamLead);

        var mode = await admin.SendOkAsync(HttpMethod.Get, "/api/v1/settings/client-mode");
        Assert.Equal((false, 0), ((bool)mode["enabled"]!, (int)mode["clients"]!));
        Assert.True((int)mode["maxClients"]! >= 2);
        Assert.Null((await admin.SendOkAsync(HttpMethod.Get, "/api/v1/me"))["clients"]);
        var body = new { key = "alpha", name = new { en = "Alpha", ar = "ألفا" }, emailDomains = new[] { "@Alpha.example" } };
        Assert.Equal("client-mode-off", (await (await admin.SendAsync(HttpMethod.Post, "/api/v1/clients", body)).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.SendAsync(HttpMethod.Put, "/api/v1/settings/client-mode", new { enabled = true })).StatusCode);

        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/client-mode", new { enabled = true });
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.SendAsync(HttpMethod.Post, "/api/v1/clients", body)).StatusCode);
        var alpha = await admin.SendOkAsync(HttpMethod.Post, "/api/v1/clients", body, HttpStatusCode.Created);
        Assert.Equal("alpha.example", (string)alpha["emailDomains"]![0]!);
        Assert.Equal("client-key-taken", (await (await admin.SendAsync(HttpMethod.Post, "/api/v1/clients", new { key = "alpha", name = new { en = "Again" } })).ProblemAsync()).Code);
        Assert.Equal("email-domain-taken", (await (await admin.SendAsync(HttpMethod.Post, "/api/v1/clients", new { key = "beta", name = new { en = "Beta" }, emailDomains = new[] { "alpha.example" } })).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, "/api/v1/clients", new { key = "Not A Key", name = new { en = "x" } })).StatusCode);

        // Turning it off waits until there are no clients; one with records cannot be deleted, an empty one can.
        Assert.Equal("clients-exist", (await (await admin.SendAsync(HttpMethod.Put, "/api/v1/settings/client-mode", new { enabled = false })).ProblemAsync()).Code);
        var person = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        await admin.AssignAsync("user", person.Id, alpha.Id());
        Assert.Equal("client-in-use", (await (await admin.SendAsync(HttpMethod.Delete, $"/api/v1/clients/{alpha.Id()}")).ProblemAsync()).Code);
        await admin.AssignAsync("user", person.Id, null);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(HttpMethod.Delete, $"/api/v1/clients/{alpha.Id()}")).StatusCode);
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/client-mode", new { enabled = false });
        var audit = await database.AuditAsync(tenant);
        Assert.Contains(audit, e => e.Action == "client_organisation.created" || e.Action == "client.created");
    }

    [Fact]
    public async Task The_license_limits_the_active_clients()
    {
        var tenant = await database.CreateTenantAsync("t1max");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var most = (int)(await admin.SendOkAsync(HttpMethod.Get, "/api/v1/settings/client-mode"))["maxClients"]!;
        var ids = new List<Guid>();
        for (var i = 0; i < most; i++)
        {
            ids.Add(await admin.ClientAsync($"client-{i}"));
        }

        var extra = new { key = "one-more", name = new { en = "One more" } };
        Assert.Equal("client-limit", (await (await admin.SendAsync(HttpMethod.Post, "/api/v1/clients", extra)).ProblemAsync()).Code);
        await admin.SendOkAsync(HttpMethod.Patch, $"/api/v1/clients/{ids[0]}", new { active = false });
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/clients", extra, HttpStatusCode.Created);
        Assert.Equal("client-limit", (await (await admin.SendAsync(HttpMethod.Patch, $"/api/v1/clients/{ids[0]}", new { active = true })).ProblemAsync()).Code);
    }

    [Fact]
    public async Task Records_follow_their_requester_staff_see_the_clients_they_serve_and_the_switcher_narrows_every_list()
    {
        var tenant = await database.CreateTenantAsync("t1own");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var alpha = await admin.ClientAsync("alpha");
        var beta = await admin.ClientAsync("beta");
        var (inAlpha, inBeta, inOwn) = (await database.CreateUserAsync(tenant, BuiltInRoles.Requester), await database.CreateUserAsync(tenant, BuiltInRoles.Requester), await database.CreateUserAsync(tenant, BuiltInRoles.Requester));
        await admin.AssignAsync("user", inAlpha.Id, alpha);
        await admin.AssignAsync("user", inBeta.Id, beta);
        var agentUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        using var agent = _factory.ForTenant(tenant).As(agentUser);
        using var alphaPerson = _factory.ForTenant(tenant).As(inAlpha);
        using var betaPerson = _factory.ForTenant(tenant).As(inBeta);
        using var ownPerson = _factory.ForTenant(tenant).As(inOwn);
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{alpha}/access", new { userIds = new[] { agentUser.Id } });

        var fromAlpha = IncidentApi.IdOf(await alphaPerson.CreateAsync(new { title = "alpha" }));
        var fromBeta = IncidentApi.IdOf(await betaPerson.CreateAsync(new { title = "beta" }));
        await ownPerson.CreateAsync(new { title = "own" });

        // Staff see the organisation's own records and those of the clients they serve; administrators all.
        Assert.Equal(["alpha", "own"], Titles(await agent.SendOkAsync(HttpMethod.Get, "/api/v1/incidents")));
        Assert.Equal(["alpha", "beta", "own"], Titles(await admin.SendOkAsync(HttpMethod.Get, "/api/v1/incidents")));
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync(IncidentApi.Of(fromBeta), Ct)).StatusCode);

        // The client switcher: one client, the organisation's own, or all; a client one does not serve does not exist.
        Assert.Equal(["alpha"], Titles(await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/incidents?client={alpha}")));
        Assert.Equal(["own"], Titles(await admin.SendOkAsync(HttpMethod.Get, "/api/v1/incidents?client=own")));
        Assert.Empty(Titles(await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/incidents?client={beta}")));
        Assert.Equal("client-not-found", (await (await agent.SendAsync(HttpMethod.Post, $"/api/v1/problems?client={beta}", new { title = "x" })).ProblemAsync()).Code);
        Assert.Equal(["Client alpha"], (await agent.SendOkAsync(HttpMethod.Get, "/api/v1/me"))["clients"]!.AsArray().Select(c => (string)c!["name"]!["en"]!));
        Assert.Equal(alpha.ToString(), (string?)(await alphaPerson.SendOkAsync(HttpMethod.Get, "/api/v1/me"))["clientId"]);

        // The chip on each record: whose it is, only for what the caller sees.
        var whose = await agent.ArrayAsync($"/api/v1/client-assignments/ticket?ids={fromAlpha},{fromBeta}");
        Assert.Equal((fromAlpha.ToString(), alpha.ToString()), ((string?)Assert.Single(whose)!["id"], (string?)whose[0]!["clientId"]));

        // A client's people find only each other when a form asks for a person.
        var found = await alphaPerson.ArrayAsync("/api/v1/forms/people?q=Test");
        Assert.Equal([inAlpha.Id.ToString()], found.Select(p => (string?)p!["id"]));

        // Moving a person moves nothing they raised; staff cannot be given to a client.
        await admin.AssignAsync("user", inAlpha.Id, beta);
        Assert.Equal(alpha.ToString(), (string?)(await admin.ArrayAsync($"/api/v1/client-assignments/ticket?ids={fromAlpha}"))[0]!["clientId"]);
        Assert.Equal("person-is-staff", (await (await admin.SendAsync(HttpMethod.Put, $"/api/v1/client-assignments/user/{agentUser.Id}", new { clientId = alpha })).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Put, $"/api/v1/client-assignments/user/{inOwn.Id}", new { clientId = alpha })).StatusCode);
        var audit = await database.AuditAsync(tenant);
        Assert.Contains(audit, e => e.Metadata is { } m && m.Contains($"\"clientId\": \"{alpha}\"", StringComparison.Ordinal) && e.Action.StartsWith("ticket", StringComparison.Ordinal));

        // The people of a client that is no longer active cannot use Zelvo.
        await admin.SendOkAsync(HttpMethod.Patch, $"/api/v1/clients/{beta}", new { active = false });
        Assert.False((await betaPerson.SendAsync(HttpMethod.Get, "/api/v1/incidents")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Tickets_go_only_to_groups_and_people_who_serve_their_client()
    {
        var tenant = await database.CreateTenantAsync("t1route");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var alpha = await admin.ClientAsync("alpha", "alpha.example");
        var person = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        await admin.AssignAsync("user", person.Id, alpha);
        using var requester = _factory.ForTenant(tenant).As(person);
        var servingUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        var otherUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        var serving = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/groups", new { name = new { en = "Serving" } }, HttpStatusCode.Created)).Id();
        var general = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/groups", new { name = new { en = "General" } }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/groups/{serving}/members/{servingUser.Id}", new { isLead = false });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/groups/{general}/members/{otherUser.Id}", new { isLead = false });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{alpha}/access", new { groupIds = new[] { serving } });
        Assert.Equal([serving.ToString()], (await admin.ArrayAsync($"/api/v1/groups?servesClient={alpha}")).Select(g => (string?)g!["id"]));

        // The default group does not serve the client, so its ticket waits without a group.
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/assignment-rules/default", new { groupId = general, method = "GroupQueue" });
        var incident = IncidentApi.IdOf(await requester.CreateAsync(new { title = "No mail" }));
        Assert.Null((await admin.GetIncidentAsync(incident))["group"]);
        var refused = await admin.SendAsync(HttpMethod.Put, $"/api/v1/incidents/{incident}/assignment", new { groupId = general });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "not-serving-client"), (refused.StatusCode, (await refused.ProblemAsync()).Code));
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{incident}/assignment", new { groupId = serving, assigneeId = servingUser.Id });
        using var servingAgent = _factory.ForTenant(tenant).As(servingUser);
        Assert.Equal("No mail", (string?)(await servingAgent.GetIncidentAsync(incident))["title"]);

        // What is made from the client's records is the client's.
        var problem = await admin.SendOkAsync(HttpMethod.Post, "/api/v1/problems", new { title = "Mail server", incidentIds = new[] { incident } }, HttpStatusCode.Created);
        Assert.Equal(alpha.ToString(), (string?)(await admin.ArrayAsync($"/api/v1/client-assignments/ticket?ids={problem.Id()}"))[0]!["clientId"]);
        using var otherAgent = _factory.ForTenant(tenant).As(otherUser);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAgent.SendAsync(HttpMethod.Get, $"/api/v1/problems/{problem.Id()}")).StatusCode);
    }

    [Fact]
    public async Task Screen_recordings_and_cobrowse_sessions_stay_with_their_client()
    {
        var tenant = await database.CreateTenantAsync("t1rec");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var alpha = await admin.ClientAsync("alpha");
        var beta = await admin.ClientAsync("beta");
        var (alphaUser, betaUser) = (await database.CreateUserAsync(tenant, BuiltInRoles.Requester), await database.CreateUserAsync(tenant, BuiltInRoles.Requester));
        await admin.AssignAsync("user", alphaUser.Id, alpha);
        await admin.AssignAsync("user", betaUser.Id, beta);
        var (alphaLeadUser, betaLeadUser) = (await database.CreateUserAsync(tenant, BuiltInRoles.TeamLead), await database.CreateUserAsync(tenant, BuiltInRoles.TeamLead));
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{alpha}/access", new { userIds = new[] { alphaLeadUser.Id } });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{beta}/access", new { userIds = new[] { betaLeadUser.Id } });
        using var requester = _factory.ForTenant(tenant).As(alphaUser);
        using var otherRequester = _factory.ForTenant(tenant).As(betaUser);
        using var alphaLead = _factory.ForTenant(tenant).As(alphaLeadUser);
        using var betaLead = _factory.ForTenant(tenant).As(betaLeadUser);

        // A recording: its details and its content.
        var incident = IncidentApi.IdOf(await requester.CreateAsync(new { title = "Blank page" }));
        var content = new byte[64];
        new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }.CopyTo(content, 0);
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("video/webm");
        using var form = new MultipartFormDataContent { { file, "file", "screen-recording.webm" } };
        var upload = await requester.PostAsync(new Uri($"/api/v1/incidents/{incident}/attachments?recordingSeconds=42", UriKind.Relative), form, Ct);
        var recording = (await upload.Content.ReadFromJsonAsync<JsonObject>(Ct))!.Id();
        Assert.Equal(42, (int)Assert.Single(await alphaLead.ArrayAsync($"/api/v1/incidents/{incident}/attachments"))!["recordingSeconds"]!);
        foreach (var other in new[] { otherRequester, betaLead })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Get, $"/api/v1/incidents/{incident}/attachments")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Delete, $"/api/v1/incidents/{incident}/attachments/{recording}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Get, $"/api/v1/incidents/{incident}/attachments/{recording}/content")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await betaLead.SendAsync(HttpMethod.Post, $"/api/v1/incidents/{incident}/recording-requests")).StatusCode);

        // Co-browse: from the ticket, by the code, and the leads' list of every session.
        Assert.Equal(HttpStatusCode.NotFound, (await betaLead.SendAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { ticketId = incident })).StatusCode);
        var code = (string)(await requester.SendOkAsync(HttpMethod.Post, "/api/v1/me/cobrowse/code", null, HttpStatusCode.Created))["code"]!;
        var stranger = await betaLead.SendAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { code });
        Assert.False(stranger.IsSuccessStatusCode, "An agent who does not serve the client joined with its code.");
        var session = (await alphaLead.SendOkAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { code }, HttpStatusCode.Created)).Id();
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{session}/accept");
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{session}/events",
            new { events = new object[] { new { type = 2, timestamp = 1, data = new { source = 0 } } }, path = "/en", masked = false, snapshot = true });
        Assert.Single((await alphaLead.SendOkAsync(HttpMethod.Get, $"/api/v1/cobrowse/sessions/{session}/events"))["items"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await betaLead.SendAsync(HttpMethod.Get, $"/api/v1/cobrowse/sessions/{session}/events")).StatusCode);
        Assert.Contains(session.ToString(), await alphaLead.GetStringAsync(new Uri("/api/v1/cobrowse/sessions", UriKind.Relative), Ct), StringComparison.Ordinal);
        Assert.DoesNotContain(session.ToString(), await betaLead.GetStringAsync(new Uri("/api/v1/cobrowse/sessions", UriKind.Relative), Ct), StringComparison.Ordinal);

        // The database refuses it too, whatever the code asks for.
        await using var connection = await database.OpenAppConnectionAsync(tenant.Id);
        await using (var scope = new NpgsqlCommand("SELECT set_config('zelvo.client_scope', @scope, false)", connection))
        {
            scope.Parameters.AddWithValue("scope", beta.ToString());
            await scope.ExecuteNonQueryAsync(Ct);
        }

        await using var count = new NpgsqlCommand(
            "SELECT (SELECT count(*) FROM cobrowse_sessions) + (SELECT count(*) FROM cobrowse_events) + (SELECT count(*) FROM ticket_attachments) + (SELECT count(*) FROM tickets)", connection);
        Assert.Equal(0L, (long)(await count.ExecuteScalarAsync(Ct))!);
    }

    /// <summary>Every tenant-owned table is in the client partition or named as set-up without clients, so a new table must choose.</summary>
    [Fact]
    public async Task Every_tenant_owned_table_is_in_the_client_partition_or_listed_as_shared()
    {
        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT c.relname, EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid AND p.polname = 'client_isolation' AND NOT p.polpermissive)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind = 'r'
              AND EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped)
            ORDER BY c.relname
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var wrong = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            var (table, partitioned) = (reader.GetString(0), reader.GetBoolean(1));
            if (partitioned == ClientPartition.WithoutClient.ContainsKey(table))
            {
                wrong.Add($"{table}: {(partitioned ? "has a client policy but is listed as shared" : "no client policy and not listed")}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }
}
