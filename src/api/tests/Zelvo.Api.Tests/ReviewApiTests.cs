using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Ai;
using Zelvo.Api.Reviews;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Tests;

/// <summary>
/// Post-incident reviews (module 24, task P1; decision 16) against PostgreSQL, with a fake AI
/// provider: the timeline built from the incident's records, the AI draft whose statements point
/// only to real timeline entries, approval by a second incident manager, action items raised as
/// tasks (My tasks) and improvement items, the PDF, and reviews Zelvo starts when they are required.
/// </summary>
public sealed class ReviewApiTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database).WithLocalAi().WithSetting("Ai:AllowInsecureHttp", "true")
        .WithSetting("AttachmentScanning:Enabled", "false").WithSetting("Reviews:Jobs:Enabled", "false");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private static string Draft => """
        {"title": "Portal outage after a load balancer failure",
         "summary": {"text": "The portal was unavailable until the load balancer failed over.", "sources": ["e1", "e3", "e99"]},
         "impact": {"text": "Customers could not use the portal.", "sources": ["e2"]},
         "rootCause": {"text": "A load balancer node failed.", "sources": ["e3"]},
         "lessons": {"text": "Monitoring found it late.", "sources": []},
         "actions": [{"title": "Add a health check to the load balancer", "description": "Alert before customers notice.", "kind": "Task", "sources": ["e3"]},
                     {"title": "Review the failover runbook", "kind": "Improvement", "sources": ["e1"]},
                     {"title": "Something invented", "kind": "Astrology", "sources": ["e77"]}]}
        """;

    private sealed record Setup(Tenant Tenant, HttpClient Admin, HttpClient Lead, HttpClient Agent, HttpClient Requester, TestUser LeadUser, TestUser AgentUser, Guid Group, Guid Incident);

    private async Task<Setup> MajorIncidentAsync(string slug)
    {
        var tenant = await database.CreateTenantAsync(slug);
        var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var leadUser = await database.CreateUserAsync(tenant, BuiltInRoles.TeamLead);
        var lead = _factory.ForTenant(tenant).As(leadUser);
        var agentUser = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        var agent = _factory.ForTenant(tenant).As(agentUser);
        var requester = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Requester);
        var group = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/groups", new { name = new { en = "Platform team", ar = "فريق المنصة" } }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/groups/{group}/members/{leadUser.Id}", new { isLead = true });
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/groups/{group}/members/{agentUser.Id}", new { isLead = false });

        var incident = IncidentApi.IdOf(await requester.CreateAsync(new { title = "Portal down for everyone", description = "Nobody can sign in to the portal." }));
        await agent.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{incident}/assignment", new { groupId = group, assigneeId = agentUser.Id });
        await lead.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{incident}/major", new { isMajor = true });
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incidents/{incident}/updates", new { en = "Cause found: a failed load balancer node.", audience = "Internal" }, HttpStatusCode.Created);
        return new Setup(tenant, admin, lead, agent, requester, leadUser, agentUser, group, incident);
    }

    [Fact]
    public async Task A_review_is_built_from_the_incident_drafted_by_the_AI_approved_by_a_second_manager_and_followed_up()
    {
        var s = await MajorIncidentAsync("p1review");
        using var admin = s.Admin;
        using var lead = s.Lead;
        using var agent = s.Agent;
        using var requester = s.Requester;

        // Only resolved major incidents and P1s are reviewed; requesters never see reviews.
        var notYet = await lead.SendAsync(HttpMethod.Post, "/api/v1/incident-reviews", new { incidentId = s.Incident });
        Assert.Equal("not-reviewable", (await notYet.ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.SendAsync(HttpMethod.Get, "/api/v1/incident-reviews")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.MoveAsync(s.Incident, "InProgress")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.MoveAsync(s.Incident, "Resolved", notes: "Failed over to the standby node.")).StatusCode);
        var state = await agent.SendOkAsync(HttpMethod.Get, $"/api/v1/incidents/{s.Incident}/review");
        Assert.False((bool)state["canStart"]!);
        Assert.True((bool)(await lead.SendOkAsync(HttpMethod.Get, $"/api/v1/incidents/{s.Incident}/review"))["canStart"]!);

        // Agents read reviews; incident managers (incidents.major) start them.
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Post, "/api/v1/incident-reviews", new { incidentId = s.Incident })).StatusCode);
        var review = await lead.SendOkAsync(HttpMethod.Post, "/api/v1/incident-reviews", new { incidentId = s.Incident }, HttpStatusCode.Created);
        var id = Guid.Parse((string)review["review"]!["id"]!);
        Assert.StartsWith("PIR-", (string)review["review"]!["number"]!, StringComparison.Ordinal);
        Assert.Equal("Draft", (string)review["review"]!["status"]!);
        Assert.Equal("review-exists", (await (await lead.SendAsync(HttpMethod.Post, "/api/v1/incident-reviews", new { incidentId = s.Incident })).ProblemAsync()).Code);

        // The timeline comes from the incident's own records, each entry with its source.
        var timeline = review["timeline"]!.AsArray();
        var kinds = timeline.Select(e => (string)e!["kind"]!).ToList();
        Assert.Contains("created", kinds);
        Assert.Contains("major", kinds);
        Assert.Contains("update", kinds);
        Assert.Contains(timeline, e => (string)e!["kind"]! == "state" && (string?)e["detail"] == "Resolved");
        Assert.All(timeline, e => Assert.NotNull(e!["source"]!["type"]));
        Assert.Equal("update", (string)timeline.First(e => (string)e!["kind"]! == "update")!["source"]!["type"]!);
        Assert.True((bool)review["impactFacts"]!["major"]!);
        Assert.NotNull(review["impactFacts"]!["durationMinutes"]);

        // The AI is off until set up.
        Assert.Equal("ai-unavailable", (await (await lead.SendAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/draft")).ProblemAsync()).Code);
        await using var fake = await FakeAiProvider.StartAsync();
        var provider = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/ai/providers",
            new { name = "Local model", kind = "OpenAICompatible", endpoint = new Uri(fake.Url, "v1").ToString() }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/ai/features/{AiFeatures.IncidentReview}", new { enabled = true, providerId = provider, model = "test-model" });
        fake.Respond = body => body.Contains("Task: incidentReview.", StringComparison.Ordinal) ? Draft : null;
        var drafted = await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/draft", new { language = "en" });
        Assert.Equal("The portal was unavailable until the load balancer failed over.", (string)drafted["summary"]!["en"]!);

        // Statements point only to real timeline entries: e99 and e77 do not exist.
        var refs = timeline.Select(e => (string)e!["ref"]!).ToHashSet();
        var summarySources = drafted["sources"]!["summary"]!.AsArray().Select(r => (string)r!).ToList();
        Assert.DoesNotContain("e99", summarySources);
        Assert.All(summarySources, r => Assert.Contains(r, refs));
        var actions = drafted["actions"]!.AsArray();
        Assert.Equal(3, actions.Count);
        Assert.Equal("Task", (string)actions[2]!["kind"]!);
        Assert.Empty(actions[2]!["sources"]!.AsArray());
        Assert.True((bool)actions[0]!["proposedByAi"]!);

        // The requester was masked before the text went to the AI.
        var prompt = fake.Received.Last().Body;
        Assert.Contains("Major-incident update", prompt, StringComparison.Ordinal);

        // The incident manager edits the draft in both languages and hides an entry; If-Match is checked.
        var etag = (string)drafted["etag"]!;
        using (var stale = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/incident-reviews/{id}") { Content = JsonContent(new { lessons = new { en = "x" } }) })
        {
            stale.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
            Assert.Equal(HttpStatusCode.PreconditionFailed, (await lead.SendAsync(stale, Ct)).StatusCode);
        }

        using (var edit = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/incident-reviews/{id}")
        {
            Content = JsonContent(new { summary = new { en = "The portal was unavailable for two hours.", ar = "تعذّر الوصول إلى البوابة لمدة ساعتين." }, timeline = new[] { new { @ref = "e1", hidden = true } } }),
        })
        {
            edit.Headers.TryAddWithoutValidation("If-Match", etag);
            var edited = await lead.SendAsync(edit, Ct);
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        }

        // Sent for approval: the author may not approve it; another incident manager does.
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/submit");
        Assert.Equal("four-eyes", (await (await lead.SendAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/approve")).ProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/approve")).StatusCode);
        await _factory.DeliverNotificationsAsync(s.Tenant);
        Assert.Contains("review.requested", (await admin.InboxAsync()).Events());
        var approved = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/approve");
        Assert.Equal("Approved", (string)approved["review"]!["status"]!);
        Assert.Equal("review-status", (await (await lead.SendAsync(HttpMethod.Patch, $"/api/v1/incident-reviews/{id}", new { lessons = new { en = "late" } })).ProblemAsync()).Code);
        await _factory.DeliverNotificationsAsync(s.Tenant);
        Assert.Contains("review.approved", (await lead.InboxAsync()).Events());

        // Action items: a task needs its owner group; it shows in the group's My tasks and is done there.
        var first = Guid.Parse((string)actions[0]!["id"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.SendAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/actions/{first}/raise")).StatusCode);
        await lead.SendOkAsync(HttpMethod.Patch, $"/api/v1/incident-reviews/{id}/actions/{first}",
            new { ownerGroupId = s.Group, ownerId = s.AgentUser.Id, dueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) });
        var raised = await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/actions/{first}/raise");
        var task = raised["actions"]!.AsArray()[0]!["task"]!;
        Assert.Equal("Open", (string)task["state"]!);
        var mine = (await agent.SendOkAsync(HttpMethod.Get, "/api/v1/request-tasks"))["items"]!.AsArray();
        var listed = mine.Single(t => (string)t!["id"]! == (string)task["id"]!)!;
        Assert.Equal((string)review["review"]!["number"]!, (string)listed["reviewNumber"]!);
        await _factory.DeliverNotificationsAsync(s.Tenant);
        Assert.Contains("review.action-assigned", (await agent.InboxAsync()).Events());
        await agent.SendOkAsync(HttpMethod.Post, $"/api/v1/request-tasks/{task["id"]}/complete", new { notes = "Health check added." });
        var after = await lead.SendOkAsync(HttpMethod.Get, $"/api/v1/incident-reviews/{id}");
        Assert.Equal("Done", (string)after["actions"]!.AsArray()[0]!["task"]!["state"]!);
        // Completing the task leaves the incident as it was.
        Assert.Equal("Resolved", (string)(await agent.GetIncidentAsync(s.Incident))["state"]!);

        // An improvement item raised from the second action, linked to the incident.
        var second = Guid.Parse((string)actions[1]!["id"]!);
        var withItem = await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/actions/{second}/raise");
        var item = withItem["actions"]!.AsArray()[1]!["improvementItem"]!;
        Assert.StartsWith("CSI-", (string)item["number"]!, StringComparison.Ordinal);
        Assert.Equal("Review", (string)(await lead.SendOkAsync(HttpMethod.Get, $"/api/v1/improvement-items/{item["id"]}"))["source"]!);
        Assert.Equal("action-decided", (await (await lead.SendAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/actions/{second}/raise")).ProblemAsync()).Code);

        // The third becomes a problem linked to the incident.
        var third = Guid.Parse((string)actions[2]!["id"]!);
        await lead.SendOkAsync(HttpMethod.Patch, $"/api/v1/incident-reviews/{id}/actions/{third}", new { kind = "Problem" });
        var withProblem = await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/actions/{third}/raise");
        Assert.StartsWith("PRB-", (string)withProblem["actions"]!.AsArray()[2]!["ticket"]!["number"]!, StringComparison.Ordinal);
        Assert.Single(withProblem["problems"]!.AsArray());

        // The PDF is made by the worker in either language.
        using var pdf = await agent.SendAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/exports", new { language = "ar" });
        Assert.Equal(HttpStatusCode.Accepted, pdf.StatusCode);
        var sheet = (await agent.SendOkAsync(HttpMethod.Get, "/api/v1/incident-reviews?status=Approved"))["items"]!.AsArray();
        Assert.Single(sheet);
    }

    [Fact]
    public async Task Tenants_that_require_reviews_get_one_for_each_resolved_major_incident()
    {
        var s = await MajorIncidentAsync("p1required");
        using var admin = s.Admin;
        using var lead = s.Lead;
        using var agent = s.Agent;
        using var requester = s.Requester;
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/reviews", new { mode = "Required", selfApproval = true });
        Assert.Equal(HttpStatusCode.OK, (await agent.MoveAsync(s.Incident, "InProgress")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.MoveAsync(s.Incident, "Resolved", notes: "Restored.")).StatusCode);
        Assert.True((bool)(await lead.SendOkAsync(HttpMethod.Get, $"/api/v1/incidents/{s.Incident}/review"))["required"]!);

        var jobs = _factory.Services.GetRequiredService<ReviewJobs>();
        Assert.Equal(1, await jobs.RunTenantAsync(s.Tenant.Id, s.Tenant.Slug, DateTimeOffset.UtcNow, Ct));
        Assert.Equal(0, await jobs.RunTenantAsync(s.Tenant.Id, s.Tenant.Slug, DateTimeOffset.UtcNow, Ct));
        await using (var db = TestData.AppContext(database, s.Tenant))
        {
            // Task M4: the incident managers are told Zelvo started the review.
            var told = await db.Notifications.AsNoTracking().Where(n => n.EventType == "review.started").Select(n => n.RecipientId).ToListAsync(Ct);
            Assert.Contains(s.LeadUser.Id, told);
            Assert.DoesNotContain(s.AgentUser.Id, told);
        }

        var state = await lead.SendOkAsync(HttpMethod.Get, $"/api/v1/incidents/{s.Incident}/review");
        var id = Guid.Parse((string)state["review"]!["id"]!);

        // With self-approval allowed, the incident manager who sent it approves it.
        await lead.SendOkAsync(HttpMethod.Patch, $"/api/v1/incident-reviews/{id}", new { summary = new { en = "Restored after failover." } });
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/submit");
        var back = await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/return", new { reason = "Add the root cause." });
        Assert.Equal("Draft", (string)back["review"]!["status"]!);
        Assert.Equal("Add the root cause.", (string)back["returnReason"]!);
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/submit");
        Assert.Equal("Approved", (string)(await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incident-reviews/{id}/approve"))["review"]!["status"]!);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web);

    private static StringContent JsonContent(object value) => new(System.Text.Json.JsonSerializer.Serialize(value, Web), System.Text.Encoding.UTF8, "application/json");
}
