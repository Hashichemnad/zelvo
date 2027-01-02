using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Zelvo.Data.Catalog;
using Zelvo.Data.Changes;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Events;
using Zelvo.Data.Identity;
using Zelvo.Data.Improvement;
using Zelvo.Data.Knowledge;
using Zelvo.Data.Problems;
using Zelvo.Data.Reviews;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Notifications;
using Zelvo.Tickets.Exports;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Tests;

/// <summary>The ISO/IEC 20000-1 evidence report and its packs (module 32, task Q2) against PostgreSQL.</summary>
public sealed class EvidenceReportTests(DatabaseFixture database) : IAsyncDisposable
{
    private readonly CapturingEmailSender _email = new();
    private ApiFactory? _factory;

    private ApiFactory Factory => _factory ??= ApiFactory.ForDatabase(database).WithEmailSender(_email);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory?.DisposeAsync() ?? ValueTask.CompletedTask;

    // A period around now, whichever time zone the tenant has.
    private static string Period { get; } = string.Create(CultureInfo.InvariantCulture, $"from={DateTime.UtcNow.AddDays(-20):yyyy-MM-dd}&to={DateTime.UtcNow.AddDays(2):yyyy-MM-dd}");

    private static JsonObject Section(JsonNode report, string key) => report["sections"]!.AsArray().Single(s => (string?)s!["key"] == key)!.AsObject();

    private static double? Figure(JsonNode report, string section, string key) =>
        (double?)Section(report, section)["figures"]!.AsArray().Single(f => (string?)f!["key"] == key)!["value"];

    private static JsonArray Samples(JsonNode report, string section) => Section(report, section)["samples"]!.AsArray();

    private async Task<(Tenant Tenant, TestUser Auditor, HttpClient Admin, HttpClient Lead, Guid Major)> WorldAsync(string slug)
    {
        var tenant = await database.CreateTenantAsync(slug);
        var auditor = await database.CreateUserAsync(tenant, BuiltInRoles.Auditor);
        var admin = await Factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var lead = await Factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TeamLead);
        var major = IncidentApi.IdOf(await lead.CreateAsync(new { title = "=HYPERLINK(\"x\") power failure", impact = 1, urgency = 1 }));
        await lead.SendOkAsync(HttpMethod.Put, $"/api/v1/incidents/{major}/major", new { isMajor = true });
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/incidents/{major}/updates", new { en = "Power is back.", ar = "عاد التيار.", audience = "Requesters" }, HttpStatusCode.Created);
        for (var i = 0; i < 12; i++)
        {
            await lead.CreateAsync(new { title = $"Printer {i}" });
        }

        var article = (string)(await lead.SendOkAsync(HttpMethod.Post, "/api/v1/knowledge/articles",
            new { title = new { en = "Reset the printer", ar = "إعادة ضبط الطابعة" }, body = new { en = "Turn it off and on.", ar = "أطفئها ثم شغلها." }, visibility = "Internal" }, HttpStatusCode.Created))["article"]!["id"]!;
        await lead.SendOkAsync(HttpMethod.Post, $"/api/v1/knowledge/articles/{article}/submit");
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/knowledge/articles/{article}/approve", new { comment = "Clear and short" });
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/settings/reports", new { slaTargetPercent = 90 });
        return (tenant, auditor, admin, lead, major);
    }

    [Fact]
    public async Task The_report_has_every_section_with_figures_samples_and_who_approved_them()
    {
        var (tenant, auditorUser, admin, lead, major) = await WorldAsync("q2evidence");
        using var auditor = Factory.ForTenant(tenant).As(auditorUser);

        Assert.True((bool)(await auditor.SendOkAsync(HttpMethod.Get, "/api/v1/reports/scope"))["canReadEvidence"]!);
        var report = await auditor.SendOkAsync(HttpMethod.Get, $"/api/v1/reports/evidence?{Period}");

        Assert.Equal(
            ["catalogue", "configuration", "serviceLevel", "customerVoice", "incidents", "requests", "problems", "changes", "events", "reviews", "improvement", "knowledge", "administration", "roles", "audit"],
            report["sections"]!.AsArray().Select(s => (string)s!["key"]!));
        Assert.Equal((13, 1, 1), ((int)Figure(report, "incidents", "created")!, (int)Figure(report, "incidents", "majorIncidents")!, (int)Figure(report, "incidents", "majorUpdates")!));
        // Ten samples, the major incident first with who declared it.
        var samples = Samples(report, "incidents");
        Assert.Equal(ReportBuilder.EvidenceSamples, samples.Count);
        Assert.Equal(($"incidents/{major}", "DeclaredMajor"), ((string?)samples[0]!["path"], (string?)samples[0]!["approvals"]![0]!["action"]));
        Assert.NotNull((string?)samples[0]!["approvals"]![0]!["by"]);
        // The four-eyes rule, with the reviewer's words.
        Assert.Equal((1, 1), ((int)Figure(report, "knowledge", "versionsPublished")!, (int)Figure(report, "knowledge", "approvedByAnother")!));
        var approval = Assert.Single(Assert.Single(Samples(report, "knowledge"))!["approvals"]!.AsArray())!;
        Assert.Equal(("Approved", "Clear and short"), ((string?)approval["action"], (string?)approval["note"]));
        Assert.Contains(Samples(report, "roles"), r => (string?)r!["number"] == BuiltInRoles.Auditor && (int?)r["people"] == 1);
        Assert.NotEmpty(Samples(report, "administration"));

        // Every label the report can need exists.
        foreach (var section in report["sections"]!.AsArray())
        {
            Assert.True(ReportTexts.Has($"evidence.sections.{section!["key"]}"), (string?)section["key"]);
            Assert.All(section["figures"]!.AsArray(), f => Assert.True(ReportTexts.Has($"evidence.figures.{f!["key"]}"), (string?)f!["key"]));
            Assert.All(section["samples"]!.AsArray(), f => Assert.True(ReportTexts.Has($"evidence.kinds.{f!["kind"]}"), (string?)f!["kind"]));
        }

        // The audit log: nobody verified it yet; then the page shows who did.
        Assert.Null(report["audit"]);
        Assert.True((bool)(await auditor.SendOkAsync(HttpMethod.Get, "/api/v1/audit/verification"))["valid"]!);
        var audit = (await auditor.SendOkAsync(HttpMethod.Get, $"/api/v1/reports/evidence?{Period}"))["audit"]!;
        Assert.True((bool)audit["valid"]!);
        Assert.True((long)audit["eventsChecked"]! > 0);
        Assert.NotNull((string?)audit["verifiedBy"]);

        // Without dates: the last complete quarter.
        var quarter = await auditor.SendOkAsync(HttpMethod.Get, "/api/v1/reports/evidence");
        var from = DateOnly.Parse((string)quarter["from"]!, CultureInfo.InvariantCulture);
        Assert.Equal((1, 1), (from.Day, from.Month % 3));
        Assert.Equal(from.AddMonths(3).AddDays(-1), DateOnly.Parse((string)quarter["to"]!, CultureInfo.InvariantCulture));
        Assert.Contains(await database.AuditAsync(tenant), e => e.Action == "report.viewed");

        // Reading is all an auditor may do; people without the permission see nothing.
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.SendAsync(HttpMethod.Put, $"/api/v1/incidents/{major}/major", new { isMajor = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.SendAsync(HttpMethod.Get, "/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.SendAsync(HttpMethod.Get, "/api/v1/reports/evidence")).StatusCode);
        Assert.False((bool)(await lead.SendOkAsync(HttpMethod.Get, "/api/v1/reports/scope"))["canReadEvidence"]!);

        // A role with the permission alone gets the figures without records it may not read.
        await admin.SendOkAsync(HttpMethod.Put, "/api/v1/roles/auditor/permissions", new { permissions = new[] { "evidence.read" } });
        var bare = await auditor.SendOkAsync(HttpMethod.Get, $"/api/v1/reports/evidence?{Period}");
        Assert.Equal(13, (int)Figure(bare, "incidents", "created")!);
        Assert.All(new[] { "incidents", "changes", "knowledge", "administration", "roles" }, s => Assert.Null(Section(bare, s)["samples"]));
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.SendAsync(HttpMethod.Get, "/api/v1/reports/overview")).StatusCode);
        var scope = await auditor.SendOkAsync(HttpMethod.Get, "/api/v1/reports/scope");
        Assert.Equal((0, true), (scope["types"]!.AsArray().Count, (bool)scope["canReadEvidence"]!));
    }

    [Fact]
    public async Task Packs_are_a_workbook_with_a_sheet_per_section_a_pdf_and_csv_and_verify_the_audit_log()
    {
        var (tenant, auditorUser, _, _, _) = await WorldAsync("q2packs");
        using var auditor = Factory.ForTenant(tenant).As(auditorUser);

        using var csv = await auditor.GetAsync(new Uri($"/api/v1/reports/evidence/table?{Period}", UriKind.Relative), Ct);
        var text = await csv.Content.ReadAsStringAsync(Ct);
        Assert.Contains("incidents,7.4 8.6.1,created,13,Count", text, StringComparison.Ordinal);
        Assert.Contains("chainVerified", text, StringComparison.Ordinal);

        using var xlsx = await auditor.GetAsync(new Uri($"/api/v1/reports/evidence/table?format=xlsx&language=ar&{Period}", UriKind.Relative), Ct);
        Assert.Equal(EvidenceWorkbook.ContentType, xlsx.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith("-ar.xlsx", xlsx.Content.Headers.ContentDisposition?.FileName?.Trim('"'), StringComparison.Ordinal);
        using var file = new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync(Ct));
        using var book = SpreadsheetDocument.Open(file, false);
        var sheets = book.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().ToList();
        Assert.Equal(16, sheets.Count);
        Assert.Equal(("الملخص", "البلاغات"), (sheets[0].Name?.Value, sheets[5].Name?.Value));
        Assert.Empty(new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(book, Ct).Select(e => e.Description + " " + e.Path?.XPath));
        var incidents = ((WorksheetPart)book.WorkbookPart.GetPartById(sheets[5].Id!.Value!)).Worksheet!;
        Assert.True(incidents.Descendants<SheetView>().Single().RightToLeft?.Value);
        // No cell is a formula, and a title that looks like one is neutralised.
        Assert.Empty(incidents.Descendants<CellFormula>());
        Assert.Contains(incidents.Descendants<Cell>(), c => c.InnerText.StartsWith("'=HYPERLINK", StringComparison.Ordinal));
        Assert.Contains("سجل التدقيق سليم", ((WorksheetPart)book.WorkbookPart.GetPartById(sheets[0].Id!.Value!)).Worksheet!.InnerText, StringComparison.Ordinal);

        var export = await auditor.SendOkAsync(HttpMethod.Post, $"/api/v1/reports/evidence/exports?language=ar&{Period}", null, HttpStatusCode.Accepted);
        var renderer = new RecordingRenderer();
        var job = new DocumentExportJob(Factory.Services.GetRequiredService<IServiceScopeFactory>(), renderer, new PdfOptions(), NullLogger<DocumentExportJob>.Instance, TimeProvider.System);
        Assert.True(await job.RunOnceAsync(Ct) >= 1);
        var html = renderer.Html.Single(h => h.Contains("أدلة ISO/IEC 20000", StringComparison.Ordinal));
        Assert.Contains("dir=\"rtl\"", html, StringComparison.Ordinal);
        Assert.Contains("سجل التدقيق سليم", html, StringComparison.Ordinal);
        Assert.Contains("أعلنه بلاغًا كبيرًا", html, StringComparison.Ordinal);
        // The name and the date each on their own: a Latin name must not break up an Arabic date.
        Assert.Matches("أعلنه بلاغًا كبيرًا: <bdi>[^<]+</bdi>، <bdi>[^<]+</bdi>", html);
        Assert.DoesNotContain("evidence.", html, StringComparison.Ordinal);
        Assert.Equal("Ready", (string?)(await auditor.SendOkAsync(HttpMethod.Get, $"/api/v1/exports/{export["id"]}"))["status"]);
    }

    [Fact]
    public async Task A_quarterly_schedule_emails_the_pdf_and_the_workbook_to_auditors()
    {
        var (tenant, auditorUser, admin, _, _) = await WorldAsync("q2mail");
        static object Body(string frequency, Guid recipient) => new { name = "ISO pack", report = "Evidence", frequency, dayOfMonth = 5, time = "07:30", recipientIds = new[] { recipient } };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, "/api/v1/reports/schedules", Body("Daily", auditorUser.Id))).StatusCode);
        var agent = await database.CreateUserAsync(tenant, BuiltInRoles.Agent);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Post, "/api/v1/reports/schedules", Body("Quarterly", agent.Id))).StatusCode);
        var candidates = (await admin.GetFromJsonAsync<JsonArray>("/api/v1/reports/schedules/recipients?report=Evidence", Ct))!.Select(c => (string)c!["id"]!).ToList();
        Assert.Contains(auditorUser.Id.ToString(), candidates);
        Assert.DoesNotContain(agent.Id.ToString(), candidates);

        var schedule = await admin.SendOkAsync(HttpMethod.Post, "/api/v1/reports/schedules", Body("Quarterly", auditorUser.Id), HttpStatusCode.Created);
        var next = DateTimeOffset.Parse((string)schedule["nextRunAt"]!, CultureInfo.InvariantCulture).ToOffset(TimeSpan.FromHours(4));
        Assert.Equal((5, 1), (next.Day, next.Month % 3));
        await admin.SendOkAsync(HttpMethod.Post, $"/api/v1/reports/schedules/{schedule["id"]}/send-now", null, HttpStatusCode.Accepted);
        var job = new ReportScheduleJob(Factory.Services.GetRequiredService<IServiceScopeFactory>(), Factory.Services.GetRequiredService<NotificationOptions>(), new RecordingRenderer(), new PdfOptions(),
            NullLogger<ReportScheduleJob>.Instance, TimeProvider.System);
        Assert.True(await job.RunOnceAsync(Ct) >= 1);
        var mail = _email.To(auditorUser).Single();
        Assert.Equal(["application/pdf", EvidenceWorkbook.ContentType], mail.Attachments.Select(a => a.ContentType));
        Assert.Contains("Excel workbook", mail.Text, StringComparison.Ordinal);
        Assert.Contains("/reports/evidence?from=", mail.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Evidence_of_a_client_holds_only_its_records_and_still_verifies_the_whole_audit_log()
    {
        var tenant = await database.CreateTenantAsync("q2clients");
        using var admin = await Factory.ForTenant(tenant).SignedInAsync(database, tenant, BuiltInRoles.TenantAdmin);
        var alpha = await admin.ClientAsync("alpha");
        var beta = await admin.ClientAsync("beta");
        foreach (var (client, title) in new[] { (alpha, "Alpha printer"), (beta, "Beta printer") })
        {
            var requester = await database.CreateUserAsync(tenant, BuiltInRoles.Requester);
            await admin.AssignAsync("user", requester.Id, client);
            using var http = Factory.ForTenant(tenant).As(requester);
            await http.CreateAsync(new { title });
        }

        var ofAlpha = await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/reports/evidence?client={alpha}&{Period}");
        Assert.Equal(1, (int)Figure(ofAlpha, "incidents", "created")!);
        Assert.Equal("Alpha printer", (string?)Assert.Single(Samples(ofAlpha, "incidents"))!["title"]!["en"]);
        Assert.Equal(2, (int)Figure(await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/reports/evidence?{Period}"), "incidents", "created")!);

        // Narrowed to a client, or for somebody who serves one client only, the chain is still checked whole.
        Assert.True((bool)(await admin.SendOkAsync(HttpMethod.Get, $"/api/v1/audit/verification?client={alpha}"))["valid"]!);
        using var csv = await admin.GetAsync(new Uri($"/api/v1/reports/evidence/table?client={alpha}&{Period}", UriKind.Relative), Ct);
        Assert.Contains(",valid,", await csv.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var partly = await database.CreateUserAsync(tenant, BuiltInRoles.Auditor);
        await admin.SendOkAsync(HttpMethod.Put, $"/api/v1/clients/{alpha}/access", new { userIds = new[] { partly.Id } });
        using var auditor = Factory.ForTenant(tenant).As(partly);
        var seen = await auditor.SendOkAsync(HttpMethod.Get, $"/api/v1/reports/evidence?{Period}");
        Assert.Equal(1, (int)Figure(seen, "incidents", "created")!);
        Assert.DoesNotContain("Beta printer", seen.ToJsonString(), StringComparison.Ordinal);

        // A client's own administrator never reads the provider's evidence.
        var boss = await database.CreateUserAsync(tenant, BuiltInRoles.ClientAdmin);
        await admin.AssignAsync("user", boss.Id, alpha);
        using var theirs = Factory.ForTenant(tenant).As(boss);
        Assert.Equal(HttpStatusCode.Forbidden, (await theirs.SendAsync(HttpMethod.Get, "/api/v1/reports/evidence")).StatusCode);
    }

    [Fact]
    public void Every_state_and_decision_a_sample_can_have_is_worded_in_both_languages()
    {
        string[] states =
        [
            .. Enum.GetNames<TicketState>(), .. Enum.GetNames<ServiceState>(), .. Enum.GetNames<ArticleState>(), .. Enum.GetNames<CiStatus>(), .. Enum.GetNames<ChangeOutcome>(), .. Enum.GetNames<ChangeClosure>(),
            .. Enum.GetNames<CabMeetingState>(), .. Enum.GetNames<AlertGroupState>(), .. Enum.GetNames<ReviewStatus>(), .. Enum.GetNames<ImprovementStatus>(), .. Enum.GetNames<KnownErrorStatus>(),
            "Ended", "Met", "Missed", "NoData", "Breached",
        ];
        Assert.All(states.Distinct(), s => Assert.True(ReportTexts.Has("evidence.states." + s), s));
        Assert.All(Enum.GetNames<CabDecision>(), d => Assert.True(ReportTexts.Has("evidence.actions.Board" + d), d));
        Assert.Equal(31, EvidenceWorkbook.SheetName(new string('a', 40)).Length);
        Assert.Equal("a b", EvidenceWorkbook.SheetName("a/b"));
    }

    private sealed class RecordingRenderer : IPdfRenderer
    {
        public List<string> Html { get; } = [];

        public Task<byte[]> RenderAsync(string html, CancellationToken cancellationToken)
        {
            lock (Html)
            {
                Html.Add(html);
            }

            return Task.FromResult("%PDF-1.7 test"u8.ToArray());
        }
    }
}
