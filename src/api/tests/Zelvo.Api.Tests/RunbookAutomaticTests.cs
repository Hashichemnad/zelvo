using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Ai;
using Zelvo.Api.Runbooks;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Mcp;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Tests;

/// <summary>Task R2: runbooks that start by themselves, their guard rails, approvals, verification and the AI's choice.</summary>
public sealed partial class RunbookApiTests
{
    private static object Automatic(bool startItself = true, int verifyMinutes = 0, int perItemPerHour = 3, int pauseAfterFailures = 3, params object[] triggers) => new
    {
        startItself, verifyMinutes, perItemPerHour, pauseAfterFailures, atATime = 2, triggers = triggers.Length == 0 ? [SevereAlert] : triggers,
    };

    private static readonly object SevereAlert = new { kind = "Alert", match = "All", conditions = new object[] { new { field = "severity", op = "gte", value = "High" }, new { field = "label.check", op = "eq", value = "disk" } } };

    private sealed record Monitoring(HttpClient Tool, Guid Source) : IDisposable
    {
        public void Dispose() => Tool.Dispose();

        public Task<JsonObject> AlertAsync(string key, string status = "firing", string severity = "critical") => Tool.SendOkAsync(HttpMethod.Post, "/api/v1/events/alerts", new
        {
            sourceId = Source, alerts = new[] { new { key, status, summary = "Disk almost full", severity, host = "web-01", labels = new { check = "disk" } } },
        }, HttpStatusCode.Accepted);
    }

    private async Task<Monitoring> MonitoringAsync(World w)
    {
        var source = Guid.Parse((string)(await w.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/monitoring/sources", new { name = "Ops", format = "Api", createRule = false }, HttpStatusCode.Created))["source"]!["id"]!);
        var (key, _) = await w.Admin.CreateApiKeyAsync(BuiltInRoles.TenantAdmin, "events.write");
        var tool = _factory.CreateClient();
        tool.DefaultRequestHeaders.Add("X-Zelvo-Tenant", w.Tenant.Slug);
        tool.DefaultRequestHeaders.Add("X-Api-Key", key);
        return new(tool, source);
    }

    // The job looks at what happened, then the run is followed to its end.
    private async Task<List<RunbookRun>> RunsAsync(World w, bool followed = true)
    {
        await using var db = TestData.AppContext(_database, w.Tenant);
        await db.RunbookSignals.ExecuteUpdateAsync(s => s.SetProperty(x => x.DueAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);
        await _factory.Services.GetRequiredService<RunbookJobs>().RunOnceAsync(w.Tenant.Id, Ct);
        if (followed)
        {
            foreach (var id in await db.RunbookRuns.Where(r => !r.DryRun && r.FinishedAt == null && r.Status != RunbookRunStatus.WaitingApproval).Select(r => r.Id).ToListAsync(Ct))
            {
                await FinishAsync(w, id);
            }
        }

        return await db.RunbookRuns.AsNoTracking().Where(r => !r.DryRun).OrderBy(r => r.CreatedAt).ToListAsync(Ct);
    }

    private static Task<JsonObject> RuleAsync(World w, Guid runbook) => w.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/event-rules", new
    {
        name = Text("Clean up first", "التنظيف أولاً"), action = "RunRunbook", runbookId = runbook, priority = 2, conditions = Array.Empty<object>(),
    }, HttpStatusCode.Created);

    [Fact]
    public async Task A_low_risk_runbook_starts_by_itself_when_its_trigger_matches_and_counts_as_done_once_the_alert_clears()
    {
        using var w = await SetUpAsync("rbk-auto");
        using var monitoring = await MonitoringAsync(w);
        var id = await CreateAsync(w, "clean", [ScriptStep(w)], automatic: Automatic(verifyMinutes: 10));
        await ApproveAsync(w, id);

        // Another severity matches nothing.
        await monitoring.AlertAsync("low", severity: "low");
        Assert.Empty(await RunsAsync(w));
        await monitoring.AlertAsync("low", "resolved", "low");

        await monitoring.AlertAsync("disk");
        await _factory.Services.GetRequiredService<RunbookJobs>().RunOnceAsync(w.Tenant.Id, Ct);
        await using var db = TestData.AppContext(_database, w.Tenant);
        var run = await db.RunbookRuns.AsNoTracking().SingleAsync(r => !r.DryRun, Ct);
        Assert.Equal((RunbookTrigger.Alert, RunbookRunStatus.Verifying, (Guid?)w.Server, (Guid?)null), (run.Trigger, run.Status, run.ConfigurationItemId, run.RequestedById));

        // A run a person starts on the same alerts ends with its steps, while they still fire.
        var byHand = await StartAsync(w.Agent, id, new { alertGroupId = run.AlertGroupId, configurationItemId = w.Server });
        Assert.Equal("Succeeded", Status(await FinishAsync(w, byHand)));
        Assert.Equal(RunbookRunStatus.Verifying, (await db.RunbookRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct)).Status);

        await monitoring.AlertAsync("disk", "resolved");
        Assert.Equal("Succeeded", Status(await FinishAsync(w, run.Id)));
        Assert.Empty(await db.RunbookSignals.ToListAsync(Ct));
        Assert.Contains(await _database.AuditAsync(w.Tenant), e => e.Action == "runbooks.run.started" && e.ActorType == "System");
    }

    [Fact]
    public async Task An_event_rules_runbook_that_does_not_help_raises_the_incident_with_its_output_and_repeated_failures_pause_it()
    {
        using var w = await SetUpAsync("rbk-breaker");
        using var monitoring = await MonitoringAsync(w);
        // Dry runs send nothing, so the version is approved; the platform then reports every real job as failed.
        _systems.RestBody = """{"id":"9","status":"failed"}""";
        var id = await CreateAsync(w, "clean", [JobStep(w)], automatic: new { startItself = false, verifyMinutes = 0, pauseAfterFailures = 2, perItemPerHour = 10 });
        await ApproveAsync(w, id);
        await RuleAsync(w, id);

        await monitoring.AlertAsync("a");
        await using var db = TestData.AppContext(_database, w.Tenant);
        Assert.Equal(AlertGroupOutcome.Runbook, (await db.AlertGroups.AsNoTracking().SingleAsync(Ct)).Outcome);
        var run = Assert.Single(await RunsAsync(w));
        Assert.Equal((RunbookTrigger.EventRule, RunbookRunStatus.Failed), (run.Trigger, run.Status));
        var ticket = await db.Tickets.AsNoTracking().Include(t => t.Incident).SingleAsync(t => t.Id == run.TicketId, Ct);
        Assert.Equal((TicketChannel.Monitoring, 2), (ticket.Channel, ticket.Incident!.Priority));
        Assert.Contains("clean", (await db.TicketComments.AsNoTracking().SingleAsync(c => c.TicketId == ticket.Id && c.Visibility == CommentVisibility.Internal, Ct)).Body, StringComparison.Ordinal);
        await _factory.DeliverNotificationsAsync(w.Tenant);
        Assert.Contains("runbook.failed", (await w.Admin.InboxAsync()).Events());

        // The second failure in a row opens the circuit; the next alert goes to people at once.
        await monitoring.AlertAsync("a", "resolved");
        await db.AlertGroups.ExecuteUpdateAsync(s => s.SetProperty(g => g.LastAlertAt, DateTimeOffset.UtcNow.AddDays(-1)), Ct);
        await monitoring.AlertAsync("b");
        Assert.Equal(2, (await RunsAsync(w)).Count);
        var paused = await w.Admin.SendOkAsync(HttpMethod.Get, "/api/v1/runbook-automation");
        Assert.True((bool)paused["paused"]!.AsArray().Single()!["afterFailures"]!);
        await _factory.DeliverNotificationsAsync(w.Tenant);
        Assert.Contains("runbook.paused", (await w.Admin.InboxAsync()).Events());
        await monitoring.AlertAsync("b", "resolved");
        await db.AlertGroups.ExecuteUpdateAsync(s => s.SetProperty(g => g.LastAlertAt, DateTimeOffset.UtcNow.AddDays(-1)), Ct);
        await monitoring.AlertAsync("c");
        Assert.Equal(2, (await RunsAsync(w)).Count);
        Assert.Equal(3, await db.Tickets.CountAsync(t => t.Type == TicketType.Incident, Ct));
        Assert.Contains((await _database.AuditAsync(w.Tenant)), e => e.Action == "runbooks.automatic.refused" && e.Metadata!.Contains("circuit-open", StringComparison.Ordinal));

        // A person resumes it; by hand it runs all the time.
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/automatic/resume")).StatusCode);
        var resumed = await w.Admin.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/automatic/resume");
        Assert.Null(resumed["automaticPausedAt"]);
    }

    [Fact]
    public async Task The_kill_switch_and_the_limits_hold_automatic_runs_back_but_not_people()
    {
        using var w = await SetUpAsync("rbk-limits");
        var trigger = new { kind = "Incident", match = "All", conditions = new object[] { new { field = "ciClass", op = "in", value = new[] { w.ServerClass } }, new { field = "priority", op = "lte", value = 4 } } };
        var id = await CreateAsync(w, "clean", [ScriptStep(w)], automatic: Automatic(perItemPerHour: 1, triggers: trigger));
        await ApproveAsync(w, id);

        Assert.Equal(HttpStatusCode.Forbidden, (await w.Agent.SendAsync(HttpMethod.Put, "/api/v1/settings/runbooks/pause", new { paused = true })).StatusCode);
        await w.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/runbooks/pause", new { paused = true });
        var held = await IncidentAsync(w);
        Assert.Empty(await RunsAsync(w));
        await using var db = TestData.AppContext(_database, w.Tenant);
        Assert.Contains("paused for the whole organisation", (await db.TicketComments.AsNoTracking().SingleAsync(c => c.TicketId == held, Ct)).Body, StringComparison.Ordinal);
        Assert.Equal("Succeeded", Status(await FinishAsync(w, await StartAsync(w.Agent, id, new { ticketId = held }))));

        await w.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/runbooks/pause", new { paused = false });
        await IncidentAsync(w);
        var run = (await RunsAsync(w)).Single(r => r.Trigger != RunbookTrigger.Manual);
        Assert.Equal((RunbookTrigger.Incident, RunbookRunStatus.Succeeded), (run.Trigger, run.Status));
        await IncidentAsync(w);
        Assert.Equal(2, (await RunsAsync(w)).Count);
        Assert.Contains(await _database.AuditAsync(w.Tenant), e => e.Action == "runbooks.automatic.refused" && e.Metadata!.Contains("limit-item", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_item_in_a_maintenance_window_is_left_alone_unless_the_runbook_allows_it()
    {
        using var w = await SetUpAsync("rbk-window");
        using var monitoring = await MonitoringAsync(w);
        var no = await CreateAsync(w, "not-now", [ScriptStep(w)], automatic: Automatic());
        await ApproveAsync(w, no);
        await w.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/maintenance-windows", new
        {
            title = Text("Patching", "التحديث"), startsAt = DateTimeOffset.UtcNow.AddMinutes(-5), endsAt = DateTimeOffset.UtcNow.AddHours(1), configurationItemIds = new[] { w.Server },
        }, HttpStatusCode.Created);
        await monitoring.AlertAsync("a");
        Assert.Empty(await RunsAsync(w));

        var yes = await CreateAsync(w, "also-then", [ScriptStep(w)], automatic: new { startItself = true, inMaintenance = true, verifyMinutes = 0, triggers = new[] { SevereAlert } });
        await ApproveAsync(w, yes);
        await monitoring.AlertAsync("a", "resolved");
        await using var db = TestData.AppContext(_database, w.Tenant);
        await db.AlertGroups.ExecuteUpdateAsync(s => s.SetProperty(g => g.LastAlertAt, DateTimeOffset.UtcNow.AddDays(-1)), Ct);
        await monitoring.AlertAsync("b");
        Assert.Equal(yes, Assert.Single(await RunsAsync(w)).RunbookId);
        // Alerts of maintenance raise no incident, whatever comes of the run.
        Assert.False(await db.Tickets.AnyAsync(t => t.Type == TicketType.Incident, Ct));
    }

    [Fact]
    public async Task A_high_risk_run_waits_for_two_different_people_who_see_what_it_would_do()
    {
        using var w = await SetUpAsync("rbk-high");
        using var lead = await _factory.ForTenant(w.Tenant).SignedInAsync(_database, w.Tenant, BuiltInRoles.TeamLead);
        var id = await CreateAsync(w, "restart", [ScriptStep(w), DrainStep(w)], changesSystems: true, automatic: Automatic(verifyMinutes: 0, triggers: SevereAlert));
        await ApproveAsync(w, id, "High");
        _systems.RestCalls.Clear();
        var incident = await IncidentAsync(w);

        Assert.Equal("approval-needed", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { ticketId = incident })).ProblemAsync()).Code);
        var asked = await w.Agent.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { ticketId = incident, askApproval = true }, HttpStatusCode.Accepted);
        Assert.Equal("WaitingApproval", Status(asked));
        var run = Guid.Parse((string)asked["run"]!["id"]!);
        await _factory.Services.GetRequiredService<RunbookJobs>().RunOnceAsync(w.Tenant.Id, Ct);
        Assert.Empty(_systems.RestCalls);
        await _factory.DeliverNotificationsAsync(w.Tenant);
        Assert.Contains("runbook.approval-requested", (await lead.InboxAsync()).Events());

        // The person who asked neither sees it waiting nor may approve it.
        Assert.Empty((await w.Agent.SendOkAsync(HttpMethod.Get, "/api/v1/ai/approvals"))["items"]!.AsArray());
        var waiting = (await lead.SendOkAsync(HttpMethod.Get, "/api/v1/ai/approvals"))["items"]!.AsArray();
        Assert.Equal(["changes.manage", "runbooks.run"], waiting.Select(a => (string)a!["permission"]!).Order(StringComparer.Ordinal));
        Guid Of(string permission) => Guid.Parse((string)waiting.Single(a => (string)a!["permission"]! == permission)!["id"]!);
        Assert.Equal("four-eyes", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{Of("runbooks.run")}/approve")).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{Of("changes.manage")}/approve")).StatusCode);

        var shown = await lead.SendOkAsync(HttpMethod.Get, $"/api/v1/ai/approvals/{Of("runbooks.run")}/runbook");
        Assert.Contains("/hosts/web-01/drain", (string)shown["preview"]!["steps"]!.AsArray().Single(s => (string)s!["key"]! == "drain" && (string)s["phase"]! == "Forward")!["request"]!, StringComparison.Ordinal);
        Assert.Contains(shown["impact"]!["impact"]!["items"]!.AsArray(), i => i!.ToJsonString().Contains("E-services", StringComparison.Ordinal));
        Assert.Equal("changes.manage", (string)shown["otherApprovals"]!.AsArray().Single()!["permission"]!);

        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{Of("runbooks.run")}/approve");
        Assert.Equal("four-eyes", (await (await lead.SendAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{Of("changes.manage")}/approve")).ProblemAsync()).Code);
        Assert.Equal("WaitingApproval", Status(await w.Agent.SendOkAsync(HttpMethod.Get, $"/api/v1/runbook-runs/{run}")));
        await w.Approver.SendOkAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{Of("changes.manage")}/approve", new { note = "Go" });
        var done = await FinishAsync(w, run);
        Assert.Equal("Succeeded", Status(done));
        Assert.NotNull(done["run"]!["change"]);
        Assert.Single(_systems.RestCalls);

        // Refused: nothing runs, and the other approval is closed.
        var second = await w.Agent.SendOkAsync(HttpMethod.Post, $"/api/v1/runbooks/{id}/run", new { ticketId = incident, askApproval = true }, HttpStatusCode.Accepted);
        var refuse = (await lead.SendOkAsync(HttpMethod.Get, "/api/v1/ai/approvals"))["items"]!.AsArray()[0]!["id"];
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{refuse}/reject", new { note = "Not today" });
        Assert.Equal("Rejected", Status(await FinishAsync(w, Guid.Parse((string)second["run"]!["id"]!))));
        await using var db = TestData.AppContext(_database, w.Tenant);
        Assert.False(await db.McpActions.AnyAsync(a => a.Status == McpActionStatus.Pending, Ct));
        Assert.Single(_systems.RestCalls);
    }

    [Fact]
    public async Task A_workflow_rules_medium_runbook_waits_for_one_person_of_the_team_and_expires_when_nobody_answers()
    {
        using var w = await SetUpAsync("rbk-rule");
        var id = await CreateAsync(w, "clean", [ScriptStep(w)]);
        await ApproveAsync(w, id, "Medium");
        await w.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/workflow-rules", new
        {
            name = Text("Clean up", "تنظيف"), trigger = "TicketCreated", recordType = "Incident", conditions = Array.Empty<object>(), actions = new[] { new { type = "runbook", runbookId = id } },
        }, HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.SendAsync(HttpMethod.Post, "/api/v1/workflow-rules", new
        {
            name = Text("Not here", "ليس هنا"), trigger = "TicketCreated", recordType = "Problem", conditions = Array.Empty<object>(), actions = new[] { new { type = "runbook", runbookId = id } },
        })).StatusCode);

        await IncidentAsync(w);
        var run = Assert.Single(await RunsAsync(w));
        Assert.Equal((RunbookTrigger.WorkflowRule, RunbookRunStatus.WaitingApproval), (run.Trigger, run.Status));
        var approval = (await w.Agent.SendOkAsync(HttpMethod.Get, "/api/v1/ai/approvals"))["items"]!.AsArray().Single()!;
        // Paused meanwhile: the approval is not lost, it is given again later.
        await w.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/runbooks/pause", new { paused = true });
        Assert.Equal("automation-paused", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{approval["id"]}/approve")).ProblemAsync()).Code);
        await w.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/runbooks/pause", new { paused = false });
        await w.Agent.SendOkAsync(HttpMethod.Post, $"/api/v1/ai/approvals/{approval["id"]}/approve");
        Assert.Equal("Succeeded", Status(await FinishAsync(w, run.Id)));

        await IncidentAsync(w);
        var late = (await RunsAsync(w))[^1];
        await _database.ExecuteAsOwnerAsync("UPDATE runbook_runs SET created_at = now() - interval '2 days', next_attempt_at = now() WHERE id = @id", ("id", late.Id));
        await _factory.Services.GetRequiredService<RunbookJobs>().RunOnceAsync(w.Tenant.Id, Ct);
        Assert.Equal("Expired", Status(await w.Agent.SendOkAsync(HttpMethod.Get, $"/api/v1/runbook-runs/{late.Id}")));
    }

    [Fact]
    public async Task The_ai_only_chooses_among_offered_runbooks_and_starts_low_risk_ones_only_when_the_tenant_lets_it()
    {
        using var w = await SetUpAsync("rbk-ai");
        await using var fake = await FakeAiProvider.StartAsync();
        var provider = (await w.Admin.SendOkAsync(HttpMethod.Post, "/api/v1/ai/providers", new { name = "Local model", kind = "OpenAICompatible", endpoint = new Uri(fake.Url, "v1").ToString() }, HttpStatusCode.Created)).Id();
        await w.Admin.SendOkAsync(HttpMethod.Put, $"/api/v1/ai/features/{AiFeatures.RunbookSuggest}", new { enabled = true, providerId = provider, model = "test-model" });
        var trigger = new { kind = "Incident", match = "All", conditions = new object[] { new { field = "ciClass", op = "in", value = new[] { w.ServerClass } } } };
        var id = await CreateAsync(w, "clean", [ScriptStep(w)], automatic: Automatic(startItself: false, triggers: trigger));
        await ApproveAsync(w, id);

        // A runbook that was not offered is no answer.
        fake.Respond = body => body.Contains("Task: runbookSuggest.", StringComparison.Ordinal) ? """{"runbook":"r7","inputs":{},"confidence":99,"reason":"x"}""" : null;
        var first = await IncidentAsync(w);
        Assert.Empty(await RunsAsync(w));
        Assert.Empty(await w.Agent.ArrayAsync($"/api/v1/runbook-suggestions?ticketId={first}"));

        fake.Respond = body => body.Contains("Task: runbookSuggest.", StringComparison.Ordinal) ? """{"runbook":"r1","inputs":{"reason":"The disk is full","command":"rm -rf"},"confidence":90,"reason":"It frees space."}""" : null;
        var second = await IncidentAsync(w);
        Assert.Empty(await RunsAsync(w));
        var suggestion = (await w.Agent.ArrayAsync($"/api/v1/runbook-suggestions?ticketId={second}")).Single()!;
        // Only the runbook's own inputs are taken over.
        Assert.Equal("""{"reason":"The disk is full"}""", suggestion["values"]!.ToJsonString());
        await w.Agent.SendOkAsync(HttpMethod.Post, $"/api/v1/runbook-suggestions/{suggestion["id"]}/run", expected: HttpStatusCode.Accepted);
        Assert.Equal(RunbookTrigger.Manual, Assert.Single(await RunsAsync(w)).Trigger);
        Assert.Equal("suggestion-decided", (await (await w.Agent.SendAsync(HttpMethod.Post, $"/api/v1/runbook-suggestions/{suggestion["id"]}/run")).ProblemAsync()).Code);

        await w.Admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/runbooks", new { aiMayStartLowRisk = true });
        await IncidentAsync(w);
        var run = (await RunsAsync(w))[^1];
        Assert.Equal((RunbookTrigger.Ai, RunbookRunStatus.Succeeded), (run.Trigger, run.Status));
        Assert.Contains(await _database.AuditAsync(w.Tenant), e => e.Action == "runbooks.run.started" && e.Metadata!.Contains("aiSuggestionId", StringComparison.Ordinal));
    }
}
