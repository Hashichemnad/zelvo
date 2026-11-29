using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zelvo.Api.Improvement;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;

namespace Zelvo.Api.Tests;

/// <summary>
/// Experience surveys and experience targets, XLAs (module 25, task P3; decision 19) against PostgreSQL.
/// </summary>
public sealed class SurveyApiTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly ApiFactory _factory = ApiFactory.ForDatabase(database).WithSetting("AttachmentScanning:Enabled", "false");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private SurveyJobs Jobs => _factory.Services.GetRequiredService<SurveyJobs>();

    private static object Field(string key, string type, string en, string ar, bool required = false) =>
        new { type = "Field", field = new { key, type, required, label = new { en, ar } } };

    private static async Task<Guid> SurveyFormAsync(HttpClient admin, string key)
    {
        var id = (await admin.SendOkAsync(HttpMethod.Post, "/api/v1/forms", new
        {
            key, kind = "Survey", name = new { en = "Resolution survey", ar = "استبيان ما بعد الحل" },
            schema = new
            {
                elements = new[]
                {
                    Field("score", "Score", "How likely are you to recommend us?", "ما مدى احتمال أن توصوا بنا؟", required: true),
                    Field("effort", "Effort", "How hard was it to get help?", "ما مدى صعوبة الحصول على المساعدة؟"),
                    Field("comment", "Text", "Anything else?", "هل من ملاحظات أخرى؟"),
                },
            },
        }, HttpStatusCode.Created)).Id();
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/forms/{id}/publish");
        return id;
    }

    private static async Task<Guid> ResolvedIncidentAsync(HttpClient requester, HttpClient agent, string title)
    {
        var id = IncidentApi.IdOf(await requester.CreateAsync(new { title }));
        Assert.Equal(HttpStatusCode.OK, (await agent.MoveAsync(id, "Resolved", notes: "Fixed.")).StatusCode);
        return id;
    }

    [Fact]
    public async Task A_resolution_survey_samples_resolved_tickets_limits_people_and_follows_up_low_scores()
    {
        var tenant = await database.CreateTenantAsync("p3res");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        using var agent = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Agent);
        var person = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        using var requester = _factory.ForTenant(tenant).As(person);
        using var stranger = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.Requester);

        var formId = await SurveyFormAsync(admin, "resolution");

        // Survey forms are never bound to tickets.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, "/api/v1/form-bindings", new { recordType = "Incident", formId })).StatusCode);
        Assert.Equal("Survey", (string)(await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/forms/{formId}"))["kind"]!);

        // Only survey administrators make surveys; a follow-up needs a score question.
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Post, "/api/v1/surveys", new { name = new { en = "x" }, formId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, "/api/v1/surveys",
            new { name = new { en = "x" }, formId, followUpBelow = 4 })).StatusCode);
        var survey = await admin.SendOkAsync(HttpMethod.Post, "/api/v1/surveys", new
        {
            name = new { en = "How did we do?", ar = "كيف كانت خدمتنا؟" }, formId, trigger = "AfterResolution", samplePercent = 100,
            scoreField = "score", effortField = "effort", followUpBelow = 4,
        }, HttpStatusCode.Created);
        var surveyId = survey.Id();
        Assert.False((bool)survey["active"]!);

        // Tickets resolved before the survey started are not asked about.
        await ResolvedIncidentAsync(requester, agent, "Before the survey");
        await admin.SendOkAsync(HttpMethod.Patch, $"/api/v1/surveys/{surveyId}", new { active = true });
        var incident = await ResolvedIncidentAsync(requester, agent, "Laptop will not start");
        var run = await Jobs.RunTenantAsync(tenant.Id, tenant.Slug, DateTimeOffset.UtcNow.AddSeconds(5), Ct);
        Assert.Equal(1, run!.Invited);

        // The invitation is a notification to the requester; nobody else sees it.
        await _factory.DeliverNotificationsAsync(tenant);
        Assert.Contains("survey.invited", (await requester.InboxAsync()).Events());
        var mine = await requester.ArrayAsync("/api/v1/me/surveys");
        var invitationId = Guid.Parse((string)mine.Single()!["invitationId"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.SendAsync(HttpMethod.Get, $"/api/v1/me/surveys/{invitationId}")).StatusCode);
        var form = await requester.SendOkAsync(HttpMethod.Get, $"/api/v1/me/surveys/{invitationId}");
        Assert.False((bool)form["anonymous"]!);
        Assert.Equal(3, form["form"]!["fields"]!.AsArray().Count);

        // The form engine checks the answers: a score is a whole number from 0 to 10.
        Assert.Equal(HttpStatusCode.BadRequest, (await requester.SendAsync(HttpMethod.Post, $"/api/v1/me/surveys/{invitationId}",
            new { answers = new { score = 11 } })).StatusCode);
        var answered = await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/surveys/{invitationId}",
            new { answers = new { score = 3, effort = 4, comment = "It took three calls." } });

        // A low score raises a complaint with the person's own words, for the ticket's group.
        var followUp = (string)answered["followUpNumber"]!;
        Assert.StartsWith("CMP-", followUp, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Gone, (await requester.SendAsync(HttpMethod.Post, $"/api/v1/me/surveys/{invitationId}", new { answers = new { score = 9 } })).StatusCode);
        await using (var db = TestData.AppContext(database, tenant))
        {
            var complaint = await db.Tickets.AsNoTracking().SingleAsync(t => t.Number == followUp, Ct);
            Assert.Equal("It took three calls.", complaint.Description);
            Assert.Equal(person.Id, complaint.RequesterId);
            var response = await db.SurveyResponses.AsNoTracking().SingleAsync(Ct);
            Assert.Equal((person.Id, incident, 3, 4), (response.UserId!.Value, response.TicketId!.Value, response.Score!.Value, response.Effort!.Value));
        }

        // At most one survey per person in 30 days.
        await ResolvedIncidentAsync(requester, agent, "Printer offline");
        var again = await Jobs.RunTenantAsync(tenant.Id, tenant.Slug, DateTimeOffset.UtcNow.AddSeconds(10), Ct);
        Assert.Equal(0, again!.Invited);
        Assert.Empty(await requester.ArrayAsync("/api/v1/me/surveys"));

        // Results: per question, with the net score; audited.
        var results = await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/surveys/{surveyId}/results");
        Assert.Equal((1, 3.0, -100.0, 4.0), ((int)results["responses"]!, (double)results["averageScore"]!, (double)results["netScore"]!, (double)results["averageEffort"]!));
        var score = results["questions"]!.AsArray().Single(q => (string)q!["key"]! == "score")!;
        Assert.Equal(11, score["counts"]!.AsArray().Count);
        Assert.Equal("It took three calls.", (string)results["questions"]!.AsArray().Single(q => (string)q!["key"]! == "comment")!["texts"]!.AsArray().Single()!);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.SendAsync(HttpMethod.Get, $"/api/v1/surveys/{surveyId}/results")).StatusCode);

        // Experience targets beside the SLAs and in the experience dashboard.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, "/api/v1/experience-targets",
            new { name = new { en = "Score" }, metric = "SurveyScore", target = 8 })).StatusCode);
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/experience-targets",
            new { name = new { en = "Score of 8 or more", ar = "درجة 8 فأكثر" }, metric = "SurveyScore", surveyId, target = 8 }, HttpStatusCode.Created);
        await admin.SendOkAsync(HttpMethod.Post, "/api/v1/experience-targets",
            new { name = new { en = "Reopened at most 10 %", ar = "إعادة الفتح 10 % كحد أقصى" }, metric = "ReopenRate", target = 10, period = "Quarter" }, HttpStatusCode.Created);
        var sla = await admin.SendOkAsync(HttpMethod.Get, "/api/v1/reports/sla");
        var xla = sla["experience"]!.AsArray().Single(x => (string)x!["metric"]! == "SurveyScore")!;
        Assert.Equal((3.0, false, true), ((double)xla["value"]!, (bool)xla["met"]!, (bool)xla["higherIsBetter"]!));
        var reopen = sla["experience"]!.AsArray().Single(x => (string)x!["metric"]! == "ReopenRate")!;
        Assert.Equal((0.0, true, false), ((double)reopen["value"]!, (bool)reopen["met"]!, (bool)reopen["higherIsBetter"]!));
        var experience = await admin.SendOkAsync(HttpMethod.Get, "/api/v1/reports/experience");
        Assert.Equal((1, 1), ((int)experience["met"]!, (int)experience["missed"]!));
        Assert.Equal(1, (int)experience["surveys"]!.AsArray().Single()!["responses"]!);

        await using var audit = TestData.AppContext(database, tenant);
        foreach (var action in new[] { "surveys.created", "surveys.started", "surveys.invited", "surveys.answered", "surveys.results.viewed", "xla.created" })
        {
            Assert.True(await audit.AuditEvents.AnyAsync(e => e.Action == action, Ct), action);
        }
    }

    [Fact]
    public async Task An_anonymous_audience_survey_never_links_the_answer_to_the_person()
    {
        var tenant = await database.CreateTenantAsync("p3anon");
        using var admin = await _factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var person = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
        using var requester = _factory.ForTenant(tenant).As(person);
        var formId = await SurveyFormAsync(admin, "pulse");

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, "/api/v1/surveys",
            new { name = new { en = "Pulse" }, formId, trigger = "Audience", active = true })).StatusCode);
        var survey = await admin.SendOkAsync(HttpMethod.Post, "/api/v1/surveys", new
        {
            name = new { en = "Quarterly pulse", ar = "النبض الفصلي" }, formId, trigger = "Audience", anonymous = true,
            audience = new { roleKeys = new[] { BuiltInRoles.Requester } }, frequency = "Months", interval = 3, scoreField = "score",
        }, HttpStatusCode.Created);
        await admin.SendOkAsync(HttpMethod.Patch, $"/api/v1/surveys/{survey.Id()}", new { active = true });

        var run = await Jobs.RunTenantAsync(tenant.Id, tenant.Slug, DateTimeOffset.UtcNow.AddMinutes(1), Ct);
        Assert.True(run!.Invited >= 1);
        var invitation = Guid.Parse((string)(await requester.ArrayAsync("/api/v1/me/surveys")).Single()!["invitationId"]!);
        Assert.True((bool)(await requester.SendOkAsync(HttpMethod.Get, $"/api/v1/me/surveys/{invitation}"))["anonymous"]!);
        await requester.SendOkAsync(HttpMethod.Post, $"/api/v1/me/surveys/{invitation}", new { answers = new { score = 9 } });

        await using var db = TestData.AppContext(database, tenant);
        var response = await db.SurveyResponses.AsNoTracking().SingleAsync(Ct);
        Assert.Null(response.UserId);
        Assert.Null(response.InvitationId);
        Assert.Null(response.TicketId);
        Assert.Equal(TimeSpan.Zero, response.SubmittedAt.TimeOfDay);
        // The next occurrence is planned three months on; the invitation itself is marked answered.
        var saved = await db.Surveys.AsNoTracking().SingleAsync(Ct);
        Assert.True(saved.NextRunAt > DateTimeOffset.UtcNow.AddDays(80));
        Assert.NotNull((await db.SurveyInvitations.AsNoTracking().SingleAsync(i => i.UserId == person.Id, Ct)).AnsweredAt);
    }

    [Fact]
    public void Sampling_is_fixed_per_ticket_and_survey()
    {
        var survey = new Data.Improvement.Survey { SamplePercent = 30 };
        var tickets = Enumerable.Range(0, 2000).Select(_ => Guid.NewGuid()).ToList();
        var chosen = tickets.Count(t => SurveySender.InSample(survey, t));
        Assert.InRange(chosen, 450, 750);
        Assert.All(tickets.Take(50), t => Assert.Equal(SurveySender.InSample(survey, t), SurveySender.InSample(survey, t)));
    }
}
