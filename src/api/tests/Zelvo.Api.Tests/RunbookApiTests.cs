using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zelvo.Api.Runbooks;
using Zelvo.Data.Identity;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Scripts;

namespace Zelvo.Api.Tests;

/// <summary>Runbooks (task R1, module 29) against PostgreSQL, with a fake automation platform and scripts run in process.</summary>
public sealed partial class RunbookApiTests : IAsyncDisposable
{
    private readonly DatabaseFixture _database;
    private readonly FakeConnectorClients _systems = new();
    private readonly ApiFactory _factory;

    public RunbookApiTests(DatabaseFixture database)
    {
        _database = database;
        _factory = ApiFactory.ForDatabase(database).WithConnectors(_systems).WithLocalAi().WithSetting("Ai:AllowInsecureHttp", "true");
        var runner = new InProcessScriptRunner(() => _factory.Server.CreateClient());
        _factory.WithServices(services =>
        {
            services.RemoveAll<IScriptRunner>();
            services.AddSingleton<IScriptRunner>(runner);
        });
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private static object Text(string en, string ar) => new { en, ar };

    private sealed record World(Tenant Tenant, HttpClient Admin, HttpClient Approver, HttpClient Agent, Guid Connector, Guid Script, Guid Server, Guid Service, Guid Template, Guid ServerClass) : IDisposable
    {
        public void Dispose()
        {
            Admin.Dispose();
            Approver.Dispose();
            Agent.Dispose();
        }
    }

    private async Task<World> SetUpAsync(string slug)
    {
        var tenant = await _database.CreateTenantAsync(slug);
        var admin = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin);
        var approver = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.TenantAdmin);
        var agent = await _factory.ForTenant(tenant).SignedInAsync(_database, tenant, BuiltInRoles.Agent);
        object Operation(string key, string method, string path, string? body, string result, string? reference = null) => new
        {
            key, name = Text(key, key), method, path, body, externalRefPath = reference, results = new[] { new { key = result, name = Text(result, result), path = result } },
        };
        var connector = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/connectors", new
        {
            name = "Automation", kind = "Rest", credential = MessagingApi.Secret("aut"),
            rest = new
            {
                baseUrl = "https://automation.entity.example.ae/api", auth = "Bearer",
                operations = new[]
                {
                    Operation("drain", "POST", "/hosts/{{input.host}}/drain", """{"by":"{{input.by}}"}""", "status"),
                    Operation("undrain", "POST", "/hosts/{{input.host}}/undrain", null, "status"),
                    Operation("start", "POST", "/jobs", """{"host":"{{input.host}}"}""", "status", "id"),
                    Operation("job", "GET", "/jobs/{{input.jobId}}", null, "status"),
                    Operation("output", "GET", "/jobs/{{input.jobId}}/output", null, "text"),
                },
            },
        }, HttpStatusCode.Created)).Id();
        var role = Guid.Parse((string)(await admin.ArrayAsync("/api/v1/roles")).Single(r => (string)r!["key"]! == BuiltInRoles.Agent)!["id"]!);
        var script = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/scripts", new
        {
            key = "free-space", name = Text("Free space", "المساحة الحرة"),
            draft = new
            {
                code = "function run(input) { return { free: '42', host: input.host }; }", roleId = role, scopes = new[] { "incidents.read" },
                inputs = new[] { new { key = "host", type = "Text", required = true, label = Text("Host", "الخادم") } },
                outputs = new[] { new { key = "free", type = "Text", required = false, label = Text("Free", "الحر") }, new { key = "host", type = "Text", required = false, label = Text("Host", "الخادم") } },
                hosts = Array.Empty<string>(), timeoutSeconds = 5,
            },
        }, HttpStatusCode.Created)).Id();
        await approver.SendOkAsync(HttpMethod.Post, $"/api/v1/scripts/{script}/draft/approve");
        var classes = await admin.StandardClassesAsync();
        var types = await admin.TypesAsync();
        var server = await admin.ItemAsync(classes["server"], "web-01");
        var service = await admin.ItemAsync(classes["business-service"], "E-services");
        await admin.RelateAsync(service, types["runs-on"], server);
        var template = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/change-templates", new
        {
            name = Text("Restart a web server", "إعادة تشغيل خادم ويب"), implementationPlan = "Drain and restart.", backoutPlan = "Put it back.",
            tasks = new[] { new { name = Text("Restart", "إعادة التشغيل") } },
        }, HttpStatusCode.Created)).Id();
        return new(tenant, admin, approver, agent, connector, script, server, service, template, classes["server"]);
    }

    private static object ScriptStep(World w) => new
    {
        key = "space", type = "Script", name = Text("Read the free space", "قراءة المساحة الحرة"), inputs = new { host = "{{item.name}}" }, script = new { scriptId = w.Script },
        sampleOutput = new { free = "42" },
    };

    private static object DrainStep(World w) => new
    {
        key = "drain", type = "Connector", name = Text("Drain the server", "إيقاف توجيه الطلبات إلى الخادم"),
        inputs = new { host = "{{item.name}}", by = "{{person.name}}" }, connector = new { connectorId = w.Connector, operation = "drain" },
        rollback = new { key = "drain", type = "Connector", name = Text("Undrain", "إعادة التوجيه"), inputs = new { host = "{{item.name}}" }, connector = new { connectorId = w.Connector, operation = "undrain" } },
    };

    private static object JobStep(World w) => new
    {
        key = "restart", type = "Automation", name = Text("Restart the service", "إعادة تشغيل الخدمة"), inputs = new { host = "{{item.name}}" }, timeoutSeconds = 600,
        automation = new { connectorId = w.Connector, start = "start", status = "job", output = "output", statusResult = "status", succeeded = new[] { "successful" }, failed = new[] { "failed" }, pollSeconds = 5 },
    };

    private static object CheckStep(string expected = "10") => new
    {
        key = "enough", type = "Check", name = Text("Enough space", "مساحة كافية"),
        check = new { condition = new { source = "step.space.free", @operator = "GreaterThan", value = expected }, attempts = 1, delaySeconds = 5 },
    };

    private static readonly object ConfirmStep = new
    {
        key = "ask", type = "Confirm", name = Text("Ask the agent", "سؤال الموظف"), message = Text("Restart {{item.name}} now?", "هل تعيدون تشغيل {{item.name}} الآن؟"),
    };

    private static async Task<Guid> CreateAsync(World w, string key, object[] steps, bool changesSystems = false, Guid[]? items = null, Guid[]? classes = null, Guid[]? groups = null, object? automatic = null)
    {
        var id = (await w.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/runbooks", new { key, name = Text(key, "دليل " + key), description = Text("What it fixes.", "ما الذي يعالجه.") }, HttpStatusCode.Created)).Id();
        await DraftAsync(w, id, steps, changesSystems, items, classes, groups, automatic);
        return id;
    }

    private static Task<JsonObject> DraftAsync(World w, Guid id, object[] steps, bool changesSystems = false, Guid[]? items = null, Guid[]? classes = null, Guid[]? groups = null, object? automatic = null) =>
        w.Admin.SendOkAsync(HttpMethod.Put, $"/api/v1/runbooks/{id}/draft", new
        {
            classIds = classes ?? [w.ServerClass], configurationItemIds = items ?? [], groupIds = groups ?? [], steps,
            inputs = new[] { new { key = "reason", type = "Text", required = false, label = Text("Reason", "السبب") } },
            changesSystems, changeTemplateId = changesSystems ? w.Template : (Guid?)null, proposedRisk = "Low", automatic,
        });

    private async Task<JsonObject> DryRunAsync(World w, Guid id)
    {
        var run = await w.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/dry-run", new { configurationItemId = w.Server }, HttpStatusCode.Accepted);
        return await FinishAsync(w, Guid.Parse((string)run["run"]!["id"]!));
    }

    private async Task ApproveAsync(World w, Guid id, string risk = "Low")
    {
        Assert.Equal("Succeeded", Status(await DryRunAsync(w, id)));
        await w.Approver.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/draft/approve", new { risk });
    }

    // Goes on until the run ends or waits for a person; pauses are cut short.
    private async Task<JsonObject> FinishAsync(World w, Guid run)
    {
        var jobs = _factory.Services.GetRequiredService<RunbookJobs>();
        for (var turn = 0; turn < 20; turn++)
        {
            await jobs.RunOnceAsync(w.Tenant.Id, Ct);
            var now = await w.Admin.SendOkAsync(HttpMethod.Get, $"/api/v1/runbook-runs/{run}");
            if (now["run"]!["finishedAt"] is not null || Status(now) == "WaitingForPerson")
            {
                return now;
            }

            await using var db = TestData.AppContext(_database, w.Tenant);
            await db.RunbookRuns.Where(r => r.Id == run).ExecuteUpdateAsync(s => s.SetProperty(r => r.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);
        }

        throw new InvalidOperationException("The run did not end.");
    }

    private static async Task<Guid> StartAsync(HttpClient who, Guid runbook, object target) =>
        Guid.Parse((string)(await who.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{runbook}/run", target, HttpStatusCode.Accepted))["run"]!["id"]!);

    private static string Status(JsonObject run) => (string)run["run"]!["status"]!;

    private static JsonNode Step(JsonObject run, string key, string phase = "Forward") => run["steps"]!.AsArray().Single(s => (string)s!["key"]! == key && (string)s["phase"]! == phase)!;

    private static async Task<Guid> IncidentAsync(World w)
    {
        var incident = (await w.Agent.SendOkAsync(HttpMethod.Post, "/api/v1/incidents", new { title = "Web server slow", description = "Pages take a minute." }, HttpStatusCode.Created)).Id();
        using var linked = await w.Agent.SendAsync(HttpMethod.Put, $"/api/v1/incidents/{incident}/configuration-items/{w.Server}");
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        return incident;
    }

    [Fact]
    public async Task A_version_needs_a_dry_run_and_someone_elses_approval_and_a_change_needs_both_again()
    {
        using var w = await SetUpAsync("rbk-approve");
        var id = await CreateAsync(w, "check-space", [ScriptStep(w), CheckStep(), DrainStep(w)]);
        var created = await w.Admin.SendOkAsync(HttpMethod.Get, $"/api/v1/runbooks/{id}");
        Assert.Equal("RBK-000001", (string)created["number"]!);
        Assert.Empty(created["draft"]!["problems"]!.AsArray());
        Assert.NotNull(created["draft"]!["steps"]![0]!["script"]!["versionId"]);

        // Nothing runs before approval; approval needs a dry run of exactly this content and someone else.
        Assert.Equal("runbook-unavailable", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { configurationItemId = w.Server })).ProblemAsync()).Code);
        Assert.Equal("dry-run-required", (await (await w.Approver.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/draft/approve", new { risk = "Low" })).ProblemAsync()).Code);
        var dry = await DryRunAsync(w, id);
        Assert.Equal("Succeeded", Status(dry));
        Assert.Equal("42", (string)Step(dry, "space")["output"]!["free"]!);
        // The dry run shows what would be sent, the undo step too, and sends nothing.
        Assert.Contains("/hosts/web-01/drain", (string)Step(dry, "drain")["request"]!, StringComparison.Ordinal);
        Assert.Contains("/hosts/web-01/undrain", (string)Step(dry, "drain", "Rollback")["request"]!, StringComparison.Ordinal);
        Assert.Empty(_systems.RestCalls);
        Assert.Equal("four-eyes", (await (await w.Admin.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/draft/approve", new { risk = "Low" })).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/draft/approve", new { risk = "Low" })).StatusCode);

        await DraftAsync(w, id, [ScriptStep(w), CheckStep("11"), DrainStep(w)]);
        Assert.Equal("dry-run-required", (await (await w.Approver.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/draft/approve", new { risk = "Low" })).ProblemAsync()).Code);
        await ApproveAsync(w, id, "Medium");
        var approved = await w.Agent.SendOkAsync(HttpMethod.Get, $"/api/v1/runbooks/{id}");
        Assert.Equal(("Medium", 1), ((string)approved["current"]!["risk"]!, (int)approved["current"]!["number"]!));
        Assert.Null(approved["draft"]);

        // An unfinished draft is kept, with what is wrong; it can neither run nor be approved.
        var broken = await DraftAsync(w, id, [CheckStep()]);
        Assert.Equal(2, (int)broken["draft"]!["number"]!);
        Assert.Contains(broken["draft"]!["problems"]!.AsArray(), p => (string)p!["code"]! == "check-source");
        Assert.Equal("runbook-invalid", (await (await w.Approver.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/draft/approve", new { risk = "Low" })).ProblemAsync()).Code);
        Assert.Equal("runbook-invalid", (await (await w.Admin.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/dry-run", new { })).ProblemAsync()).Code);

        var audit = (await _database.AuditAsync(w.Tenant)).Select(e => e.Action).ToList();
        Assert.All(new[] { "runbooks.draft.saved", "runbooks.dry-run.started", "runbooks.dry-run.finished", "runbooks.version.approved" }, action => Assert.Contains(action, audit));
    }

    [Fact]
    public async Task A_run_goes_through_a_confirmation_and_an_automation_job_and_leaves_a_note_staff_alone_see()
    {
        using var w = await SetUpAsync("rbk-run");
        var id = await CreateAsync(w, "restart-web", [ScriptStep(w), ConfirmStep, JobStep(w)]);
        await ApproveAsync(w, id);
        var incident = await IncidentAsync(w);
        var choice = Assert.Single(await w.Agent.ArrayAsync($"/api/v1/runbook-choices?ticketId={incident}"));
        Assert.Equal(w.Server.ToString(), (string)Assert.Single(choice!["configurationItems"]!.AsArray())!["id"]!);

        var run = await StartAsync(w.Agent, id, new { ticketId = incident, configurationItemId = w.Server, inputs = new { reason = "Call sara@example.ae" } });
        var waiting = await FinishAsync(w, run);
        Assert.Equal("WaitingForPerson", Status(waiting));
        Assert.Equal("RBK-000001/2", (string)waiting["run"]!["number"]!);
        Assert.DoesNotContain("sara@example.ae", waiting.ToJsonString(), StringComparison.Ordinal);
        Assert.Empty(_systems.RestCalls);

        _systems.RestBody = """{"id":"77","status":"running","text":"restarted by sara@example.ae"}""";
        await w.Agent.SendOkAsync(HttpMethod.Post, $"/api/v1/runbook-runs/{run}/confirm", new { confirmed = true });
        Assert.Equal("not-waiting", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbook-runs/{run}/confirm", new { confirmed = true })).ProblemAsync()).Code);
        await _factory.Services.GetRequiredService<RunbookJobs>().RunOnceAsync(w.Tenant.Id, Ct);
        _systems.RestBody = """{"id":"77","status":"Successful","text":"restarted by sara@example.ae"}""";
        var done = await FinishAsync(w, run);
        Assert.Equal("Succeeded", Status(done));
        Assert.Equal("77", (string)Step(done, "restart")["externalReference"]!);
        Assert.Contains("restarted by", (string)Step(done, "restart")["output"]!["text"]!, StringComparison.Ordinal);
        Assert.DoesNotContain("sara@example.ae", done.ToJsonString(), StringComparison.Ordinal);
        var calls = _systems.RestCalls.ToList();
        Assert.Equal("POST", calls[0].Method);
        Assert.EndsWith("/jobs/77", calls[1].Url.AbsolutePath, StringComparison.Ordinal);
        Assert.EndsWith("/jobs/77/output", calls[^1].Url.AbsolutePath, StringComparison.Ordinal);

        await using var db = TestData.AppContext(_database, w.Tenant);
        var note = await db.TicketComments.SingleAsync(c => c.TicketId == incident, Ct);
        Assert.Equal(CommentVisibility.Internal, note.Visibility);
        Assert.Contains("RBK-000001/2", note.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("sara@example.ae", note.Body, StringComparison.Ordinal);
        var kept = await db.RunbookRuns.AsNoTracking().SingleAsync(r => r.Id == run, Ct);
        Assert.DoesNotContain("sara", kept.Working ?? string.Empty, StringComparison.Ordinal);

        // Requesters never see runbooks or runs.
        using var requester = await _factory.ForTenant(w.Tenant).SignedInAsync(_database, w.Tenant, BuiltInRoles.Requester);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.SendAsync(HttpMethod.Get, $"/api/v1/runbook-runs/{run}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.SendAsync(HttpMethod.Get, "/api/v1/runbooks")).StatusCode);
        Assert.Equal(1, (int)(await w.Agent.SendOkAsync(HttpMethod.Get, $"/api/v1/runbook-runs?ticketId={incident}"))["totalCount"]!);
    }

    [Fact]
    public async Task A_failed_step_undoes_the_ones_before_it_and_a_refusal_or_stop_ends_the_run()
    {
        using var w = await SetUpAsync("rbk-undo");
        var id = await CreateAsync(w, "restart-web", [DrainStep(w), ConfirmStep, JobStep(w)]);
        await ApproveAsync(w, id);
        _systems.RestBody = """{"id":"9","status":"failed"}""";
        var run = await StartAsync(w.Agent, id, new { configurationItemId = w.Server });
        await FinishAsync(w, run);
        await w.Agent.SendOkAsync(HttpMethod.Post, $"/api/v1/runbook-runs/{run}/confirm", new { confirmed = true });
        var failed = await FinishAsync(w, run);
        Assert.Equal(("RolledBack", "job-failed"), (Status(failed), (string)failed["run"]!["code"]!));
        Assert.Equal("Succeeded", (string)Step(failed, "drain", "Rollback")["status"]!);
        Assert.EndsWith("/hosts/web-01/undrain", _systems.RestCalls.Last().Url.AbsolutePath, StringComparison.Ordinal);

        var refused = await StartAsync(w.Agent, id, new { configurationItemId = w.Server });
        await FinishAsync(w, refused);
        await w.Agent.SendOkAsync(HttpMethod.Post, $"/api/v1/runbook-runs/{refused}/confirm", new { confirmed = false });
        var ended = await FinishAsync(w, refused);
        Assert.Equal(("RolledBack", "refused"), (Status(ended), (string)ended["run"]!["code"]!));
        Assert.Equal("Skipped", (string)Step(ended, "restart")["status"]!);

        var stopped = await StartAsync(w.Agent, id, new { configurationItemId = w.Server });
        await FinishAsync(w, stopped);
        await w.Agent.SendOkAsync(HttpMethod.Post, $"/api/v1/runbook-runs/{stopped}/stop");
        await _factory.Services.GetRequiredService<RunbookJobs>().RunOnceAsync(w.Tenant.Id, Ct);
        Assert.Equal("Stopped", Status(await w.Agent.SendOkAsync(HttpMethod.Get, $"/api/v1/runbook-runs/{stopped}")));
        Assert.Equal("run-ended", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbook-runs/{stopped}/stop")).ProblemAsync()).Code);
    }

    [Fact]
    public async Task A_step_that_was_running_when_the_api_stopped_is_never_sent_again()
    {
        using var w = await SetUpAsync("rbk-crash");
        var id = await CreateAsync(w, "drain-web", [DrainStep(w)]);
        await ApproveAsync(w, id);
        var run = await StartAsync(w.Agent, id, new { configurationItemId = w.Server });
        await using (var db = TestData.AppContext(_database, w.Tenant))
        {
            await db.RunbookRunSteps.Where(s => s.RunId == run).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, RunbookStepStatus.Running).SetProperty(x => x.StartedAt, DateTimeOffset.UtcNow), Ct);
        }

        var ended = await FinishAsync(w, run);
        Assert.Equal(("Failed", "interrupted"), (Status(ended), (string)ended["run"]!["code"]!));
        Assert.Empty(_systems.RestCalls);
    }

    [Fact]
    public async Task A_run_that_changes_systems_is_a_standard_change_and_waits_for_an_emergency_change_in_a_blackout()
    {
        using var w = await SetUpAsync("rbk-change");
        var id = await CreateAsync(w, "drain-web", [DrainStep(w)], changesSystems: true);
        await ApproveAsync(w, id);
        var run = await FinishAsync(w, await StartAsync(w.Agent, id, new { configurationItemId = w.Server }));
        Assert.Equal("Succeeded", Status(run));
        var change = await w.Admin.SendOkAsync(HttpMethod.Get, $"/api/v1/changes/{(string)run["run"]!["change"]!["id"]!}");
        Assert.Equal(("Standard", "Closed", "Successful"), ((string)change["kind"]!, (string)change["stage"]!, (string)change["outcome"]!));

        await w.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/change-blackouts", new
        {
            name = Text("Peak week", "أسبوع الذروة"), startsAt = DateTimeOffset.UtcNow.AddDays(-1), endsAt = DateTimeOffset.UtcNow.AddDays(1), configurationItemId = w.Service,
        }, HttpStatusCode.Created);
        var before = _systems.RestCalls.Count;
        Assert.Equal("blackout", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { configurationItemId = w.Server })).ProblemAsync()).Code);
        await using (var db = TestData.AppContext(_database, w.Tenant))
        {
            // Refused: neither a run nor a change is left behind.
            Assert.Equal(1, await db.RunbookRuns.CountAsync(r => !r.DryRun, Ct));
            Assert.Equal(1, await db.Tickets.CountAsync(t => t.Type == TicketType.Change, Ct));
        }

        // A standard change is not an emergency change.
        Assert.Equal("change-not-approved", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run",
            new { configurationItemId = w.Server, changeId = change.Id() })).ProblemAsync()).Code);
        Assert.Equal(before, _systems.RestCalls.Count);
    }

    [Fact]
    public async Task Runs_stay_within_the_runbooks_targets_its_risk_and_what_was_approved()
    {
        using var w = await SetUpAsync("rbk-limits");
        var id = await CreateAsync(w, "drain-web", [DrainStep(w)]);
        await ApproveAsync(w, id, "High");
        Assert.Equal("approval-needed", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { configurationItemId = w.Server })).ProblemAsync()).Code);

        await DraftAsync(w, id, [DrainStep(w)]);
        await ApproveAsync(w, id);
        Assert.Equal("target-not-allowed", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { configurationItemId = w.Service })).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { })).StatusCode);

        // Another tenant sees nothing of it.
        var other = await _database.CreateTenantAsync("rbk-other");
        using var stranger = await _factory.ForTenant(other).SignedInAsync(_database, other, BuiltInRoles.TenantAdmin);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.SendAsync(HttpMethod.Get, $"/api/v1/runbooks/{id}")).StatusCode);

        // The operation changed after the approval: the pinned version no longer runs.
        await using (var db = TestData.AppContext(_database, w.Tenant))
        {
            var connector = await db.Connectors.SingleAsync(c => c.Id == w.Connector, Ct);
            connector.Settings = connector.Settings.Replace("/hosts/{{input.host}}/drain", "/hosts/{{input.host}}/wipe", StringComparison.Ordinal);
            await db.SaveChangesAsync(Ct);
        }

        Assert.Equal("runbook-changed", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { configurationItemId = w.Server })).ProblemAsync()).Code);
        Assert.Empty(_systems.RestCalls);
    }
}
