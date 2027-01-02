using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Zelvo.Api.Demo;
using Zelvo.Api.Identity;
using Zelvo.Data.Identity;
using Zelvo.Data.Tenancy;
using Zelvo.Licensing;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Tests;

/// <summary>Demo mode (task D): sample organisations, seeding, demo users and "Reset demo".</summary>
/// <remarks>The sample organisations have fixed slugs, so these tests share them and run one after another (one class).</remarks>
public sealed class DemoModeTests(DatabaseFixture database) : IAsyncDisposable
{
    private static readonly Uri DemoUri = new("/api/v1/demo", UriKind.Relative);
    private static readonly Uri ResetUri = new("/api/v1/demo/reset", UriKind.Relative);

    private readonly ApiFactory _demo = ApiFactory.ForDatabase(database).WithMasterKey().WithSetting(InstallationProfile.ConfigurationKey, InstallationProfile.Demo);
    private readonly ApiFactory _standard = ApiFactory.ForDatabase(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _demo.DisposeAsync();
        await _standard.DisposeAsync();
    }

    [Fact]
    public async Task Installations_that_are_not_demos_have_no_demo_features()
    {
        var gov = await SeededAsync(DemoCatalog.Government);
        using var anonymous = _standard.ForTenant(gov);
        using var admin = _standard.ForTenant(gov).As(await AdminOfAsync(gov));

        var info = await anonymous.GetAsync(DemoUri, Ct);
        var reset = await admin.PostAsync(ResetUri, null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, info.StatusCode);
        Assert.Equal("not-demo", (await info.Content.ReadFromJsonAsync<ProblemBody>(Ct))!.Code);
        Assert.Equal(HttpStatusCode.NotFound, reset.StatusCode);
    }

    [Fact]
    public async Task Tenants_that_are_not_sample_organisations_have_no_demo_features_even_in_a_demo()
    {
        var other = await database.CreateTenantAsync();
        using var anonymous = _demo.ForTenant(other);

        var info = await anonymous.GetAsync(DemoUri, Ct);

        Assert.Equal(HttpStatusCode.NotFound, info.StatusCode);
    }

    [Fact]
    public async Task Seeding_gives_each_sample_organisation_its_name_defaults_and_one_demo_user_per_persona()
    {
        var gov = await SeededAsync(DemoCatalog.Government);
        var company = await SeededAsync(DemoCatalog.Company);
        using var visitor = _demo.ForTenant(gov);

        var demo = await visitor.GetFromJsonAsync<DemoBody>(DemoUri, Ct);

        Assert.Equal("demo-municipality", demo!.Organisation);
        Assert.Equal(["demo-municipality", "demo-company", "demo-msp"], demo.Organisations.Select(o => o.Slug));
        Assert.Equal(["Government", "Company", "ServiceProvider"], demo.Organisations.Select(o => o.Kind));
        Assert.Equal("دائرة الخدمات البلدية", demo.Organisations[0].Name.Ar);
        Assert.Equal(DemoCatalog.Personas.Select(p => p.Persona), demo.Users.Select(u => u.Persona));
        Assert.Equal("agent@municipality.example", demo.Users.Single(u => u.Persona == "agent").Username);
        Assert.Equal("موظف الدعم", demo.Users.Single(u => u.Persona == "agent").RoleName.Ar);
        Assert.NotNull(demo.LastResetAt);

        foreach (var (tenant, organisation) in new[] { (gov, DemoCatalog.Government), (company, DemoCatalog.Company) })
        {
            await using var db = TestData.AppContext(database, tenant);
            // Task C6: the anonymous account of anonymous submissions is not a person.
            var users = await db.Users.Include(u => u.Roles).ThenInclude(r => r.Role).Where(u => !u.Subject.StartsWith("system:")).ToListAsync(Ct);
            Assert.Equal(6, users.Count);
            foreach (var demoUser in organisation.Users)
            {
                var user = users.Single(u => u.Email == organisation.UsernameOf(demoUser));
                Assert.Equal(demoUser.DisplayName, user.DisplayName);
                Assert.Equal([demoUser.RoleKey], user.Roles.Select(r => r.Role!.Key));
                Assert.Equal(FakeKeycloakAdmin.IdFor($"zelvo-{tenant.Slug}", user.Email!), user.Subject);
            }

            Assert.Equal(organisation.Name.En, (await db.Tenants.SingleAsync(Ct)).Name.En);
            var language = await db.TenantSettings.SingleAsync(s => s.Key == "localization.defaultLanguage", Ct);
            Assert.Contains(organisation.DefaultLanguage, language.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Sample_organisations_get_groups_rules_and_classified_incidents()
    {
        foreach (var organisation in new[] { DemoCatalog.Government, DemoCatalog.Company })
        {
            var tenant = await SeededAsync(organisation);
            await using var db = TestData.AppContext(database, tenant);
            Assert.Equal(3, await db.SupportGroups.CountAsync(Ct));
            Assert.Equal(3, await db.AssignmentRules.CountAsync(Ct));
            Assert.True(await db.Categories.AnyAsync(c => c.Depth == 2, Ct));
            Assert.True(await db.Locations.AnyAsync(c => c.Depth == 3, Ct));
            Assert.All(await db.Tickets.Where(t => t.Type == Data.Tickets.TicketType.Incident || t.Type == Data.Tickets.TicketType.ServiceRequest).ToListAsync(Ct),
                t => Assert.True(t.CategoryId is not null && t.LocationId is not null && t.GroupId is not null));
            var agent = await db.Users.Include(u => u.Skills).SingleAsync(u => u.Email == organisation.UsernameOf(organisation.User("agent")!), Ct);
            Assert.Equal(["en", "ar"], agent.Languages);
            Assert.Equal(2, agent.Skills.Count);
        }
    }

    [Fact]
    public async Task Sample_organisations_get_calendars_sla_policies_and_clocks()
    {
        foreach (var organisation in new[] { DemoCatalog.Government, DemoCatalog.Company })
        {
            var tenant = await SeededAsync(organisation);
            await using var db = TestData.AppContext(database, tenant);
            var calendars = await db.BusinessCalendars.Include(c => c.Holidays).ToListAsync(Ct);
            Assert.Equal(2, calendars.Count);
            Assert.Contains(calendars, c => c.IsDefault && c.Holidays.Any(h => h.StartDate == new DateOnly(2026, 12, 2)));
            // Task K2: the facilities record type has a policy of its own.
            Assert.Equal(3, await db.SlaPolicies.CountAsync(Ct));
            Assert.Equal(1, await db.SlaPolicies.CountAsync(p => p.CustomRecordTypeId != null, Ct));
            Assert.Single(await db.CustomerGroupMembers.ToListAsync(Ct));
            Assert.True(await db.SupportGroups.AnyAsync(g => g.CalendarId != null, Ct));
            // Task C6: the closed sample complaints, inquiries and suggestions of past months have no clocks.
            // Task H3: changes run to their planned window and have no SLA clocks.
            Assert.Equal(await db.Tickets.CountAsync(t => t.Type != Data.Tickets.TicketType.Change && (t.Voice == null || t.State != Data.Tickets.TicketState.Closed), Ct) * 2,
                await db.TicketSlas.CountAsync(Ct));
            // Task B5: in the API, saving the sample incidents queued their notifications once.
            Assert.Equal(await db.Tickets.CountAsync(t => t.Type == Data.Tickets.TicketType.Incident, Ct),
                await db.Notifications.CountAsync(n => n.EventType == Zelvo.Notifications.NotificationEvents.IncidentReceived, Ct));
            Assert.True(await db.TicketSlas.AnyAsync(c => c.TargetMinutes != null && c.State == Data.Sla.SlaClockState.Running, Ct));
            // Task B4: canned responses at every scope, shared and personal views, and conversations with a mention.
            Assert.Equal(3, await db.CannedResponses.Select(r => r.Scope).Distinct().CountAsync(Ct));
            Assert.Equal(2, await db.SavedViews.CountAsync(Ct));
            Assert.True(await db.TicketComments.AnyAsync(c => c.Visibility == Data.Tickets.CommentVisibility.Internal, Ct));
            Assert.True(await db.TicketCommentMentions.AnyAsync(Ct));
        }
    }

    [Fact]
    public async Task Every_seeder_runs_with_the_services_of_the_migrate_command()
    {
        // migrate seeds demo installations without the web host's services (task B3 needed one more).
        var tenant = await database.CreateTenantAsync("seedmig");
        await database.EnsureIdentityAsync(tenant);
        var configuration = _demo.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        var identity = _demo.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<IdentityOptions>>().Value;
        await using var services = Commands.MigrateCommand.DemoServices(configuration, database.AppConnectionString, identity, _demo.Keycloak);

        var ran = await services.GetRequiredService<DemoSeeding>().SeedPendingAsync(DemoCatalog.Government, tenant, Ct);

        Assert.Contains("b3-sla", ran);
        Assert.Contains("b5-notifications", ran);
        Assert.Contains("b4-workspace", ran);
        Assert.Contains("c1-forms", ran);
        Assert.Contains("h2-problem-detection", ran);
        Assert.Contains("n1-events", ran);
        Assert.Contains("n2-maintenance", ran);
        Assert.Contains("n3-status-page", ran);
        Assert.Contains("p2-improvement", ran);
        Assert.Contains("p3-surveys", ran);
        Assert.Contains("v1-virtual-agent", ran);
        Assert.Contains("v2-virtual-agent-actions", ran);
        Assert.Contains("p1-reviews", ran);
        await using var db = TestData.AppContext(database, tenant);

        // Task Q2: the evidence of the sample records: figures and samples in every section, every word of it in the report texts.
        Assert.Contains("q2-evidence", ran);
        Assert.Equal(Data.Reports.ReportFrequency.Quarterly, (await db.ReportSchedules.AsNoTracking().SingleAsync(s => s.Report == nameof(ReportKind.Evidence), Ct)).Frequency);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await using (var reading = TestData.AppContext(database, tenant))
        {
            var scope = ReportAccess.EvidenceScope(PermissionCatalog.All.ToHashSet(StringComparer.Ordinal))! with { VerifyAudit = true };
            var evidence = await new ReportBuilder(reading).EvidenceAsync(new ReportFilter(today.AddDays(-180), today.AddDays(1), [], [], []), scope, DateTimeOffset.UtcNow, Ct);
            Assert.True(evidence.Audit?.Valid);
            // Seeding changes settings as the system, which is not evidence of an administrator's change.
            Assert.All(evidence.Sections.Where(s => s.Key != "administration"), s => Assert.True(s.Figures.Any(f => f.Value > 0), s.Key));
            Assert.All(evidence.Sections.Where(s => s.Key is not ("administration" or "audit")), s => Assert.True(s.Samples?.Count > 0, s.Key));
            var samples = evidence.Sections.SelectMany(s => s.Samples ?? []).ToList();
            Assert.All(samples, s => Assert.True(ReportTexts.Has("evidence.kinds." + s.Kind) && (s.State is null || ReportTexts.Has("evidence.states." + s.State)), $"{s.Kind} {s.State}"));
            Assert.All(samples.SelectMany(s => s.Approvals), a => Assert.True(ReportTexts.Has("evidence.actions." + a.Action), a.Action));
            Assert.All(new[] { "catalogue", "changes", "reviews", "knowledge" }, key => Assert.Contains(evidence.Sections.Single(s => s.Key == key).Samples!, s => s.Approvals.Count > 0));
        }

        // Task R2: a disk alert cleared without an incident, and a restart that waits for two people.
        Assert.Contains("r2-automatic-runbooks", ran);
        var disk = await db.AlertGroups.AsNoTracking().SingleAsync(g => g.Outcome == Zelvo.Data.Events.AlertGroupOutcome.Runbook, Ct);
        Assert.Equal((Zelvo.Data.Events.AlertGroupState.Cleared, (Guid?)null), (disk.State, disk.TicketId));
        var waiting = await db.RunbookRuns.AsNoTracking().SingleAsync(r => r.Status == Zelvo.Data.Runbooks.RunbookRunStatus.WaitingApproval, Ct);
        Assert.NotNull(waiting.PreviewRunId);
        Assert.Equal(2, await db.McpActions.CountAsync(a => a.RunbookRunId == waiting.Id, Ct));
        Assert.False(await db.RunbookSignals.AnyAsync(Ct));

        // Task R1: two approved runbooks that still fit the scripts and connectors they pin, each with its dry run, and one run on the alert's incident.
        Assert.Contains("r1-runbooks", ran);
        foreach (var version in await db.RunbookVersions.AsNoTracking().ToListAsync(Ct))
        {
            var steps = Runbooks.RunbookDocuments.ReadSteps(version.Steps);
            Assert.Empty(Runbooks.RunbookDocuments.Check(Runbooks.RunbookDocuments.ReadInputs(version.Inputs), steps));
            Assert.Empty((await Runbooks.RunbookParts.LoadAsync(db, steps, Ct)).Check(steps));
            Assert.Equal(Runbooks.RunbookDocuments.Hash(version), version.ContentHash);
            Assert.True(await db.RunbookRuns.AnyAsync(r => r.VersionId == version.Id && r.DryRun && r.Status == Data.Runbooks.RunbookRunStatus.Succeeded, Ct));
        }

        Assert.Equal(2, await db.Runbooks.CountAsync(Ct));
        Assert.True(await db.RunbookRuns.AnyAsync(r => !r.DryRun && r.TicketId != null && r.ConfigurationItemId != null, Ct));

        // Task P1: last month's outage with an approved review, an open task from it and an action still proposed.
        var review = await db.IncidentReviews.SingleAsync(Ct);
        Assert.Equal(Data.Reviews.ReviewStatus.Approved, review.Status);
        Assert.StartsWith("PIR-", review.Number, StringComparison.Ordinal);
        Assert.True(await db.RequestTasks.AnyAsync(t => t.ReviewId == review.Id && t.State == Data.Catalog.RequestTaskState.Open, Ct));
        Assert.True(await db.ReviewActions.AnyAsync(a => a.ReviewId == review.Id && a.State == Data.Reviews.ReviewActionState.Proposed, Ct));
        Assert.True(await db.TicketSlas.AnyAsync(Ct));

        // Task N1: the database server's Prometheus alert and the email alert of the database on it share one group and incident; the warning is ignored.
        var groups = await db.AlertGroups.AsNoTracking().Where(g => g.Title.StartsWith("Disk I/O") || g.Title.StartsWith("Memory")).ToListAsync(Ct);
        var correlated = groups.Single(g => g.Outcome == Data.Events.AlertGroupOutcome.Incident);
        Assert.Equal(2, await db.MonitoringAlerts.CountAsync(a => a.GroupId == correlated.Id && a.TicketId == correlated.TicketId, Ct));
        Assert.Contains(groups, g => g.Outcome == Data.Events.AlertGroupOutcome.Ignored);
        // Task N2: the web server's alert during its scheduled change is kept as suppressed, and a manual window is planned.
        var suppressedAlert = await db.MonitoringAlerts.SingleAsync(a => a.Key == "demo-maintenance-down", Ct);
        Assert.Equal(Data.Connectors.AlertState.Suppressed, suppressedAlert.State);
        Assert.NotNull(suppressedAlert.SuppressedByChangeId);
        Assert.True(await db.MaintenanceWindows.AnyAsync(Ct));
        // Task N3: the status page with the H1 outage resolved, a planned maintenance and a suggestion from the open major incident.
        Assert.True(await db.StatusIncidents.AnyAsync(i => i.State == Data.StatusPage.StatusIncidentState.Resolved && i.TicketId != null, Ct));
        Assert.True(await db.StatusIncidents.AnyAsync(i => i.State == Data.StatusPage.StatusIncidentState.Scheduled, Ct));
        Assert.True(await db.StatusComponents.AnyAsync(c => c.SuggestedStatus == Data.StatusPage.ComponentStatus.MajorOutage, Ct));

        // Task V1: a WhatsApp status check and a portal chat handed over to the queue with its summary.
        Assert.True(await db.ChatSessions.AnyAsync(c => c.Channel == Data.Channels.ConversationChannel.WhatsApp, Ct));
        var queued = await db.ChatSessions.SingleAsync(c => c.State == Data.Channels.ChatState.Waiting, Ct);
        Assert.True(await db.ChatMessages.AnyAsync(m => m.SessionId == queued.Id && m.Event == "summary", Ct));
        Assert.True(await db.MessagingChannels.AnyAsync(c => c.Kind == Data.Channels.MessagingKind.WhatsApp && c.VirtualAgent, Ct));
        // Task V2: the password reset action and the laptop request made by conversation.
        Assert.True(await db.VirtualAgentActions.AnyAsync(a => a.Key == "password_reset" && a.Sensitive, Ct));
        Assert.True(await db.Tickets.AnyAsync(t => t.Type == Data.Tickets.TicketType.ServiceRequest && t.Channel == Data.Tickets.TicketChannel.Chat, Ct));

        // Task P3: a resolution survey with months of answers and two experience targets.
        Assert.True(await db.SurveyResponses.AnyAsync(Ct));
        Assert.Equal(2, await db.ExperienceTargets.CountAsync(Ct));
        Assert.True(await db.Forms.AnyAsync(f => f.Kind == Data.Forms.FormKind.Survey && f.State == Data.Forms.FormState.Published, Ct));

        // Task P2: two themes, and an item a successful change delivered with its suggestions implemented.
        Assert.Equal(2, await db.VoiceThemes.CountAsync(t => t.Status == Data.Improvement.VoiceThemeStatus.Open, Ct));
        var done = await db.ImprovementItems.SingleAsync(i => i.Status == Data.Improvement.ImprovementStatus.Done, Ct);
        Assert.Equal("CSI-000001", done.Number);
        Assert.True(await db.ImprovementItemTickets.AnyAsync(l => l.ItemId == done.Id && db.Tickets.Any(t => t.Id == l.TicketId && t.Type == Data.Tickets.TicketType.Change), Ct));
        Assert.True(await db.CustomerVoiceRecords.AnyAsync(v => v.Review == Data.Voice.SuggestionReview.Implemented
            && db.ImprovementItemTickets.Any(l => l.ItemId == done.Id && l.TicketId == v.TicketId), Ct));

        // Task H2: a group of similar incidents and the trend Zelvo's own detection finds in their category.
        var suggestions = await db.ProblemSuggestions.Where(s => s.Status == Data.Problems.ProblemSuggestionStatus.Open).ToListAsync(Ct);
        Assert.Contains(suggestions, s => s.Kind == Data.Problems.ProblemSuggestionKind.SimilarIncidents && s.IncidentCount == 6);
        Assert.Contains(suggestions, s => s.Kind == Data.Problems.ProblemSuggestionKind.Trend && s.Dimension == Data.Problems.ProblemTrendDimension.Category && s.IncidentCount >= 10);
        // Task B5: migrate has no notification interceptor; the seeder queues one "received" per sample incident
        // (service requests of C2 get their notifications with C3 and C4; F2's history has no creator and no notifications).
        Assert.Equal(await db.Tickets.CountAsync(t => t.Type == Data.Tickets.TicketType.Incident && t.CreatedById != null, Ct),
            await db.Notifications.CountAsync(n => n.EventType == Zelvo.Notifications.NotificationEvents.IncidentReceived, Ct));

        // Task C1: published forms with a field set, bound to the default and to Laptops, and profile fields
        // (task C2 adds the laptop request form of the catalog; task K3 the HR app's leave request form; task P3 a survey form).
        Assert.Equal(4, await db.Forms.CountAsync(f => f.State == Data.Forms.FormState.Published && f.Kind == Data.Forms.FormKind.Ticket, Ct));
        Assert.Equal(3, await db.FormBindings.CountAsync(Ct));

        // Task K3: the HR app with its data list, record type, role and rule, installed like an approved package.
        var hr = await db.Apps.SingleAsync(a => a.Key == "hr", Ct);
        Assert.True(hr.Active);
        Assert.Equal(5, await db.DataListItems.CountAsync(Ct));
        Assert.True(await db.RecordTypes.AnyAsync(t => t.Key == "leave" && t.AppId == hr.Id, Ct));
        Assert.True(await db.Roles.AnyAsync(r => r.Key == "hr-officer" && r.AppId == hr.Id, Ct));
        Assert.True(await db.FieldSets.AnyAsync(s => s.State == Data.Forms.FormState.Published, Ct));
        Assert.True(await db.Users.AnyAsync(u => u.DepartmentId != null && u.ManagerId != null && u.Phone != null, Ct));
        foreach (var form in await db.Forms.ToListAsync(Ct))
        {
            var resolved = await Zelvo.Tickets.Forms.FormResolver.PublishedAsync(db, form.Id, Ct);
            Assert.Empty(Zelvo.Tickets.Forms.FormDefinitionCheck.Check([.. resolved!.PlainFields]));
        }

        // Task C2: two catalogs, published services with every card having no problems, and service requests.
        Assert.Contains("c2-catalog", ran);
        Assert.Equal(2, await db.ServiceCatalogs.CountAsync(Ct));
        Assert.True(await db.CatalogServices.CountAsync(s => s.State == Data.Catalog.ServiceState.Active, Ct) >= 8);
        Assert.Single(await db.CatalogServices.Where(s => s.State == Data.Catalog.ServiceState.Suspended).ToListAsync(Ct));
        Assert.Single(await db.CatalogServices.Where(s => s.State == Data.Catalog.ServiceState.UnderReview).ToListAsync(Ct));
        var policy = Zelvo.Tickets.AttachmentPolicy.Default;
        foreach (var service in await db.CatalogServices.ToListAsync(Ct))
        {
            var version = await db.CatalogServiceVersions.SingleAsync(v => v.Id == (service.PublishedVersionId ?? service.WorkingVersionId), Ct);
            Assert.Empty(await Catalog.ServiceCardCheck.CheckAsync(db, service, Catalog.ServiceCards.Read(version.Content), policy, forPublishing: true, Ct));
        }

        Assert.Equal(2, await db.ServiceRequests.CountAsync(Ct));
        Assert.All(await db.Tickets.Where(t => t.Type == Data.Tickets.TicketType.ServiceRequest).ToListAsync(Ct), t => Assert.StartsWith("REQ-", t.Number, StringComparison.Ordinal));

        // Task E5: what the AI found on sample incidents, with the AI itself off.
        Assert.Contains("e5-ai", ran);
        Assert.Single(await db.AiTriageSuggestions.Where(s => s.Status == Data.Ai.TriageStatus.Pending).ToListAsync(Ct));
        Assert.True(await db.AiTicketInsights.AnyAsync(i => i.FrustratedSince != null, Ct));
        Assert.True(await db.AiDuplicateCandidates.AnyAsync(Ct));
        Assert.False(await db.AiFeatureSettings.AnyAsync(f => f.Enabled, Ct));

        // Task F1: published branding that passes the contrast checks.
        Assert.Contains("f1-branding", ran);
        var branding = Data.Branding.BrandingValue.Read((await db.TenantBrandings.SingleAsync(Ct)).Published);
        Assert.Equal("Municipality e-Services", branding.ProductName.En);
        Assert.All(branding.Checks(), c => Assert.True(c.Passed, c.Key));

        // Task F2: months of history for the dashboards, the wizard finished and a weekly report.
        Assert.Contains("f2-reporting", ran);
        Assert.True(await db.Tickets.CountAsync(t => t.CreatedById == null && t.CreatedAt < DateTimeOffset.UtcNow.AddDays(-150), Ct) > 10);
        Assert.True(await db.HappinessRatings.CountAsync(Ct) > 50);
        Assert.Single(await db.ReportSchedules.Include(s => s.Recipients).Where(s => s.Recipients.Count == 1 && s.Report != nameof(ReportKind.Evidence)).ToListAsync(Ct));
        Assert.Contains(await db.TenantSettings.Select(s => s.Key).ToListAsync(Ct), k => k == "setup.progress");
    }

    [Fact]
    public async Task Seeders_run_once_per_tenant()
    {
        var gov = await SeededAsync(DemoCatalog.Government);

        var again = await _demo.Services.GetRequiredService<DemoSeeding>().SeedPendingAsync(DemoCatalog.Government, gov, Ct);

        Assert.Empty(again);
    }

    [Fact]
    public async Task Reset_restores_the_sample_state_of_every_organisation_and_keeps_the_audit_log()
    {
        var gov = await SeededAsync(DemoCatalog.Government);
        var company = await SeededAsync(DemoCatalog.Company);
        await SeededAsync(DemoCatalog.ServiceProvider);
        var admin = await DemoUserAsync(gov, "admin");
        using var client = _demo.ForTenant(gov).As(admin);

        // A demo meeting: settings changed, a visitor's account, a demo user given another role.
        (await client.PutAsJsonAsync(SettingsApiTests.LocalizationUri, new { defaultLanguage = "en", defaultCalendar = "Hijri", defaultDigits = "ArabicIndic" }, Ct))
            .EnsureSuccessStatusCode();
        var visitor = await database.CreateUserAsync(company, BuiltInRoles.Requester);
        var agentOfCompany = await DemoUserAsync(company, "agent");
        await IdentityProvisioning.EnsureUserAsync(database.OwnerConnectionString, company, agentOfCompany.Subject, agentOfCompany.Email,
            "Renamed", [BuiltInRoles.TenantAdmin], Ct);
        // Task J2: opening Account → Notifications makes the tenant's web push key, encrypted with a
        // new tenant data key, which the database never lets anyone delete.
        (await client.GetAsync(new Uri("/api/v1/me/push", UriKind.Relative), Ct)).EnsureSuccessStatusCode();
        var auditBefore = await AuditCountAsync(gov);

        // The reset runs as a background job: the request only starts it.
        var response = await client.PostAsync(ResetUri, null, Ct);
        var started = await response.Content.ReadFromJsonAsync<ResetStatusBody>(Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("/api/v1/demo/reset", response.Headers.Location?.OriginalString);
        Assert.Equal("Running", started!.State);
        Assert.True(started.Total > 2 * 30, $"Steps: {started.Total}");

        // While it runs, the sample organisations wait (so nobody's first request makes them a new
        // account), except the panel's own status, which a visitor may read as well.
        var meDuring = await client.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, meDuring.StatusCode);
        Assert.Equal("demo-reset-running", (await meDuring.Content.ReadFromJsonAsync<ProblemBody>(Ct))!.Code);
        var again = await client.PostAsync(ResetUri, null, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, again.StatusCode);
        using var visitorDuring = _demo.ForTenant(company);
        var during = await visitorDuring.GetFromJsonAsync<ResetStatusBody>(ResetUri, Ct);
        Assert.Equal(started.Id, during!.Id);

        var body = await FollowResetAsync(client, started.Id);
        Assert.Equal("Succeeded", body.State);
        Assert.Equal(body.Total, body.Done);
        Assert.Equal(100, body.Percent);
        Assert.Equal(["demo-municipality", "demo-company", "demo-msp"], body.Organisations);

        await using (var db = TestData.AppContext(database, gov))
        {
            var settings = await db.TenantSettings.Where(s => s.Key.StartsWith("localization.")).ToDictionaryAsync(s => s.Key, s => s.Value, Ct);
            Assert.Contains("ar", settings["localization.defaultLanguage"], StringComparison.Ordinal);
            Assert.Contains("Gregorian", settings["localization.defaultCalendar"], StringComparison.Ordinal);
            Assert.Equal(6, await db.Users.CountAsync(u => !u.Subject.StartsWith("system:"), Ct));
            var actions = await db.AuditEvents.Select(e => e.Action).ToListAsync(Ct);
            Assert.True(actions.Count > auditBefore, "The audit log keeps its earlier entries and records the reset.");
            Assert.Contains("demo.reset", actions);
            Assert.Contains("demo.reset-requested", actions);

            // The administrator who asked is told it finished, on their recreated record.
            var adminNow = await db.Users.SingleAsync(u => u.Subject == admin.Subject, Ct);
            Assert.True(await db.Notifications.AnyAsync(n => n.RecipientId == adminNow.Id && n.EventType == "demo.reset-finished", Ct));
        }

        await using (var db = TestData.AppContext(database, company))
        {
            var users = await db.Users.Include(u => u.Roles).ThenInclude(r => r.Role).ToListAsync(Ct);
            Assert.DoesNotContain(users, u => u.Subject == visitor.Subject);
            var agent = users.Single(u => u.Subject == agentOfCompany.Subject);
            Assert.Equal(DemoCatalog.Company.User("agent")!.DisplayName, agent.DisplayName);
            Assert.Equal([BuiltInRoles.Agent], agent.Roles.Select(r => r.Role!.Key));
        }

        Assert.Contains(_demo.Keycloak.DeleteCalls, c => c.Realm == "zelvo-demo-company" && c.Keep.Contains("agent@gulfhorizon.example"));

        // The admin who pressed the button is still signed in: same Keycloak account, new Zelvo record.
        var me = await client.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var chain = await client.GetFromJsonAsync<VerificationBody>(new Uri("/api/v1/audit/verification", UriKind.Relative), Ct);
        Assert.True(chain!.Valid);
    }

    [Theory]
    [InlineData("agent", true)]
    [InlineData("requester", true)]
    [InlineData("admin", false)]
    public async Task Only_demo_administrators_with_a_second_factor_may_reset(string persona, bool mfa)
    {
        var gov = await SeededAsync(DemoCatalog.Government);
        using var client = _demo.ForTenant(gov).As(await DemoUserAsync(gov, persona), mfa);

        var response = await client.PostAsync(ResetUri, null, Ct);

        Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized, $"{persona}: {response.StatusCode}");
    }

    [Fact]
    public async Task Reset_covers_every_tenant_owned_table_except_the_audit_log_and_the_data_keys()
    {
        await using var db = TestData.AppContext(database, null);
        var tables = DemoReset.TablesToEmpty(db.Model);

        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.columns WHERE table_schema = 'public' AND column_name = 'tenant_id'", connection);
        var withTenant = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                withTenant.Add(reader.GetString(0));
            }
        }

        Assert.DoesNotContain("audit_events", tables);
        Assert.DoesNotContain("tenant_data_keys", tables);
        Assert.Equal(withTenant.Where(t => t is not "audit_events" and not "tenant_data_keys").Order(StringComparer.Ordinal), tables.Order(StringComparer.Ordinal));
        // Children before parents: role grants go before roles, user roles before users.
        Assert.True(tables.ToList().IndexOf("user_roles") < tables.ToList().IndexOf("users"));
        Assert.True(tables.ToList().IndexOf("user_roles") < tables.ToList().IndexOf("roles"));
    }

    [Fact]
    public async Task Sample_organisations_get_changes_templates_and_blackouts()
    {
        foreach (var organisation in new[] { DemoCatalog.Government, DemoCatalog.Company })
        {
            var tenant = await SeededAsync(organisation);
            await using var db = TestData.AppContext(database, tenant);
            // Task H3: the catalog of standard changes, blackouts and changes at each stage.
            Assert.Equal(2, await db.ChangeTemplates.CountAsync(Ct));
            Assert.Equal(2, await db.ChangeBlackouts.CountAsync(Ct));
            var changes = await db.Changes.ToListAsync(Ct);
            Assert.Contains(changes, c => c.Phase == Data.Changes.ChangePhase.Scheduled && c.RiskLevel == Data.Changes.ChangeRiskLevel.Medium);
            Assert.Contains(changes, c => c.Phase == Data.Changes.ChangePhase.Planning && c.RiskLevel == Data.Changes.ChangeRiskLevel.High);
            Assert.Contains(changes, c => c.Outcome == Data.Changes.ChangeOutcome.BackedOut);
            Assert.True(await db.ChangeLinks.AnyAsync(l => l.Kind == Data.Changes.ChangeLinkKind.Fixes, Ct));
            Assert.True(await db.RequestTasks.AnyAsync(t => db.Tickets.Any(k => k.Id == t.TicketId && k.Type == Data.Tickets.TicketType.Change), Ct));
        }
    }

    [Fact]
    public async Task The_sample_service_provider_shows_two_clients_that_do_not_see_each_other()
    {
        var tenant = await SeededAsync(DemoCatalog.ServiceProvider);
        using var clinic = _demo.ForTenant(tenant).As(await DemoUserAsync(tenant, "clinic-admin"));
        using var logistics = _demo.ForTenant(tenant).As(await DemoUserAsync(tenant, "logistics-admin"));
        using var admin = _demo.ForTenant(tenant).As(await AdminOfAsync(tenant));

        var demo = await admin.GetFromJsonAsync<DemoBody>(DemoUri, Ct);
        Assert.Equal(8, demo!.Users.Count);
        Assert.Equal("khalid", (await clinic.SendOkAsync(HttpMethod.Get, "/api/v1/users"))["items"]!.AsArray().Select(u => (string)u!["displayName"]!).Single(n => n.StartsWith('K')).Split(' ')[0].ToLowerInvariant());
        async Task<int> CreatedAsync(HttpClient http) => (int)(await http.SendOkAsync(HttpMethod.Get, "/api/v1/reports/overview"))["created"]!;
        var (ofClinic, ofLogistics, all) = (await CreatedAsync(clinic), await CreatedAsync(logistics), await CreatedAsync(admin));
        Assert.True(ofClinic > 5 && ofLogistics > 5);
        Assert.Equal(all, ofClinic + ofLogistics);
        Assert.Equal("Palm Clinic IT", (string)(await clinic.SendOkAsync(HttpMethod.Get, "/api/v1/branding"))["productName"]!["en"]!);
        // The provider's article is offered to both.
        await using var db = TestData.AppContext(database, tenant);
        var article = await db.KbArticles.Select(a => a.Id).SingleAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, (await clinic.SendAsync(HttpMethod.Get, $"/api/v1/knowledge/published/{article}")).StatusCode);
    }

    private async Task<Tenant> SeededAsync(DemoOrganisation organisation)
    {
        var (tenant, _) = await TenantProvisioning.EnsureTenantAsync(database.OwnerConnectionString, organisation.Slug, organisation.Name, Ct);
        await database.EnsureIdentityAsync(tenant);
        await _demo.Services.GetRequiredService<DemoSeeding>().SeedPendingAsync(organisation, tenant, Ct);
        return tenant;
    }

    private async Task<TestUser> DemoUserAsync(Tenant tenant, string persona)
    {
        var organisation = DemoCatalog.Find(tenant.Slug)!;
        var username = organisation.UsernameOf(organisation.User(persona)!);
        await using var db = TestData.AppContext(database, tenant);
        var user = await db.Users.SingleAsync(u => u.Email == username, Ct);
        return new TestUser(tenant, user.Subject, user.Id, username);
    }

    private Task<TestUser> AdminOfAsync(Tenant tenant) => DemoUserAsync(tenant, "admin");

    private async Task<int> AuditCountAsync(Tenant tenant)
    {
        await using var db = TestData.AppContext(database, tenant);
        return await db.AuditEvents.CountAsync(Ct);
    }

    private sealed record LocalizedBody(string? En, string? Ar);

    private sealed record OrganisationBody(string Slug, string Kind, LocalizedBody Name);

    private sealed record UserBody(string Persona, string RoleKey, LocalizedBody RoleName, string DisplayName, string Username);

    private sealed record DemoBody(string Organisation, List<OrganisationBody> Organisations, List<UserBody> Users, DateTimeOffset? LastResetAt);

    private sealed record ResetStatusBody(string State, Guid? Id, string? Organisation, string? Stage, int Done, int Total, int Percent, List<string> Organisations);

    /// <summary>Follows the reset as the demo panel does, until it is no longer running.</summary>
    private static async Task<ResetStatusBody> FollowResetAsync(HttpClient client, Guid? id)
    {
        // Generous: CI runners are slower than developer machines, and a reset reseeds both organisations.
        var deadline = DateTimeOffset.UtcNow.AddMinutes(10);
        var lastDone = -1;
        while (true)
        {
            var status = (await client.GetFromJsonAsync<ResetStatusBody>(ResetUri, Ct))!;
            Assert.Equal(id, status.Id);
            Assert.True(status.Done >= lastDone, "Progress never goes back.");
            lastDone = status.Done;
            if (status.State != "Running")
            {
                return status;
            }

            Assert.True(DateTimeOffset.UtcNow < deadline, $"The reset is still running at step {status.Done} of {status.Total} ({status.Organisation}, {status.Stage}).");
            await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        }
    }

    private sealed record VerificationBody(bool Valid);
}
