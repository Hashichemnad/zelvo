using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Tests;

/// <summary>Each client's own portal, administrator, arrival and departure (module 30, task T2).</summary>
public sealed class ClientExperienceTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database).WithMasterKey().WithSetting("AttachmentScanning:Enabled", "false");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private HttpClient Portal(Tenant tenant, Guid client)
    {
        var http = _factory.ForTenant(tenant);
        http.DefaultRequestHeaders.Add("X-Zelvo-Client", client.ToString("D"));
        return http;
    }

    private async Task<(TestUser User, HttpClient Http)> PersonAsync(HttpClient admin, Tenant tenant, Guid client, string role = BuiltInRoles.Requester)
    {
        var user = await database.CreateUserAsync(tenant, role);
        await admin.AssignAsync("user", user.Id, client);
        return (user, _factory.ForTenant(tenant).As(user));
    }

    private async Task<long> CountAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<string> CodeAsync(HttpClient http, HttpMethod method, string path, object? body = null) => (await (await http.SendAsync(method, path, body)).ProblemAsync()).Code!;

    [Fact]
    public async Task A_client_has_its_own_look_wording_notice_and_web_address_and_uses_the_organisations_until_then()
    {
        var tenant = await database.CreateTenantAsync("t2look");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var alpha = await admin.ClientAsync("alpha");
        var beta = await admin.ClientAsync("beta");
        var (_, alphaHttp) = await PersonAsync(admin, tenant, alpha);
        var (_, betaHttp) = await PersonAsync(admin, tenant, beta);
        static object Look(string name, string colour) => new { productName = new { en = name, ar = name }, lightColour = colour, darkColour = "#f2b8c6", font = "cairo" };

        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/branding", Look("Provider", "#0b5394"));
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/settings/branding/publish", new { });
        // A client's look starts from the organisation's, under its own name.
        Assert.Equal("Client alpha", (string)(await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/settings/branding?client={alpha}"))["draft"]!["productName"]!["en"]!);
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/settings/branding?client={alpha}", Look("Alpha help", "#7a1f3d"));
        async Task<string> NameAsync(HttpClient http) => (string)(await http.SendOkAsync(HttpMethod.Get, "/api/v1/branding"))["productName"]!["en"]!;
        Assert.Equal("Provider", await NameAsync(alphaHttp));
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/settings/branding/publish?client={alpha}", new { });
        using var alphaPortal = Portal(tenant, alpha);
        using var betaPortal = Portal(tenant, beta);
        using var visitor = _factory.ForTenant(tenant);
        Assert.Equal(["Alpha help", "Alpha help", "Provider", "Provider", "Provider"],
            [await NameAsync(alphaHttp), await NameAsync(alphaPortal), await NameAsync(betaHttp), await NameAsync(betaPortal), await NameAsync(visitor)]);

        // The privacy notice: the client's own for its people and visitors.
        static object Notice(string text) => new { title = new { en = text, ar = text }, body = new { en = text, ar = text } };
        foreach (var (query, text) in new[] { ("", "Provider notice"), ($"?client={alpha}", "Alpha notice") })
        {
            await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/privacy/notices/draft{query}", Notice(text));
            await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/privacy/notices/draft/publish{query}", new { });
        }

        async Task<string> NoticeAsync(HttpClient http) => (string)(await http.SendOkAsync(HttpMethod.Get, "/api/v1/privacy/notice"))["title"]!["en"]!;
        Assert.Equal(["Alpha notice", "Alpha notice", "Provider notice", "Provider notice"],
            [await NoticeAsync(alphaHttp), await NoticeAsync(alphaPortal), await NoticeAsync(betaHttp), await NoticeAsync(visitor)]);
        Assert.Equal("Alpha notice", (string)(await alphaHttp.SendOkAsync(HttpMethod.Get, "/api/v1/me/privacy"))["notice"]!["title"]!["en"]!);

        // Wording: the organisation's stays as it was.
        var template = new { subject = new { en = "Alpha got {{ticket.number}}" }, inApp = new { en = "Alpha got it" }, body = new { en = "Alpha got it" }, action = new { en = "Open" } };
        Assert.True((bool)(await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/notifications/templates/incident.received?client={alpha}", template))["customised"]!);
        bool Customised(JsonObject settings) => (bool)settings["events"]!.AsArray().Single(e => (string)e!["eventType"]! == "incident.received")!["customised"]!;
        Assert.True(Customised(await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/notifications/settings?client={alpha}")));
        Assert.False(Customised(await admin.SendOkAsync(HttpMethod.Get, "/api/v1/notifications/settings")));
        Assert.Equal("client-not-found", await CodeAsync(admin, HttpMethod.Get, $"/api/v1/notifications/settings?client={Guid.NewGuid()}"));

        // The web address names the tenant and the client once it is verified; a made-up client in the header is refused.
        const string Host = "help.alpha-t2look.example";
        var domain = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/settings/branding/domains?client={alpha}", new { host = Host }, HttpStatusCode.Created);
        Assert.Equal(alpha.ToString(), (string)domain["clientId"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.SendAsync(HttpMethod.Get, $"/api/v1/platform/hosts/{Host}")).StatusCode);
        await database.ExecuteAsOwnerAsync("UPDATE tenant_domains SET status = 'Verified', verified_at = now() WHERE host = @h", ("h", Host));
        var served = await visitor.SendOkAsync(HttpMethod.Get, $"/api/v1/platform/hosts/{Host}");
        Assert.Equal((tenant.Slug, alpha.ToString()), ((string)served["tenant"]!, (string)served["client"]!));
        using var odd = _factory.ForTenant(tenant);
        odd.DefaultRequestHeaders.Add("X-Zelvo-Client", "alpha");
        Assert.Equal("client-invalid", await CodeAsync(odd, HttpMethod.Get, "/api/v1/branding"));
        using var unknown = Portal(tenant, Guid.NewGuid());
        Assert.NotEqual("Alpha help", (await unknown.SendAsync(HttpMethod.Get, "/api/v1/branding")).IsSuccessStatusCode ? await NameAsync(unknown) : "refused");
    }

    [Fact]
    public async Task A_client_administrator_manages_their_own_people_and_reads_their_own_reports_only()
    {
        var tenant = await database.CreateTenantAsync("t2admin");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var alpha = await admin.ClientAsync("alpha");
        var beta = await admin.ClientAsync("beta");
        var (alphaUser, alphaRequester) = await PersonAsync(admin, tenant, alpha);
        var (betaUser, betaRequester) = await PersonAsync(admin, tenant, beta);
        var (_, boss) = await PersonAsync(admin, tenant, alpha, BuiltInRoles.ClientAdmin);
        var staff = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        await alphaRequester.CreateAsync(new { title = "Alpha printer" });
        await betaRequester.CreateAsync(new { title = "Beta printer 1" });
        await betaRequester.CreateAsync(new { title = "Beta printer 2" });

        // People: their own client's, with a client's roles.
        var people = await boss.SendOkAsync(HttpMethod.Get, "/api/v1/users?pageSize=100");
        Assert.Equal(2, (int)people["totalCount"]!);
        Assert.Equal(["approver", "client-admin", "requester"], (await boss.ArrayAsync("/api/v1/users/assignable-roles")).Select(r => (string)r!["key"]!).Order(StringComparer.Ordinal));
        var added = await boss.SendOkAsync(HttpMethod.Post, "/api/v1/users", new { email = "new@alpha-t2.example", displayName = "New person", roles = new[] { "requester", "approver" } }, HttpStatusCode.Created);
        await using (var db = TestData.AppContext(database, tenant))
        {
            Assert.Equal(alpha, await db.Users.Where(u => u.Id == added.Id()).Select(u => u.ClientId).SingleAsync(Ct));
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await boss.SendAsync(HttpMethod.Post, "/api/v1/users", new { email = "agent@alpha-t2.example", roles = new[] { "agent" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await boss.SendAsync(HttpMethod.Put, $"/api/v1/users/{alphaUser.Id}/roles", new { roles = new[] { "tenant-admin" } })).StatusCode);
        foreach (var other in new[] { betaUser.Id, staff.Id })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await boss.SendAsync(HttpMethod.Get, $"/api/v1/users/{other}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await boss.SendAsync(HttpMethod.Put, $"/api/v1/users/{other}/roles", new { roles = new[] { "requester" } })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await boss.SendAsync(HttpMethod.Post, $"/api/v1/users/{other}/sign-out")).StatusCode);
        }

        // Reports: their own figures, none about the organisation's staff.
        Assert.Equal("Client", (string)(await boss.SendOkAsync(HttpMethod.Get, "/api/v1/reports/scope"))["mode"]!);
        Assert.Equal(1, (int)(await boss.SendOkAsync(HttpMethod.Get, "/api/v1/reports/overview"))["created"]!);
        Assert.Equal(3, (int)(await admin.SendOkAsync(HttpMethod.Get, "/api/v1/reports/overview"))["created"]!);
        foreach (var kind in new[] { "agents", "improvement" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await boss.SendAsync(HttpMethod.Get, $"/api/v1/reports/{kind}")).StatusCode);
        }

        // The organisation's settings and the clients themselves are not theirs.
        foreach (var path in new[] { "/api/v1/clients", "/api/v1/settings/branding", "/api/v1/roles", "/api/v1/notifications/settings", "/api/v1/groups", "/api/v1/audit/events" })
        {
            Assert.True((await boss.SendAsync(HttpMethod.Get, path)).StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, path);
        }

        // Tickets as any requester: only those they raised.
        Assert.Equal(0, (int)(await boss.SendOkAsync(HttpMethod.Get, "/api/v1/incidents"))["totalCount"]!);
        Assert.Equal(HttpStatusCode.Forbidden, (await boss.SendAsync(HttpMethod.Put, "/api/v1/settings/status-page", new { enabled = true })).StatusCode);
        // The role is only for people of a client.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, $"/api/v1/users/{staff.Id}/roles", new { roles = new[] { "client-admin" } })).StatusCode);
    }

    [Fact]
    public async Task A_clients_own_directory_signs_its_people_in_beside_the_organisations()
    {
        var tenant = await database.CreateTenantAsync("t2idp");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var alpha = await admin.ClientAsync("alpha");
        await admin.ClientAsync("beta");
        object Directory() => new
        {
            kind = "EntraId", name = "Directory", credential = Guid.NewGuid().ToString("N"),
            entra = new { directoryId = Guid.NewGuid().ToString(), clientId = Guid.NewGuid().ToString(), signIn = true },
        };
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/connectors", Directory(), HttpStatusCode.Created);
        var own = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/connectors?client={alpha}", Directory(), HttpStatusCode.Created);
        // One sign-in of each kind per client.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, $"/api/v1/connectors?client={alpha}", Directory())).StatusCode);
        Assert.Equal([null, "alpha"], _factory.Keycloak.DirectorySignInCalls.Where(c => c.SignIn is not null).Select(c => c.ClientKey).Distinct());
        Assert.Contains("entra-alpha", own.ToJsonString(), StringComparison.Ordinal);

        using var portal = Portal(tenant, alpha);
        using var visitor = _factory.ForTenant(tenant);
        Assert.Equal("entra-alpha", (string)(await portal.SendOkAsync(HttpMethod.Get, "/api/v1/identity/sign-in-methods"))["directory"]!);
        Assert.Null((await visitor.SendOkAsync(HttpMethod.Get, "/api/v1/identity/sign-in-methods"))["directory"]);
    }

    [Fact]
    public async Task A_new_client_gets_an_administrator_by_a_one_time_link_and_its_own_department()
    {
        var tenant = await database.CreateTenantAsync("t2start");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        using var visitor = _factory.ForTenant(tenant);
        var alpha = await admin.ClientAsync("alpha");
        var staff = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        var path = $"/api/v1/clients/{alpha}/administrators";

        var first = await admin.SendOkAsync(HttpMethod.Post, path, new { email = "Boss@alpha-start.example", displayName = "Alpha Boss" }, HttpStatusCode.Created);
        var second = await admin.SendOkAsync(HttpMethod.Post, path, new { email = "boss@alpha-start.example" }, HttpStatusCode.Created);
        Assert.Equal((string)first["userId"]!, (string)second["userId"]!);
        async Task<HttpStatusCode> CheckAsync(JsonObject answer) => (await visitor.SendAsync(HttpMethod.Post, "/api/v1/identity/account-setup/check", new { token = (string)answer["token"]! })).StatusCode;
        Assert.Equal(HttpStatusCode.NotFound, await CheckAsync(first));
        Assert.Equal(HttpStatusCode.OK, await CheckAsync(second));
        await using (var db = TestData.AppContext(database, tenant))
        {
            var boss = await db.Users.Include(u => u.Roles).ThenInclude(r => r.Role).SingleAsync(u => u.Email == "boss@alpha-start.example", Ct);
            Assert.Equal(alpha, boss.ClientId);
            Assert.Contains(boss.Roles, r => r.Role!.Key == BuiltInRoles.ClientAdmin);
            // Only the hash of the token is kept.
            Assert.DoesNotContain(await db.AccountSetupLinks.Select(l => l.TokenHash).ToListAsync(Ct), h => h == (string)second["token"]!);
            var staffEmail = await db.Users.Where(u => u.Id == staff.Id).Select(u => u.Email).SingleAsync(Ct);
            Assert.Equal("person-not-of-client", await CodeAsync(admin, HttpMethod.Post, path, new { email = staffEmail }));
        }

        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/setup/templates/it-service-desk/apply?client={alpha}", new { }, HttpStatusCode.Created);
        await using var made = TestData.AppContext(database, tenant);
        Assert.True(await made.SlaPolicies.AnyAsync(Ct));
        Assert.True(await made.SlaPolicies.AllAsync(p => p.ClientId == alpha, Ct));
        var groups = (await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/clients/{alpha}"))["groups"]!.AsArray();
        Assert.Equal(await made.SupportGroups.CountAsync(Ct), groups.Count);
    }

    [Fact]
    public async Task A_client_that_leaves_takes_its_data_and_is_then_erased_without_touching_anything_else()
    {
        const string Secret = "XXONLYSTAFFXX";
        var tenant = await database.CreateTenantAsync("t2leave");
        var adminUser = await database.CreateUserAsync(tenant, BuiltInRoles.TenantAdmin);
        using var admin = _factory.ForTenant(tenant).As(adminUser);
        var alpha = await admin.ClientAsync("alpha");
        var beta = await admin.ClientAsync("beta");
        var (alphaUser, alphaHttp) = await PersonAsync(admin, tenant, alpha);
        var (_, betaHttp) = await PersonAsync(admin, tenant, beta);
        var alphaTicket = IncidentApi.IdOf(await alphaHttp.CreateAsync(new { title = "Alpha outage", description = "Alpha details" }));
        await betaHttp.CreateAsync(new { title = "Beta outage" });
        await admin.CreateAsync(new { title = "Own outage" });
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/incidents/{alphaTicket}/comments", new { body = "We are on it", visibility = "Public" }, HttpStatusCode.Created);
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/incidents/{alphaTicket}/comments", new { body = Secret, visibility = "Internal" }, HttpStatusCode.Created);
        // Task T3: time is the client's to take along, what staff wrote about it is not.
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/time-entries", new { ticketId = alphaTicket, minutes = 37, workType = "on-site", note = Secret }, HttpStatusCode.Created);
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/me/timer", new { ticketId = alphaTicket }, HttpStatusCode.Created);
        await admin.SendAsync(HttpMethod.Put, $"/api/v1/clients/{alpha}/contracts/2026-01", new { hoursPerMonth = 10 });
        using (var file = new MultipartFormDataContent())
        {
            file.Add(new ByteArrayContent("Alpha notes"u8.ToArray()) { Headers = { ContentType = new("text/plain") } }, "file", "alpha.txt");
            Assert.Equal(HttpStatusCode.Created, (await alphaHttp.PostAsync(new Uri($"/api/v1/incidents/{alphaTicket}/attachments", UriKind.Relative), file, Ct)).StatusCode);
        }

        var password = Guid.NewGuid().ToString("N");
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/connectors?client={alpha}", new
        {
            kind = "EntraId", name = "Alpha directory", credential = password,
            entra = new { directoryId = Guid.NewGuid().ToString(), clientId = Guid.NewGuid().ToString(), signIn = true },
        }, HttpStatusCode.Created);

        using var response = await admin.SendAsync(HttpMethod.Post, $"/api/v1/clients/{alpha}/export");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (var zip = new ZipArchive(await response.Content.ReadAsStreamAsync(Ct), ZipArchiveMode.Read))
        {
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in zip.Entries)
            {
                using var reader = new StreamReader(await entry.OpenAsync(Ct));
                texts[entry.FullName] = await reader.ReadToEndAsync(Ct);
            }

            Assert.Equal("zelvo-client-data/1", (string)JsonNode.Parse(texts["client.json"])!["format"]!);
            Assert.Contains("Alpha outage", texts["data/tickets.json"], StringComparison.Ordinal);
            Assert.Contains("We are on it", texts["data/ticket_comments.json"], StringComparison.Ordinal);
            Assert.Contains("\"minutes\": 37", texts["data/time_entries.json"], StringComparison.Ordinal);
            Assert.Contains(texts, t => t.Key.StartsWith("files/", StringComparison.Ordinal) && t.Value == "Alpha notes");
            foreach (var (name, text) in texts)
            {
                foreach (var never in new[] { Secret, password, "Beta outage", "Own outage", adminUser.Email, "\"credential" })
                {
                    Assert.False(text.Contains(never, StringComparison.OrdinalIgnoreCase), $"{never} in {name}");
                }
            }
        }

        // Erasing: only an inactive client, and only with its key typed again.
        Assert.Equal("client-active", await CodeAsync(admin, HttpMethod.Post, $"/api/v1/clients/{alpha}/erase", new { key = "alpha" }));
        await admin.SendOkAsync(HttpMethod.Patch, $"/api/v1/clients/{alpha}", new { active = false });
        Assert.Equal(HttpStatusCode.Forbidden, (await alphaHttp.SendAsync(HttpMethod.Get, "/api/v1/me/tickets")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, $"/api/v1/clients/{alpha}/erase", new { key = "beta" })).StatusCode);
        var audited = await CountAsync("SELECT count(*) FROM audit_events WHERE client_id = @c", ("c", alpha));
        Assert.True(audited > 0);
        var erased = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/clients/{alpha}/erase", new { key = "alpha" });
        Assert.True((int)erased["rows"]! > 5);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(HttpMethod.Get, $"/api/v1/clients/{alpha}")).StatusCode);

        await using (var connection = new NpgsqlConnection(database.OwnerConnectionString))
        {
            await connection.OpenAsync(Ct);
            var tables = new List<string>();
            await using (var list = new NpgsqlCommand("SELECT table_name FROM information_schema.columns WHERE table_schema = 'public' AND column_name = 'client_id' AND data_type = 'uuid' AND table_name <> 'audit_events'", connection))
            await using (var reader = await list.ExecuteReaderAsync(Ct))
            {
                while (await reader.ReadAsync(Ct))
                {
                    tables.Add(reader.GetString(0));
                }
            }

            foreach (var table in tables)
            {
                Assert.Equal((table, 0L), (table, await CountAsync($"SELECT count(*) FROM {table} WHERE client_id = @c", ("c", alpha))));
            }
        }

        // The audit log stays; the other client and the organisation keep everything.
        Assert.Equal(audited, await CountAsync("SELECT count(*) FROM audit_events WHERE client_id = @c AND action <> 'client.erased'", ("c", alpha)));
        Assert.Contains(_factory.Keycloak.DeletedUsers, d => d.Subject == alphaUser.Subject);
        var left = await admin.SendOkAsync(HttpMethod.Get, "/api/v1/incidents?sort=title");
        Assert.Equal(["Beta outage", "Own outage"], left["items"]!.AsArray().Select(i => (string)i!["title"]!));
    }
}
