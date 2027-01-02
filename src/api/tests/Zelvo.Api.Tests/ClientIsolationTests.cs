using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Data.Clients;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Tests;

/// <summary>Requests to the clients API (module 30, task T1).</summary>
internal static class ClientApi
{
    public static async Task<Guid> ClientAsync(this HttpClient admin, string key, params string[] domains)
    {
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/client-mode", new { enabled = true });
        return (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/clients",
            new { key, name = new { en = $"Client {key}", ar = $"العميل {key}" }, emailDomains = domains }, HttpStatusCode.Created)).Id();
    }

    public static Task<JsonObject> AssignAsync(this HttpClient admin, string kind, Guid id, Guid? clientId, IReadOnlyList<Guid>? offeredTo = null) =>
        admin.SendOkAsync(HttpMethod.Put, $"/api/v1/client-assignments/{kind}/{id}", new { clientId, offeredTo });
}

/// <summary>
/// The clients of a multi-client tenant never see each other (module 30, task T1). A client's
/// records of every kind are made with a marker in their texts; then every read the API
/// documents is tried with their ids, and every list without, by an agent and an administrator's
/// role limited to the other client, the other client's requester and the other client's
/// integration: never the marker, never an id. Every documented write is tried too, and nothing of
/// the client may change.
/// </summary>
public sealed class ClientIsolationTests(DatabaseFixture database) : IAsyncDisposable
{
    private const string Marker = "ZZALPHAZZ";

    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database).WithMasterKey().WithSetting("AttachmentScanning:Enabled", "false").WithSetting("OpenApi:Enabled", "true");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private sealed record World(Tenant Tenant, HttpClient Admin, Guid Alpha, Guid Beta, HttpClient AlphaRequester, HttpClient AlphaAgent, IReadOnlyList<(string Name, HttpClient Http)> Others,
        Dictionary<string, Guid> Ids);

    private static object Text(string text) => new { en = $"{Marker} {text}", ar = $"{Marker} {text} ع" };

    private async Task<World> WorldAsync(string slug)
    {
        var tenant = await database.CreateTenantAsync(slug);
        var adminUser = await database.CreateUserAsync(tenant, BuiltInRoles.TenantAdmin);
        var admin = _factory.ForTenant(tenant).As(adminUser);
        var alpha = await admin.ClientAsync("alpha");
        var beta = await admin.ClientAsync("beta");

        var alphaUser = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        var betaUser = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        // Task T2: the other client's own administrator, and a visitor of its portal.
        var betaAdminUser = await database.CreateUserAsync(tenant, BuiltInRoles.ClientAdmin);
        await admin.AssignAsync("user", alphaUser.Id, alpha);
        await admin.AssignAsync("user", betaAdminUser.Id, beta);
        await admin.AssignAsync("user", betaUser.Id, beta);
        var alphaAgentUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        var betaAgentUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        // Everything an administrator's role allows, but not all clients: the widest rights a person limited to one client can have.
        var wideRole = await WideRoleAsync(admin);
        var betaWideUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/users/{betaWideUser.Id}/roles", new { roles = new[] { BuiltInRoles.Agent, wideRole } });

        var alphaDesk = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/groups", new { name = new { en = "Alpha desk" } }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/groups/{alphaDesk}/members/{alphaAgentUser.Id}", new { isLead = true });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{alpha}/access", new { groupIds = new[] { alphaDesk } });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{beta}/access", new { userIds = new[] { betaAgentUser.Id, betaWideUser.Id } });

        var (key, integration) = await admin.CreateApiKeyAsync(BuiltInRoles.Agent, "incidents.read", "incidents.edit", "requests.read", "requests.edit", "cmdb.read", "assets.read",
            "knowledge.read", "problems.read", "changes.read", "voice.read", "users.read", "directory.read", "events.read", "reviews.read", "improvement.read");
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/client-assignments/integration/{integration}", new { access = "Listed", clientIds = new[] { beta } });

        var betaPortal = _factory.ForTenant(tenant);
        betaPortal.DefaultRequestHeaders.Add("X-Zelvo-Client", beta.ToString("D"));
        var world = new World(tenant, admin, alpha, beta, _factory.ForTenant(tenant).As(alphaUser), _factory.ForTenant(tenant).As(alphaAgentUser),
            [
                ("agent of beta", _factory.ForTenant(tenant).As(betaAgentUser)),
                ("wide role on beta", _factory.ForTenant(tenant).As(betaWideUser)),
                ("requester of beta", _factory.ForTenant(tenant).As(betaUser)),
                ("integration of beta", _factory.ForTenant(tenant).WithApiKey(key)),
                ("administrator of beta", _factory.ForTenant(tenant).As(betaAdminUser)),
                ("visitor", _factory.ForTenant(tenant)),
                ("visitor of beta", betaPortal),
            ],
            new Dictionary<string, Guid>(StringComparer.Ordinal) { ["user"] = alphaUser.Id, ["client"] = alpha });
        await FillAsync(world, alphaDesk, alphaAgentUser);
        return world;
    }

    private static async Task<string> WideRoleAsync(HttpClient admin)
    {
        var catalog = await admin.SendOkAsync(HttpMethod.Get, "/api/v1/roles");
        var permissions = catalog["items"]!.AsArray().Single(r => (string)r!["key"]! == BuiltInRoles.TenantAdmin)!["permissions"]!.AsArray()
            .Select(p => (string)p!).Where(p => p is not "clients.all" and not "clients.manage").ToList();
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/roles", new { key = "one-client-admin", name = new { en = "One client" }, permissions, requiresMfa = false }, HttpStatusCode.Created);
        return "one-client-admin";
    }

    private static MultipartFormDataContent Video()
    {
        var content = new byte[64];
        new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }.CopyTo(content, 0);
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("video/webm");
        return new MultipartFormDataContent { { file, "file", $"{Marker}-recording.webm" } };
    }

    // Some answers wrap the new record: { "article": { "id": … } }.
    private static Guid IdIn(JsonObject answer) =>
        Guid.Parse((string)(answer["id"] ?? answer.Select(p => (p.Value as JsonObject)?["id"]).First(i => i is not null))!);

    /// <summary>One record of every kind for alpha, by its requester, its agent and the administrator working for it.</summary>
    private async Task FillAsync(World w, Guid desk, TestUser agentUser)
    {
        var (admin, requester, agent, ids) = (w.Admin, w.AlphaRequester, w.AlphaAgent, w.Ids);
        var forAlpha = $"?client={w.Alpha}";
        var refused = new List<string>();
        async Task<Guid> Make(string kind, string path, object body)
        {
            var response = await admin.SendAsync(HttpMethod.Post, $"/api/v1/{path}{forAlpha}", body);
            var answer = await response.Content.ReadAsStringAsync(Ct);
            if (response.StatusCode != HttpStatusCode.Created)
            {
                refused.Add($"{path}: {(int)response.StatusCode} {answer}");
                return Guid.Empty;
            }

            return ids[kind] = IdIn(JsonNode.Parse(answer)!.AsObject());
        }

        // Tickets of every record type.
        var incident = ids["incident"] = IncidentApi.IdOf(await requester.CreateAsync(new { title = $"{Marker} incident", description = $"{Marker} details" }));
        await agent.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{incident}/assignment", new { groupId = desk, assigneeId = agentUser.Id });
        await agent.SendOkAsync(HttpMethod.Post, $"/api/v1/incidents/{incident}/comments", new { body = $"{Marker} reply", visibility = "Public" }, HttpStatusCode.Created);
        var upload = await requester.PostAsync(new Uri($"/api/v1/incidents/{incident}/attachments?recordingSeconds=42", UriKind.Relative), Video(), Ct);
        Assert.True(upload.StatusCode == HttpStatusCode.Created, await upload.Content.ReadAsStringAsync(Ct));
        ids["recording"] = Guid.Parse((string)(await upload.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!);
        ids["voice"] = (await requester.SendOkAsync(HttpMethod.Post, "/api/v1/customer-voice", new { type = "Complaint", title = $"{Marker} complaint", description = "x" }, HttpStatusCode.Created)).Id();
        ids["problem"] = (await agent.SendOkAsync(HttpMethod.Post, "/api/v1/problems", new { title = $"{Marker} problem", incidentIds = new[] { incident } }, HttpStatusCode.Created)).Id();
        await Make("change", "changes", new
        {
            kind = "Normal", title = $"{Marker} change", plannedStart = DateTimeOffset.UtcNow.AddDays(2), plannedEnd = DateTimeOffset.UtcNow.AddDays(2).AddHours(1),
            implementationPlan = Marker, backoutPlan = Marker,
        });
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/record-types", new
        {
            key = "visit", name = new { en = "Visit" }, numberPrefix = "VIS", portalEntry = true,
            states = new object[]
            {
                new { key = "new", name = new { en = "New" }, category = "New" }, new { key = "done", name = new { en = "Done" }, category = "Resolved" },
                new { key = "closed", name = new { en = "Closed" }, category = "Closed" },
            },
        }, HttpStatusCode.Created);
        ids["record"] = (await requester.SendOkAsync(HttpMethod.Post, "/api/v1/records/visit", new { title = $"{Marker} visit" }, HttpStatusCode.Created)).Id();

        // A major incident resolved and reviewed, and a co-browse session under way.
        var major = ids["major"] = IncidentApi.IdOf(await requester.CreateAsync(new { title = $"{Marker} outage" }));
        await agent.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{major}/assignment", new { groupId = desk, assigneeId = agentUser.Id });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{major}/major", new { isMajor = true });
        await agent.MoveAsync(major, "InProgress");
        await agent.MoveAsync(major, "Resolved", notes: $"{Marker} fixed");
        ids["review"] = IdIn(await admin.SendOkAsync(HttpMethod.Post, "/api/v1/incident-reviews", new { incidentId = major }, HttpStatusCode.Created));
        var session = ids["cobrowse"] = (await agent.SendOkAsync(HttpMethod.Post, "/api/v1/cobrowse/sessions", new { ticketId = incident }, HttpStatusCode.Created)).Id();
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{session}/accept");
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/cobrowse/{session}/events",
            new { events = new object[] { new { type = 2, timestamp = 1, data = new { text = $"{Marker} page" } } }, path = "/en", masked = false, snapshot = true });

        // The CMDB, assets, events, the status page and set-up of the client's own.
        var classes = await admin.StandardClassesAsync();
        var service = await Make("item", "cmdb/items", new { classId = classes["business-service"], name = $"{Marker} service" });
        var laptop = await Make("laptop", "cmdb/items", new { classId = classes["laptop"], name = $"{Marker} laptop" });
        await Make("asset", "assets", new { configurationItemId = laptop, tag = "ZZALPHAZZ-1" });
        await Make("contract", "assets/contracts", new { kind = "Warranty", name = $"{Marker} warranty", endsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(200)), itemIds = new[] { laptop } });
        await Make("window", "maintenance-windows", new { title = Text("window"), startsAt = DateTimeOffset.UtcNow.AddDays(1), endsAt = DateTimeOffset.UtcNow.AddDays(2), configurationItemIds = new[] { service } });
        await Make("component", "status-page/components", new { configurationItemId = service, name = Text("component") });
        await Make("improvement", "improvement-items", new { title = Text("improvement") });
        await Make("department", "departments", new { name = Text("department") });
        await Make("location", "locations", new { name = Text("location") });
        await Make("calendar", "sla/calendars", new { name = Text("calendar"), timeZone = "Asia/Dubai", periods = (await admin.ArrayAsync("/api/v1/sla/calendar-templates"))[0]!["periods"]!.DeepClone() });
        await Make("customer-group", "sla/customer-groups", new { name = Text("group") });
        await Make("policy", "sla/policies", new { name = Text("policy"), targets = new[] { new { priority = 3, responseMinutes = 30, resolutionMinutes = 120 } } });
        await Make("catalog", "catalog/catalogs", new { key = "alpha", name = Text("catalog") });
        await Make("service", "catalog/services", new { code = "ZZALPHAZZ-S" });
        await Make("article", "knowledge/articles", new { title = Text("article"), body = Text("body"), summary = Text("summary"), visibility = "Internal" });
        ids["source"] = Guid.Parse((string)(await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/monitoring/sources{forAlpha}", new { name = $"{Marker} monitor", format = "Api", createRule = false }, HttpStatusCode.Created))["source"]!["id"]!);
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/events/alerts", new
        {
            sourceId = ids["source"], alerts = new[] { new { key = "k1", status = "firing", summary = $"{Marker} alert", severity = "critical", host = "alpha-1", labels = new { } } },
        }, HttpStatusCode.Accepted);
        var widget = await Make("widget", "chat/widgets", new { name = Text("chat"), greeting = Text("hello"), groupId = desk, allowedOrigins = Array.Empty<string>(), onPortal = true });
        // Task T3: time on its ticket, a running timer and its contract.
        ids["time"] = (await agent.SendOkAsync(HttpMethod.Post, "/api/v1/time-entries", new { ticketId = incident, minutes = 25, workType = "on-site", note = $"{Marker} work" }, HttpStatusCode.Created)).Id();
        await agent.SendOkAsync(HttpMethod.Post, "/api/v1/me/timer", new { ticketId = ids["voice"] }, HttpStatusCode.Created);
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{w.Alpha}/contracts/2026-01", new { hoursPerMonth = 10, overageNote = Text("beyond") });
        // Task T2: its look, wording, privacy notice and web address.
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/settings/branding{forAlpha}", new { productName = Text("desk"), lightColour = "#7a1f3d", darkColour = "#f2b8c6", font = "cairo" });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/notifications/templates/incident.received{forAlpha}", new { subject = Text("subject"), inApp = Text("in app"), body = Text("body"), action = Text("open") });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/privacy/notices/draft{forAlpha}", new { title = Text("notice"), body = Text("notice body") });
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/privacy/notices/draft/publish{forAlpha}", new { });
        await Make("domain", "settings/branding/domains", new { host = $"{Marker.ToLowerInvariant()}-{w.Tenant.Slug}.example" });
        Assert.True(refused.Count == 0, string.Join('\n', refused));
        await using var db = TestData.AppContext(database, w.Tenant);
        ids["alert-group"] = await db.AlertGroups.Select(g => g.Id).SingleAsync(Ct);
        ids["sla-target"] = widget;
        // Module 29: a finished run of a runbook on its incident and item, and a suggestion for it.
        var runbook = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/runbooks", new { key = "clean-up", name = new { en = "Clean up", ar = "تنظيف" }, description = new { en = "Cleans up.", ar = "ينظف." } }, HttpStatusCode.Created)).Id();
        var version = new Zelvo.Data.Runbooks.RunbookVersion { TenantId = w.Tenant.Id, RunbookId = runbook, Number = 1, ContentHash = new string('0', 64) };
        db.RunbookVersions.Add(version);
        var now = DateTimeOffset.UtcNow;
        var run = new Zelvo.Data.Runbooks.RunbookRun
        {
            TenantId = w.Tenant.Id, RunbookId = runbook, VersionId = version.Id, Number = $"{Marker}-RUN/1", ContentHash = version.ContentHash, Status = Zelvo.Data.Runbooks.RunbookRunStatus.Failed,
            TicketId = incident, ConfigurationItemId = service, AlertGroupId = ids["alert-group"], Error = $"{Marker} failed", FinishedAt = now,
        };
        db.RunbookRuns.Add(run);
        db.RunbookRunSteps.Add(new Zelvo.Data.Runbooks.RunbookRunStep { TenantId = w.Tenant.Id, RunId = run.Id, StepKey = "one", Phase = Zelvo.Data.Runbooks.RunbookPhase.Forward, Request = $"{Marker} request" });
        var suggestion = new Zelvo.Data.Runbooks.RunbookSuggestion { TenantId = w.Tenant.Id, RunbookId = runbook, VersionId = version.Id, TicketId = incident, Reason = $"{Marker} reason" };
        db.RunbookSuggestions.Add(suggestion);
        await db.SaveChangesAsync(Ct);
        (ids["runbook-run"], ids["runbook-suggestion"]) = (run.Id, suggestion.Id);
    }

    /// <summary>The operations of the OpenAPI document, by method.</summary>
    private async Task<List<(string Method, string Path, JsonNode Operation)>> OperationsAsync()
    {
        using var http = _factory.CreateClient();
        var document = JsonNode.Parse(await http.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative), Ct))!;
        return [.. document["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Where(o => o.Key is "get" or "post" or "put" or "patch" or "delete").Select(o => (o.Key, p.Key, o.Value!)))];
    }

    private static string Fill(string path, Guid id) =>
        System.Text.RegularExpressions.Regex.Replace(path, "\\{[^}]+\\}", m => m.Value switch
        {
            "{type}" => "visit", "{key}" => "visit", "{kind}" => "ticket", "{language}" => "en", _ => id.ToString(),
        });

    private static bool Leaks(string body, World w) =>
        body.Contains(Marker, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task Nothing_the_API_documents_shows_another_clients_records()
    {
        var world = await WorldAsync("iso-read");
        var gets = (await OperationsAsync()).Where(o => o.Method == "get" && !o.Path.Contains("/live", StringComparison.Ordinal) && !o.Path.EndsWith("/mcp", StringComparison.Ordinal)).Select(o => o.Path).ToList();
        var leaks = new System.Collections.Concurrent.ConcurrentBag<string>();
        var seenByAdmin = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        var checkedPaths = 0;
        // What a chat widget says about itself is public on purpose: the client embeds it in its own websites.
        gets.Remove("/api/v1/chat/widgets/{id}/public");

        // Lists: with and without the client asked for.
        var lists = gets.Where(p => !p.Contains('{', StringComparison.Ordinal)).ToList();
        await Parallel.ForEachAsync(lists, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = Ct }, async (path, ct) =>
        {
            var own = await world.Admin.GetAsync(new Uri(path, UriKind.Relative), ct);
            if (own.IsSuccessStatusCode && Leaks(await own.Content.ReadAsStringAsync(ct), world))
            {
                seenByAdmin[path] = true;
            }

            foreach (var (name, http) in world.Others)
            {
                foreach (var query in new[] { "", $"?client={world.Alpha}" })
                {
                    using var response = await http.GetAsync(new Uri(path + query, UriKind.Relative), ct);
                    var body = await response.Content.ReadAsStringAsync(ct);
                    Interlocked.Increment(ref checkedPaths);
                    if (Leaks(body, world) || (int)response.StatusCode >= 500 && own.IsSuccessStatusCode)
                    {
                        leaks.Add($"{name}: GET {path}{query} → {(int)response.StatusCode}");
                    }
                }
            }
        });

        // Single records: every id tried where the administrator finds it.
        var single = gets.Where(p => p.Contains('{', StringComparison.Ordinal)).SelectMany(p => world.Ids.Select(i => (Path: p, Id: i))).ToList();
        await Parallel.ForEachAsync(single, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = Ct }, async (one, ct) =>
        {
            var path = Fill(one.Path, one.Id.Value);
            using var own = await world.Admin.GetAsync(new Uri(path, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, ct);
            if (!own.IsSuccessStatusCode)
            {
                return;
            }

            var found = await own.Content.ReadAsStringAsync(ct);
            if (!Leaks(found, world))
            {
                return;
            }

            seenByAdmin[one.Path] = true;
            foreach (var (name, http) in world.Others)
            {
                using var response = await http.GetAsync(new Uri(path, UriKind.Relative), ct);
                Interlocked.Increment(ref checkedPaths);
                if (Leaks(await response.Content.ReadAsStringAsync(ct), world) || (int)response.StatusCode >= 500)
                {
                    leaks.Add($"{name}: GET {one.Path} ({one.Id.Key}) → {(int)response.StatusCode}");
                }
            }
        });

        Assert.True(leaks.IsEmpty, string.Join('\n', leaks.Order(StringComparer.Ordinal)));
        // The test is worth something only while the administrator does find the records in most places.
        TestContext.Current.SendDiagnosticMessage($"{checkedPaths} reads tried; the administrator finds the client's records at {seenByAdmin.Count} addresses.");
        Assert.True(seenByAdmin.Count >= 50, $"Only {seenByAdmin.Count}:\n" + string.Join('\n', seenByAdmin.Keys.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public async Task Nothing_the_API_documents_changes_another_clients_records()
    {
        var world = await WorldAsync("iso-write");
        var operations = (await OperationsAsync()).Where(o => o.Method != "get" && o.Path.Contains('{', StringComparison.Ordinal) && !o.Path.Contains("hooks", StringComparison.Ordinal)).ToList();
        var before = await SnapshotAsync(world);
        var accepted = new System.Collections.Concurrent.ConcurrentBag<string>();
        // One body with the fields most changes take; unknown fields are ignored.
        var body = JsonSerializer.Serialize(new { title = "taken over", name = new { en = "taken over" }, body = "taken over", state = "InProgress", to = "Cancelled", active = false, isMajor = false, enabled = false });
        // The widest rights are tried with every record; the others with the records their pages know.
        string[] everyday = ["incident", "voice", "record", "recording", "cobrowse", "alert-group", "user", "article", "item", "problem", "runbook-run", "runbook-suggestion"];
        var attempts = operations.SelectMany(o => world.Ids.SelectMany(i => world.Others.Take(5)
            .Where(c => c.Name.StartsWith("wide", StringComparison.Ordinal) || everyday.Contains(i.Key)).Select(c => (o.Method, o.Path, Id: i, Caller: c))));
        await Parallel.ForEachAsync(attempts, new ParallelOptions { MaxDegreeOfParallelism = 12, CancellationToken = Ct }, async (one, ct) =>
        {
            using var request = new HttpRequestMessage(new HttpMethod(one.Method.ToUpperInvariant()), Fill(one.Path, one.Id.Value))
            {
                Content = one.Method == "delete" ? null : new StringContent(body, Encoding.UTF8, "application/json"),
            };
            using var response = await one.Caller.Http.SendAsync(request, ct);
            if (Leaks(await response.Content.ReadAsStringAsync(ct), world) || (int)response.StatusCode >= 500)
            {
                accepted.Add($"{one.Caller.Name}: {one.Method.ToUpperInvariant()} {one.Path} ({one.Id.Key}) → {(int)response.StatusCode}");
            }
        });

        var after = await SnapshotAsync(world);
        var changed = before.Where(b => !after.TryGetValue(b.Key, out var now) || now != b.Value).Select(b => $"{b.Key}: {b.Value} → {after.GetValueOrDefault(b.Key, "gone")}").ToList();
        Assert.True(changed.Count == 0, string.Join('\n', changed));
        Assert.True(accepted.IsEmpty, string.Join('\n', accepted.Order(StringComparer.Ordinal).Take(60)));
    }

    /// <summary>What each client-owned table holds of alpha: rows and a hash of their content, read as the database's owner.</summary>
    private async Task<Dictionary<string, string>> SnapshotAsync(World world)
    {
        var snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);
        await connection.OpenAsync(Ct);
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand("SELECT table_name FROM information_schema.columns WHERE table_schema = 'public' AND column_name = 'client_id' AND data_type = 'uuid' AND table_name NOT IN ('audit_events') ORDER BY 1", connection))
        await using (var reader = await list.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tables.Add(reader.GetString(0));
            }
        }

        foreach (var table in tables)
        {
            // Sign-in times and last use move with every request.
            await using var command = new NpgsqlCommand($"SELECT count(*) || ' ' || coalesce(md5(string_agg((to_jsonb(t) - 'last_seen_at' - 'last_sign_in_at')::text, '|' ORDER BY (to_jsonb(t) - 'last_seen_at' - 'last_sign_in_at')::text)), '') FROM \"{table}\" t WHERE client_id = @client", connection);
            command.Parameters.AddWithValue("client", world.Alpha);
            snapshot[table] = (string)(await command.ExecuteScalarAsync(Ct))!;
        }

        foreach (var table in new[] { "ticket_comments", "ticket_attachments", "cobrowse_events", "time_entries", "time_timers" })
        {
            await using var command = new NpgsqlCommand($"SELECT count(*)::text FROM {table} WHERE tenant_id = @tenant", connection);
            command.Parameters.AddWithValue("tenant", world.Tenant.Id);
            snapshot[table] = (string)(await command.ExecuteScalarAsync(Ct))!;
        }

        foreach (var table in new[] { "runbook_runs", "runbook_run_steps", "runbook_suggestions" })
        {
            await using var command = new NpgsqlCommand($"SELECT count(*) || ' ' || md5(string_agg(to_jsonb(t)::text, '|' ORDER BY id)) FROM {table} t WHERE tenant_id = @tenant", connection);
            command.Parameters.AddWithValue("tenant", world.Tenant.Id);
            snapshot[table] = (string)(await command.ExecuteScalarAsync(Ct))!;
        }

        return snapshot;
    }
}
