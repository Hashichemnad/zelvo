using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zelvo.Data.Identity;
using Zelvo.Scripts;
using Zelvo.Scripts.Engine;

namespace Zelvo.Api.Tests;

/// <summary>Runs scripts in this process with the engine the script-runner service uses, calling back into the API under test.</summary>
internal sealed class InProcessScriptRunner(Func<HttpClient> client) : IScriptRunner
{
    public List<string> Tokens { get; } = [];

    public Task<ScriptRunResult> RunAsync(ScriptRunRequest request, CancellationToken cancellationToken)
    {
        Tokens.Add(request.Token);
        return Task.Run(() => ScriptEngine.Run(request, new ApiScriptHost(client(), request.Tenant, request.Token), cancellationToken), cancellationToken);
    }
}

/// <summary>Server-side scripts (task X1, module 28; decisions 1–3) against PostgreSQL.</summary>
public sealed class ScriptApiTests : IAsyncDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly DatabaseFixture _database;
    private readonly ApiFactory _factory;
    private readonly InProcessScriptRunner _runner;

    public ScriptApiTests(DatabaseFixture database)
    {
        _database = database;
        _factory = ApiFactory.ForDatabase(database).WithMasterKey();
        _runner = new InProcessScriptRunner(() => _factory.Server.CreateClient());
        _factory.WithServices(services =>
        {
            services.RemoveAll<IScriptRunner>();
            services.AddSingleton<IScriptRunner>(_runner);
        });
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private static async Task<Guid> RoleAsync(HttpClient admin, string key) =>
        Guid.Parse((string)(await admin.ArrayAsync("/api/v1/roles")).Single(r => (string)r!["key"]! == key)!["id"]!);

    private static object Draft(string code, Guid role, string[]? scopes = null, object[]? inputs = null, object[]? outputs = null, string[]? hosts = null) => new
    {
        code,
        roleId = role,
        scopes = scopes ?? new[] { "incidents.read" },
        inputs = inputs ?? Array.Empty<object>(),
        outputs = outputs ?? Array.Empty<object>(),
        hosts = hosts ?? Array.Empty<string>(),
        timeoutSeconds = 5,
    };

    private async Task<(HttpClient Author, HttpClient Approver)> AdminsAsync(Data.Tenancy.Tenant tenant) =>
        (await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin),
            await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin));

    [Fact]
    public async Task Versions_run_only_once_someone_else_approves_them_and_access_stays_within_integration_scopes()
    {
        var tenant = await _database.CreateTenantAsync("scripts-approve");
        var (author, approver) = await AdminsAsync(tenant);
        using var _a = author;
        using var _b = approver;
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.Agent);
        var agentRole = await RoleAsync(author, BuiltInRoles.Agent);

        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Get, "/api/v1/scripts")).StatusCode);
        using var forbidden = await author.SendAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "takeover", name = new { en = "Takeover" }, draft = Draft("function run() {}", agentRole, ["users.manage"]),
        });
        Assert.Equal(HttpStatusCode.BadRequest, forbidden.StatusCode);
        using var badHost = await author.SendAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "wild", name = new { en = "Wild" }, draft = Draft("function run() {}", agentRole, hosts: ["*.example.ae"]),
        });
        Assert.Equal(HttpStatusCode.BadRequest, badHost.StatusCode);

        var script = await author.SendOkAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "hello", name = new { en = "Hello", ar = "مرحبا" },
            draft = Draft("function run(input) { return { greeting: 'Hello ' + input.name }; }", agentRole,
                inputs: [new { key = "name", type = "Text", required = true, label = new { en = "Name", ar = "الاسم" } }]),
        }, HttpStatusCode.Created);
        var id = script.Id();
        Assert.Null(script["current"]);
        Assert.False((bool)script["draft"]!["canApprove"]!);
        Assert.Equal("key-taken", (await (await author.SendAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "hello", name = new { en = "Again" }, draft = Draft("function run() {}", agentRole),
        })).ProblemAsync()).Code);

        // Nothing runs before approval; the author cannot approve their own version.
        Assert.Equal("no-approved-version", (await (await author.SendAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/run", new { input = new { name = "x" } })).ProblemAsync()).Code);
        Assert.Equal("four-eyes", (await (await author.SendAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/draft/approve")).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/draft/approve")).StatusCode);

        var approved = await approver.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/draft/approve");
        Assert.Equal(1, (int)approved["current"]!["number"]!);
        Assert.Null(approved["draft"]);

        var run = await author.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/run", new { input = new { name = "Sara" } });
        Assert.Equal("Succeeded", (string)run["status"]!);
        Assert.Equal("Hello Sara", (string)run["output"]!["greeting"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await author.SendAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/run", new { input = new { } })).StatusCode);

        // A syntax error is listed on the draft and stops approval.
        var broken = await author.SendOkAsync(HttpMethod.Put, $"/api/v1/scripts/{id}/draft", Draft("function run( {", agentRole));
        Assert.Equal(2, (int)broken["draft"]!["number"]!);
        Assert.NotEmpty(broken["draft"]!["problems"]!.AsArray());
        Assert.Equal("script-invalid", (await (await approver.SendAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/draft/approve")).ProblemAsync()).Code);
        await author.SendOkAsync(HttpMethod.Delete, $"/api/v1/scripts/{id}/draft");

        // Self-approval when the tenant allows it (organisations with one administrator).
        await author.SendOkAsync(HttpMethod.Put, "/api/v1/settings/scripts", new { selfApproval = true, runsPerMinute = 60 });
        await author.SendOkAsync(HttpMethod.Put, $"/api/v1/scripts/{id}/draft", Draft("function run(input) { return { greeting: 'Hi ' + input.name }; }", agentRole,
            inputs: [new { key = "name", type = "Text", required = true }]));
        var mine = await author.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/draft/approve");
        Assert.Equal(3, (int)mine["current"]!["number"]!);
        Assert.Contains(mine["versions"]!.AsArray(), v => (string)v!["state"]! == "Superseded" && (int)v["number"]! == 1);
        Assert.Contains(mine["versions"]!.AsArray(), v => (string)v!["state"]! == "Discarded");

        // Scripts' identities are not listed as integrations.
        Assert.DoesNotContain((await author.SendOkAsync(HttpMethod.Get, "/api/v1/integrations/clients"))["items"]?.AsArray() ?? [],
            c => ((string?)c!["name"])?.StartsWith("Script:", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Test_runs_read_through_the_api_as_the_script_but_every_change_is_refused()
    {
        var tenant = await _database.CreateTenantAsync("scripts-dry");
        var (author, approver) = await AdminsAsync(tenant);
        using var _a = author;
        using var _b = approver;
        using var requester = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.Requester);
        await requester.CreateAsync(new { title = "Printer jam" });
        var agentRole = await RoleAsync(author, BuiltInRoles.Agent);

        var script = await author.SendOkAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "reader", name = new { en = "Reader", ar = "قارئ" },
            draft = Draft("""
                function run(input) {
                  const list = zelvo.api.get('/incidents');
                  const change = zelvo.api.post('/incidents', { title: 'From a script' });
                  let http = null;
                  try { zelvo.http.post('https://directory.example.ae/people', { a: 1 }); } catch (e) { http = e.code; }
                  let other = null;
                  try { zelvo.http.get('https://elsewhere.example.ae/'); } catch (e) { other = e.code; }
                  zelvo.log.info('contact sara@example.ae');
                  return { listed: list.status, count: list.body.totalCount, change: change.status, code: change.body.code, http, other,
                           stored: zelvo.secrets.get('API_TOKEN') === input.expected ? 'same' : 'different', mail: 'sara@example.ae' };
                }
                """, agentRole, ["incidents.read", "incidents.create"], hosts: ["directory.example.ae"], inputs: [new { key = "expected", type = "Text" }]),
        }, HttpStatusCode.Created);
        var id = script.Id();
        var value = "tok-" + Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.NoContent, (await author.SendAsync(HttpMethod.Put, $"/api/v1/scripts/{id}/secrets/API_TOKEN", new { value })).StatusCode);
        var detail = await author.SendOkAsync(HttpMethod.Get, $"/api/v1/scripts/{id}");
        Assert.Equal("API_TOKEN", (string)detail["secrets"]![0]!["name"]!);
        Assert.DoesNotContain(value, detail.ToJsonString(), StringComparison.Ordinal);

        var run = await author.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/test", new { input = new { expected = value } });
        Assert.True((string)run["status"]! == "Succeeded", run.ToJsonString());
        Assert.True((bool)run["dryRun"]!);
        var output = run["output"]!;
        Assert.Equal(200, (int)output["listed"]!);
        Assert.Equal(1, (int)output["count"]!);
        Assert.Equal(403, (int)output["change"]!);
        Assert.Equal("script-dry-run", (string)output["code"]!);
        Assert.Equal("script-dry-run", (string)output["http"]!);
        Assert.Equal("host-not-approved", (string)output["other"]!);
        Assert.Equal("same", (string)output["stored"]!);
        // Stored masked: the email address in the output and log is not kept.
        Assert.DoesNotContain("sara@example.ae", run.ToJsonString(), StringComparison.Ordinal);

        // The run's token stops working once the run ended.
        var token = _runner.Tokens.Last();
        using var client = _factory.ForTenant(tenant);
        client.DefaultRequestHeaders.Add("X-Api-Key", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/incidents", Ct)).StatusCode);

        // The runtime endpoints answer only scripts.
        Assert.Equal(HttpStatusCode.Forbidden, (await author.SendAsync(HttpMethod.Get, "/api/v1/script-runtime/secrets/API_TOKEN")).StatusCode);

        var runs = await author.SendOkAsync(HttpMethod.Get, $"/api/v1/scripts/{id}/runs");
        Assert.Equal(1, (int)runs["totalCount"]!);
    }

    [Fact]
    public async Task The_workflow_action_runs_the_script_after_the_save_and_writes_its_outputs_to_the_ticket()
    {
        var tenant = await _database.CreateTenantAsync("scripts-rule");
        var (author, approver) = await AdminsAsync(tenant);
        using var _a = author;
        using var _b = approver;
        using var requester = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.Requester);
        var agentRole = await RoleAsync(author, BuiltInRoles.Agent);

        // A form with a field the script fills in.
        var form = (await author.SendOkAsync(HttpMethod.Post, "/api/v1/forms", new
        {
            key = "with-cost-centre", name = new { en = "Problem", ar = "مشكلة" },
            schema = new { elements = new[] { new { type = "Field", field = new { key = "costCentre", type = "Text", label = new { en = "Cost centre", ar = "مركز التكلفة" } } } } },
        }, HttpStatusCode.Created)).Id();
        await author.SendOkAsync(HttpMethod.Post, $"/api/v1/forms/{form}/publish");
        await author.SendOkAsync(HttpMethod.Put, "/api/v1/form-bindings", new { recordType = "Incident", formId = form });

        var script = await author.SendOkAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "cost-centre", name = new { en = "Cost centre lookup", ar = "البحث عن مركز التكلفة" },
            draft = Draft("""
                function run(input) {
                  const incident = zelvo.api.get('/incidents/' + input.ticket.id);
                  return { costCentre: 'CC-' + input.title.length, seen: incident.body.number };
                }
                """, agentRole, inputs: [new { key = "title", type = "Text", required = true }],
                outputs: [new { key = "costCentre", label = new { en = "Cost centre", ar = "مركز التكلفة" } }, new { key = "seen", label = new { en = "Seen", ar = "تمت رؤيته" } }]),
        }, HttpStatusCode.Created);
        var scriptId = script.Id();

        // A rule naming an input the script does not have is refused.
        using var badRule = await author.SendAsync(HttpMethod.Post, "/api/v1/workflow-rules", new
        {
            name = new { en = "Bad" }, trigger = "TicketCreated", recordType = "Incident",
            actions = new object[] { new { type = "script", scriptId, inputs = new Dictionary<string, string> { ["nope"] = "x" } } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, badRule.StatusCode);
        await author.SendOkAsync(HttpMethod.Post, "/api/v1/workflow-rules", new
        {
            name = new { en = "Look up the cost centre", ar = "البحث عن مركز التكلفة" }, trigger = "TicketCreated", recordType = "Incident",
            actions = new object[]
            {
                new { type = "script", scriptId, inputs = new Dictionary<string, string> { ["title"] = "{{ticket.title}}" }, note = true, fields = new Dictionary<string, string> { ["costCentre"] = "costCentre" } },
            },
        }, HttpStatusCode.Created);

        // Not approved yet: the queued run fails without running.
        var resolved = await requester.SendOkAsync(HttpMethod.Get, "/api/v1/forms/resolve?recordType=Incident");
        var versionId = (string)resolved["form"]!["versionId"]!;
        await requester.CreateAsync(new { title = "Early", formVersionId = versionId, formAnswers = new { } });
        await RunJobAsync();
        var early = (await author.SendOkAsync(HttpMethod.Get, $"/api/v1/scripts/{scriptId}/runs"))["items"]!.AsArray().Single()!;
        Assert.Equal("no-approved-version", (string)early["code"]!);

        await approver.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{scriptId}/draft/approve");
        var incident = await requester.CreateAsync(new { title = "Laptop broken", formVersionId = versionId, formAnswers = new { } });
        var incidentId = IncidentApi.IdOf(incident);
        Assert.Equal(1, await RunJobAsync());

        var view = await author.SendOkAsync(HttpMethod.Get, $"/api/v1/incidents/{incidentId}/form");
        Assert.Equal("CC-13", (string)view["answers"]!["costCentre"]!);
        var comments = await author.ArrayAsync($"/api/v1/incidents/{incidentId}/comments");
        var note = comments.Single(c => (string)c!["visibility"]! == "Internal")!;
        Assert.Contains("Cost centre: CC-13", (string)note["body"]!, StringComparison.Ordinal);
        Assert.Contains((string)incident["number"]!, (string)note["body"]!, StringComparison.Ordinal);
        var last = (await author.SendOkAsync(HttpMethod.Get, $"/api/v1/scripts/{scriptId}/runs"))["items"]!.AsArray()[0]!;
        Assert.Equal("Workflow", (string)last["trigger"]!);
        Assert.Equal("Succeeded", (string)last["status"]!);
    }

    [Fact]
    public async Task Schedules_queue_runs_and_the_tenant_limit_holds_runs_back()
    {
        var tenant = await _database.CreateTenantAsync("scripts-schedule");
        var (author, approver) = await AdminsAsync(tenant);
        using var _a = author;
        using var _b = approver;
        var agentRole = await RoleAsync(author, BuiltInRoles.Agent);
        var script = await author.SendOkAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "nightly", name = new { en = "Nightly", ar = "ليلي" }, draft = Draft("function run(input) { return { got: input.n }; }", agentRole, inputs: [new { key = "n", type = "Number" }]),
        }, HttpStatusCode.Created);
        var id = script.Id();
        await approver.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/draft/approve");
        var etag = (string)(await author.SendOkAsync(HttpMethod.Get, $"/api/v1/scripts/{id}"))["etag"]!;
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/scripts/{id}") { Content = JsonContent.Create(new { schedule = new { kind = "Minutes", every = 5, input = new { n = 7 } } }) };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        Assert.Equal(HttpStatusCode.OK, (await author.SendAsync(request, Ct)).StatusCode);

        // Due now.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<Data.Tenancy.ITenantContext>().SetTenant(tenant.Id, tenant.Slug);
            var db = scope.ServiceProvider.GetRequiredService<Data.ZelvoDbContext>();
            var row = db.Scripts.Single(s => s.Id == id);
            row.NextRunAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync(Ct);
        }

        await RunJobAsync();
        var runs = (await author.SendOkAsync(HttpMethod.Get, $"/api/v1/scripts/{id}/runs"))["items"]!.AsArray();
        var scheduled = Assert.Single(runs)!;
        Assert.Equal("Schedule", (string)scheduled["trigger"]!);
        var detail = await author.SendOkAsync(HttpMethod.Get, $"/api/v1/script-runs/{(string)scheduled["id"]!}");
        Assert.Equal(7, (int)detail["output"]!["got"]!);
        Assert.True((await author.SendOkAsync(HttpMethod.Get, $"/api/v1/scripts/{id}"))["schedule"]!["nextRunAt"] is not null);

        // One run a minute: the next manual run is refused.
        await author.SendOkAsync(HttpMethod.Put, "/api/v1/settings/scripts", new { selfApproval = false, runsPerMinute = 1 });
        Assert.Equal("script-rate-limited", (await (await author.SendAsync(HttpMethod.Post, $"/api/v1/scripts/{id}/run", new { input = new { } })).ProblemAsync()).Code);
    }

    [Fact]
    public async Task App_packages_carry_scripts_that_are_approved_with_the_package()
    {
        var source = await _database.CreateTenantAsync("scripts-pkg-src");
        var (author, approver) = await AdminsAsync(source);
        using var _a = author;
        using var _b = approver;
        var agentRole = await RoleAsync(author, BuiltInRoles.Agent);
        var type = await author.SendOkAsync(HttpMethod.Post, "/api/v1/record-types", new
        {
            key = "visit", name = new { en = "Visit", ar = "زيارة" }, numberPrefix = "VST",
            states = new object[]
            {
                new { key = "new", name = new { en = "New", ar = "جديد" }, category = "New" },
                new { key = "done", name = new { en = "Done", ar = "منجز" }, category = "Resolved" },
                new { key = "closed", name = new { en = "Closed", ar = "مغلق" }, category = "Closed" },
            },
        }, HttpStatusCode.Created);
        var script = await author.SendOkAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "visit-check", name = new { en = "Visit check", ar = "فحص الزيارة" }, draft = Draft("function run() { return { ok: true }; }", agentRole, hosts: ["visitors.example.ae"]),
        }, HttpStatusCode.Created);
        await approver.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{script.Id()}/draft/approve");
        await author.SendOkAsync(HttpMethod.Post, "/api/v1/workflow-rules", new
        {
            name = new { en = "Check visits", ar = "فحص الزيارات" }, trigger = "TicketCreated", recordType = "Custom", customRecordTypeId = type.Id(),
            actions = new object[] { new { type = "script", scriptId = script.Id() } },
        }, HttpStatusCode.Created);
        await author.SendOkAsync(HttpMethod.Post, "/api/v1/apps", new { key = "visits", name = new { en = "Visits", ar = "الزيارات" } }, HttpStatusCode.Created);
        await author.SendOkAsync(HttpMethod.Patch, "/api/v1/apps/visits", new { recordTypes = new[] { "visit" } });
        using var export = await author.SendAsync(HttpMethod.Get, "/api/v1/apps/visits/export");
        var json = await export.Content.ReadAsStringAsync(Ct);
        var package = JsonNode.Parse(json)!;
        var carried = Assert.Single(package["scripts"]!.AsArray())!;
        Assert.Equal("visit-check", (string)carried["key"]!);
        Assert.Equal("agent", (string)carried["role"]!);
        Assert.DoesNotContain(package["references"]!.AsArray(), r => (string)r!["kind"]! == "script");

        var target = await _database.CreateTenantAsync("scripts-pkg-dst");
        using var admin = await _factory.ForTenant(target).SignedInAsync(_database, target, BuiltInRoles.TenantAdmin);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var imported = await admin.PostAsync("/api/v1/app-imports?fileName=visits.json", content, Ct);
        var import = JsonNode.Parse(await imported.Content.ReadAsStringAsync(Ct))!;
        Assert.True((bool)import["plan"]!["valid"]!, import["plan"]!["problems"]!.ToJsonString());
        Assert.Contains(import["plan"]!["items"]!.AsArray(), i => (string)i!["kind"]! == "script" && !(bool)i["exists"]!);
        Assert.Empty(await admin.ArrayAsync("/api/v1/scripts"));

        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/app-imports/{(string)import["id"]!}/approve", new { });
        var installed = Assert.Single(await admin.ArrayAsync("/api/v1/scripts"))!;
        var detail = await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/scripts/{(string)installed["id"]!}");
        Assert.Equal("AppPackage", (string)detail["current"]!["source"]!);
        Assert.Equal("visitors.example.ae", (string)detail["current"]!["hosts"]![0]!);
        var rule = (await admin.ArrayAsync("/api/v1/workflow-rules")).Single(r => (string)r!["name"]!["en"]! == "Check visits")!;
        Assert.Equal((string)installed["id"]!, (string)rule["actions"]![0]!["scriptId"]!);
    }

    private async Task<int> RunJobAsync()
    {
        var logger = new FailingLogger();
        var job = new ScriptJob(_factory.Services.GetRequiredService<IServiceScopeFactory>(), _factory.Services.GetRequiredService<ScriptOptions>(), logger);
        var handled = await job.RunOnceAsync(Ct);
        Assert.True(logger.Errors.Count == 0, string.Join("\n", logger.Errors));
        return handled;
    }

    /// <summary>Collects what the job logged as failures, so a test shows them.</summary>
    private sealed class FailingLogger : Microsoft.Extensions.Logging.ILogger<ScriptJob>
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning)
            {
                Errors.Add(formatter(state, exception) + " " + exception);
            }
        }
    }
}
