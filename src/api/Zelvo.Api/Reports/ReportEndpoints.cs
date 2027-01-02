using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Branding;
using Zelvo.Api.Conventions;
using Zelvo.Api.Installation;
using Zelvo.Api.Integrations;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations.Bulk;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Branding;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;
using Zelvo.Tickets.Reports;
using Zelvo.Licensing;

namespace Zelvo.Api.Reports;

/// <summary>
/// Dashboards of module 10 (task F2): volumes, backlog, SLA compliance, agent performance and
/// happiness, plus an overview, with filters for period, record types, groups and categories;
/// exports as CSV or Excel and as a branded PDF. What a caller sees follows
/// <see cref="ReportAccess"/>: <c>reports.all</c> the whole tenant, <c>reports.read</c> the groups
/// they lead, other staff their own figures. Every view and export is audited.
/// </summary>
internal static class ReportEndpoints
{
    private const string FilterHelp =
        " Filter: from, to (dates in the tenant's time zone, both included; the last 30 days by default, at most 731 days), types (comma-separated record types), groups and categories (comma-separated ids; a category includes the ones below it), interval (Day, Week or Month; chosen from the period by default), client (multi-client mode: one client's id, or own for the organisation's own records; also for PDF exports).";

    public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder group)
    {
        var reports = group.MapGroup("/reports").WithTags("Reports").RequireTenant().RequireAuthorization();
        reports.MapGet("/scope", ScopeAsync).WithName("GetReportScope")
            .WithSummary("What the caller sees in reports: the record types, and all groups, the groups they lead, or only their own figures. 403 when they may see no reports.")
            .Produces<ReportScopeResponse>();
        reports.MapGet("/overview", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Overview, q, new(db, user, audit, time), ct))
            .WithName("GetOverviewReport").WithSummary("Key figures: tickets created and resolved in the period, open now, SLA targets met, happiness, median first response, and the tenant's targets. Audited." + FilterHelp)
            .Produces<OverviewReport>().ProducesValidationProblem();
        reports.MapGet("/volumes", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Volumes, q, new(db, user, audit, time), ct))
            .WithName("GetVolumesReport").WithSummary("Tickets created, resolved and closed per day, week or month, and created tickets per record type, channel, priority, group and category. Audited." + FilterHelp)
            .Produces<VolumesReport>().ProducesValidationProblem();
        reports.MapGet("/backlog", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Backlog, q, new(db, user, audit, time), ct))
            .WithName("GetBacklogReport").WithSummary("Open tickets now per state, age, record type, priority and group, how many are not assigned, and the open count at the end of each day, week or month of the period. Audited." + FilterHelp)
            .Produces<BacklogReport>().ProducesValidationProblem();
        reports.MapGet("/sla", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Sla, q, new(db, user, audit, time), ct))
            .WithName("GetSlaReport").WithSummary("SLA compliance of tickets created in the period: response and resolution clocks met (stopped without a breach), breached and still running, per priority, record type, group and SLA policy, and over time, with the tenant's target. Audited." + FilterHelp)
            .Produces<SlaReport>().ProducesValidationProblem();
        reports.MapGet("/agents", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Agents, q, new(db, user, audit, time), ct))
            .WithName("GetAgentsReport").WithSummary("Agent performance: per agent, tickets assigned, resolved and open now, median minutes to the first response and hours to resolve, SLA targets met, share reopened and happiness. Team leads see the agents of the groups they lead, other staff only themselves. Audited." + FilterHelp)
            .Produces<AgentsReport>().ProducesValidationProblem();
        reports.MapGet("/happiness", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Happiness, q, new(db, user, audit, time), ct))
            .WithName("GetHappinessReport").WithSummary("Happiness meter ratings given in the period: average as a percentage of the scale (worst 0 %, best 100 %), scores, per record type, channel, group and service, and over time, with the tenant's target. General portal ratings only for reports.all. Audited." + FilterHelp)
            .Produces<HappinessReport>().ProducesValidationProblem();
        reports.MapGet("/improvement", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Improvement, q, new(db, user, audit, time), ct))
            .WithName("GetImprovementReport").WithSummary("Continual improvement (module 25, task P2; GOV-3): complaints and suggestions of open customer voice themes sent in the period, per theme, over time, per channel, service and the requester's department; and for readers who see the whole tenant the improvement register's items per status, added and done in the period and past their target date. Audited." + FilterHelp)
            .Produces<ImprovementReport>().ProducesValidationProblem();
        reports.MapGet("/experience", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Experience, q, new(db, user, audit, time), ct))
            .WithName("GetExperienceReport").WithSummary("Experience (module 25, task P3): every active experience target (XLA) over the period and per month or quarter, met or missed, and the surveys' answers (count, average score, net score, average effort) of the record types and groups the reader sees. Audited." + FilterHelp)
            .Produces<ExperienceReport>().ProducesValidationProblem();
        reports.MapGet("/billing", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Billing, q, new(db, user, audit, time), ct))
            .WithName("GetBillingReport").WithSummary("A client's service report for one calendar month (module 30, task T3): tickets by record type, priority and channel, time spent (billable and not, by kind of work, group and person; persons are left out for the client's own people), SLA results per priority and the contracted hours used. Never prices. client is needed (their own for a client's people); the month is the one of from, by default the last complete one; the other filters do not apply. Needs billing.read; audited.")
            .Produces<BillingReport>().ProducesValidationProblem().WithMetadata(new LicensedModuleMetadata(LicensedModules.MultiClient));
        reports.MapGet("/evidence", ([AsParameters] ReportQuery q, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, CancellationToken ct) => GetAsync(ReportKind.Evidence, q, new(db, user, audit, time), ct))
            .WithName("GetEvidenceReport").WithSummary("Evidence for an ISO/IEC 20000-1 audit (module 32, task Q2): a section per group of clauses with figures of the period, up to 10 sample records per kind with the path of their page, who reviewed or approved them and when, and the last verification of the audit log. Samples are null for kinds of records the caller may not read. from and to are the last complete quarter by default; client narrows it to one client's records (or own); the other filters do not apply. Packs: GET /reports/evidence/table?format=xlsx (a workbook with a sheet per section) and POST /reports/evidence/exports (PDF); both verify the audit log. Needs evidence.read or reports.all; audited.")
            .Produces<EvidenceReport>().ProducesValidationProblem().WithMetadata(new LicensedModuleMetadata(LicensedModules.CertificationEvidence));
        reports.MapGet("/{kind}/table", TableAsync).WithName("ExportReportTable")
            .WithSummary("The dashboard's main table as CSV (UTF-8 with BOM) or Excel (format=csv|xlsx; csv by default); cells that look like formulas are neutralised. For evidence, Excel is the evidence pack's workbook in en or ar (language; the caller's by default). Audited." + FilterHelp)
            .Produces<string>(contentType: "text/csv");
        reports.MapPost("/{kind}/exports", ExportAsync).WithName("ExportReportPdf").RequirePerson()
            .WithSummary("Asks for a branded PDF of the dashboard in en or ar (language; the caller's by default) with the filter in the query. Built by the worker with the caller's access; poll GET /exports/{id}. Audited." + FilterHelp)
            .Produces<ExportResponse>(StatusCodes.Status202Accepted).ProducesValidationProblem();

        var settings = group.MapGroup("/settings/reports").WithTags("Settings").RequireTenant();
        settings.MapGet("/", TargetsAsync).WithName("GetReportSettings")
            .WithSummary("Reporting targets: SLA targets that should be met and happiness that should be reached, in percent. Anyone who sees reports.")
            .RequireAuthorization().Produces<ReportTargets>();
        settings.MapPut("/", UpdateTargetsAsync).WithName("UpdateReportSettings")
            .WithSummary("Change the reporting targets (1–100 % each). Needs reports.manage; audited.")
            .RequirePermission(Permissions.ReportsManage).Produces<ReportTargets>().ProducesValidationProblem();
        return group;
    }

    /// <summary>The services a dashboard needs.</summary>
    internal sealed record ReportContext(ZelvoDbContext Db, CurrentUser User, IAuditLog Audit, TimeProvider Time);

    internal static async Task<IResult> ScopeAsync(ZelvoDbContext db, CurrentUser user, ILicenseService license, CancellationToken cancellationToken)
    {
        var scope = await CallerScopeAsync(db, user, ReportKind.Overview, cancellationToken);
        var evidence = ReportAccess.Licensed(license, ReportKind.Evidence) && await CallerScopeAsync(db, user, ReportKind.Evidence, cancellationToken) is not null;
        if (scope is null && !evidence)
        {
            return NoReports();
        }

        // Somebody who may only read the evidence sees no dashboards: no record types.
        scope ??= new ReportScope(new HashSet<TicketType>(), null, null, false);

        var groupIds = scope.Groups?.ToList() ?? [];
        var groups = await db.SupportGroups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).OrderBy(g => g.Name.En)
            .Select(g => new ReportGroupResponse(g.Id, ReportName.From(g.Name))).ToListAsync(cancellationToken);
        var mode = scope.Client ? "Client" : scope.OwnFiguresOnly ? "Own" : scope.Groups is null ? "All" : "Groups";
        return TypedResults.Ok(new ReportScopeResponse(mode, [.. scope.Types.Order()], groups,
            user.Has(Permissions.ReportsManage), user.Has(Permissions.ReportsRead) || user.Has(Permissions.ReportsAll) || evidence,
            user.Has(Permissions.BillingRead) && await db.Clients.AnyAsync(cancellationToken), evidence));
    }

    internal static async Task<IResult> GetAsync(ReportKind kind, ReportQuery query, ReportContext context, CancellationToken cancellationToken)
    {
        var (filter, problem) = await query.ToFilterAsync(kind, context.Db, context.User, context.Time, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var scope = await CallerScopeAsync(context.Db, context.User, kind, cancellationToken);
        if (scope?.Sees(kind) != true)
        {
            return NoReports();
        }

        var report = await new ReportRenderer(context.Db, context.Time).BuildAsync(new ReportRequest(kind, filter!), scope, cancellationToken);
        await context.Audit.RecordAsync(AuditCategory.View, "report.viewed", "report", kind.ToString(), Details(filter!, scope), cancellationToken);
        return TypedResults.Ok(report);
    }

    internal static async Task<IResult> TableAsync(
        string kind, string? format, string? language, [AsParameters] ReportQuery query, ZelvoDbContext db, CurrentUser user, IAuditLog audit, TimeProvider time, IInstallationWatermark watermark, ILicenseService license, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<ReportKind>(kind, ignoreCase: true, out var reportKind))
        {
            return ApiProblem.Create(StatusCodes.Status404NotFound, "report-not-found", "There is no such report.");
        }

        if (!ReportAccess.Licensed(license, reportKind))
        {
            return NotLicensed();
        }

        var tabular = string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase) ? TabularFormat.Xlsx : TabularFormat.Csv;
        var (filter, problem) = await query.ToFilterAsync(reportKind, db, user, time, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var scope = await CallerScopeAsync(db, user, reportKind, cancellationToken);
        if (scope?.Sees(reportKind) != true)
        {
            return NoReports();
        }

        var renderer = new ReportRenderer(db, time);
        var request = new ReportRequest(reportKind, filter!);
        var report = await renderer.BuildAsync(request, scope with { VerifyAudit = true }, cancellationToken);
        await audit.RecordAsync(AuditCategory.View, "report.exported", "report", reportKind.ToString(),
            new Dictionary<string, object?>(Details(filter!, scope)) { ["format"] = tabular.ToString() }, cancellationToken);
        if (report is EvidenceReport evidence && tabular == TabularFormat.Xlsx)
        {
            var (content, fileName) = await renderer.WorkbookAsync(evidence, request, user.Account?.Id ?? Guid.Empty, LanguageOf(language, user), watermark.Current, cancellationToken);
            return TypedResults.File(content, EvidenceWorkbook.ContentType, fileName);
        }

        var (header, rows) = ReportTables.Of(report);
        var name = string.Create(CultureInfo.InvariantCulture, $"{reportKind.ToString().ToLowerInvariant()}-{filter!.From:yyyy-MM-dd}-{filter.To:yyyy-MM-dd}.{TabularFile.Extension(tabular)}");
        return TypedResults.File(TabularFile.Write(tabular, header, rows, watermark.Current), TabularFile.ContentType(tabular), name);
    }

    internal static async Task<IResult> ExportAsync(
        string kind, string? language, [AsParameters] ReportQuery query, ZelvoDbContext db, CurrentUser user, IAuditLog audit, ILicenseService license, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<ReportKind>(kind, ignoreCase: true, out var reportKind))
        {
            return ApiProblem.Create(StatusCodes.Status404NotFound, "report-not-found", "There is no such report.");
        }

        if (!ReportAccess.Licensed(license, reportKind))
        {
            return NotLicensed();
        }

        var (filter, problem) = await query.ToFilterAsync(reportKind, db, user, time, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var scope = await CallerScopeAsync(db, user, reportKind, cancellationToken);
        if (scope?.Sees(reportKind) != true)
        {
            return NoReports();
        }

        var me = user.Account!;
        if (await db.DocumentExports.CountAsync(e => e.RequestedById == me.Id && e.Status == ExportStatus.Pending, cancellationToken) >= 5)
        {
            return ApiProblem.Create(StatusCodes.Status429TooManyRequests, "too-many-exports", "Wait for your other exports to finish.");
        }

        var lang = LanguageOf(language, user);
        var export = new DocumentExport
        {
            Kind = ExportKind.Report, Parameters = new ReportRequest(reportKind, filter!).ToJson(), Language = lang, StaffView = true, RequestedById = me.Id,
        };
        db.DocumentExports.Add(export);
        audit.Add(AuditCategory.View, "export.requested", "report", reportKind.ToString(),
            new Dictionary<string, object?>(Details(filter!, scope)) { ["exportId"] = export.Id.ToString(), ["language"] = lang });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Accepted($"/api/v1/exports/{export.Id}", ExportResponse.From(export));
    }

    internal static async Task<Ok<ReportTargets>> TargetsAsync(TenantSettingsStore store, CancellationToken cancellationToken) =>
        TypedResults.Ok(await store.GetAsync(Targets, cancellationToken));

    internal static async Task<Results<Ok<ReportTargets>, ValidationProblem>> UpdateTargetsAsync(
        ReportTargetsRequest request, TenantSettingsStore store, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(Targets, cancellationToken);
        var targets = new ReportTargets(request.SlaTargetPercent ?? current.SlaTargetPercent, request.HappinessTargetPercent ?? current.HappinessTargetPercent);
        if (!targets.IsValid())
        {
            return UserEndpoints.Validation("slaTargetPercent", "Both targets are between 1 and 100 %.");
        }

        await store.SetAsync(Targets, targets, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(targets);
    }

    /// <summary>The reporting targets setting.</summary>
    public static SettingDefinition<ReportTargets> Targets { get; } = new(ReportTargets.Key, ReportTargets.Default, Permissions.ReportsManage, t => t.IsValid());

    /// <summary>
    /// The caller's scope. People: <see cref="ReportAccess"/> with the permissions that apply now.
    /// Integrations need <c>reports.all</c> (they have no groups or figures of their own).
    /// </summary>
    internal static Task<ReportScope?> CallerScopeAsync(ZelvoDbContext db, CurrentUser user, ReportKind kind, CancellationToken cancellationToken)
    {
        if (user.Account is { } account)
        {
            return ReportAccess.ScopeForAsync(db, kind, account.Id, user.Permissions, cancellationToken);
        }

        if (kind == ReportKind.Evidence)
        {
            return Task.FromResult(user.ApiClient is not null ? ReportAccess.EvidenceScope(user.Permissions) : null);
        }

        if (kind == ReportKind.Billing)
        {
            return Task.FromResult(user.ApiClient is not null && user.Has(Permissions.BillingRead) ? ReportScope.Everything with { Billing = true, PortalRatings = false } : null);
        }

        return Task.FromResult(user.ApiClient is not null && user.Has(Permissions.ReportsAll)
            ? new ReportScope(ReportPermissions.TypesFor(user.Permissions), null, null, true)
            : null);
    }

    internal static IReadOnlyDictionary<string, object?> Details(ReportFilter filter, ReportScope scope) =>
        new Dictionary<string, object?>(filter.AuditDetails()) { ["scope"] = scope.OwnFiguresOnly ? "own" : scope.Groups is null ? "all" : "groups" };

    // The language asked for, else the caller's, else English.
    private static string LanguageOf(string? asked, CurrentUser user) =>
        asked is LocalizedText.English or LocalizedText.Arabic ? asked
            : user.Account?.PreferredLanguage is LocalizedText.English or LocalizedText.Arabic ? user.Account.PreferredLanguage : LocalizedText.English;

    internal static IResult NotLicensed() =>
        ApiProblem.Create(StatusCodes.Status403Forbidden, "module-not-licensed", "This installation's license does not include this module.");

    private static IResult NoReports() =>
        ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "You cannot see reports: they need permission to read incidents, service requests or customer voice.");
}

/// <summary>Query parameters of a dashboard.</summary>
internal sealed class ReportQuery
{
    /// <summary>First day.</summary>
    public DateOnly? From { get; init; }

    /// <summary>Last day.</summary>
    public DateOnly? To { get; init; }

    /// <summary>Comma-separated record types.</summary>
    public string? Types { get; init; }

    /// <summary>Comma-separated group ids.</summary>
    public string? Groups { get; init; }

    /// <summary>Comma-separated category ids.</summary>
    public string? Categories { get; init; }

    /// <summary>Day, Week or Month.</summary>
    public ReportInterval? Interval { get; init; }

    /// <summary>Multi-client mode: only this client's records (its id), or the organisation's own (<c>own</c>). Billing reports need a client.</summary>
    public string? Client { get; init; }

    /// <summary>The filter, or a validation problem. The default period is the last 30 days in the tenant's time zone; a billing report is of a calendar month.</summary>
    public async Task<(ReportFilter? Filter, IResult? Problem)> ToFilterAsync(ReportKind kind, ZelvoDbContext db, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var zone = await new ReportBuilder(db).TimeZoneAsync(cancellationToken);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
        var clientId = Guid.TryParse(Client, out var parsed) ? parsed : kind == ReportKind.Billing ? user.ClientId : null;
        if ((!string.IsNullOrEmpty(Client) && Client != "own" && clientId is null)
            || (clientId is { } asked && !await db.Clients.AnyAsync(c => c.Id == asked, cancellationToken)))
        {
            return (null, UserEndpoints.Validation("client", "Choose a client you serve."));
        }

        if (kind == ReportKind.Billing)
        {
            return clientId is { } billed
                ? (ReportFilter.Month(From ?? new DateOnly(today.Year, today.Month, 1).AddDays(-1), billed), null)
                : (null, UserEndpoints.Validation("client", "Choose the client the report is for."));
        }

        if (kind == ReportKind.Evidence)
        {
            var quarter = ReportFilter.LastQuarter(today);
            var period = quarter with { From = From ?? (To is null ? quarter.From : To.Value.AddMonths(-3).AddDays(1)), To = To ?? (From is null ? quarter.To : From.Value.AddMonths(3).AddDays(-1)), Client = clientId?.ToString("D") ?? (Client == "own" ? Client : null) };
            return period.Problem() is { } wrong ? (null, UserEndpoints.Validation("from", wrong)) : (period, null);
        }

        var to = To ?? today;
        var from = From ?? to.AddDays(-29);
        var types = new List<TicketType>();
        foreach (var part in Split(Types))
        {
            if (!Enum.TryParse<TicketType>(part, ignoreCase: false, out var type) || !Enum.IsDefined(type))
            {
                return (null, UserEndpoints.Validation("types", "Use Incident, ServiceRequest, Complaint, Inquiry or Suggestion."));
            }

            types.Add(type);
        }

        if (!Ids(Groups, out var groups) || !Ids(Categories, out var categories))
        {
            return (null, UserEndpoints.Validation("groups", "Groups and categories are comma-separated ids."));
        }

        var filter = new ReportFilter(from, to, [.. types.Distinct()], groups, categories, Interval, clientId?.ToString("D") ?? (Client == "own" ? Client : null));
        return filter.Problem() is { } problem ? (null, UserEndpoints.Validation("from", problem)) : (filter, null);
    }

    private static string[] Split(string? value) =>
        (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Ids(string? value, out List<Guid> ids)
    {
        ids = [];
        foreach (var part in Split(value))
        {
            if (!Guid.TryParse(part, out var id))
            {
                return false;
            }

            ids.Add(id);
        }

        ids = [.. ids.Distinct()];
        return true;
    }
}

/// <summary>Reporting targets to change; leave one out to keep it.</summary>
internal sealed record ReportTargetsRequest(double? SlaTargetPercent, double? HappinessTargetPercent);

/// <summary>A group the caller's reports cover.</summary>
internal sealed record ReportGroupResponse(Guid Id, ReportName Name);

/// <summary>What the caller sees in reports.</summary>
/// <param name="Mode"><c>All</c>, <c>Groups</c> (the groups they lead) or <c>Own</c> (their own figures).</param>
/// <param name="Types">Record types.</param>
/// <param name="Groups">The groups, for <c>Groups</c>.</param>
/// <param name="CanManageSchedules">May schedule reports for other people.</param>
/// <param name="CanSchedule">May schedule reports for themselves.</param>
/// <param name="CanReadBilling">May read client service reports, of at least one client (task T3).</param>
/// <param name="CanReadEvidence">May read the ISO/IEC 20000-1 evidence report, and the license includes it (task Q2).</param>
internal sealed record ReportScopeResponse(string Mode, IReadOnlyList<TicketType> Types, IReadOnlyList<ReportGroupResponse> Groups, bool CanManageSchedules, bool CanSchedule, bool CanReadBilling, bool CanReadEvidence);

/// <summary>The main table of each dashboard, for CSV and Excel.</summary>
internal static class ReportTables
{
    public static (IReadOnlyList<string> Header, IEnumerable<IReadOnlyList<string?>> Rows) Of(object report) => report switch
    {
        OverviewReport o => (
            ["from", "to", "created", "resolved", "open", "responsePercent", "resolutionPercent", "ratings", "happinessPercent", "medianResponseMinutes"],
            [[D(o.From), D(o.To), N(o.Created), N(o.Resolved), N(o.Open), P(o.ResponsePercent), P(o.ResolutionPercent), N(o.Ratings), P(o.HappinessPercent), P(o.MedianResponseMinutes)]]),
        VolumesReport v => (["period", "created", "resolved", "closed"], v.Series.Select(p => (IReadOnlyList<string?>)[D(p.Bucket), N(p.Created), N(p.Resolved), N(p.Closed)])),
        BacklogReport b => (["period", "open"], b.Trend.Select(p => (IReadOnlyList<string?>)[D(p.Bucket), N(p.Open)])),
        SlaReport s => (["period", "responsePercent", "resolutionPercent"], s.Trend.Select(p => (IReadOnlyList<string?>)[D(p.Bucket), P(p.ResponsePercent), P(p.ResolutionPercent)])),
        AgentsReport a => (
            ["agent", "assigned", "resolved", "openNow", "medianResponseMinutes", "medianResolutionHours", "slaPercent", "reopenPercent", "ratings", "happinessPercent", "minutesLogged"],
            a.Agents.Select(r => (IReadOnlyList<string?>)[r.Name, N(r.Assigned), N(r.Resolved), N(r.OpenNow), P(r.MedianResponseMinutes), P(r.MedianResolutionHours), P(r.SlaPercent), P(r.ReopenPercent), N(r.Ratings), P(r.HappinessPercent), N(r.MinutesLogged)])),
        HappinessReport h => (["period", "ratings", "happinessPercent"], h.Trend.Select(p => (IReadOnlyList<string?>)[D(p.Bucket), N(p.Ratings), P(p.HappinessPercent)])),
        // Task T3: one row per figure, so a billing system can read any of them.
        BillingReport b => (["section", "key", "nameEn", "nameAr", "value", "billableMinutes", "nonBillableMinutes", "met", "breached"], BillingRows(b)),
        // Task Q2: one row per figure, and per decision of each sample record.
        EvidenceReport e => (["section", "clauses", "figure", "value", "unit", "record", "number", "title", "titleAr", "state", "at", "decision", "by", "decidedAt", "note"], EvidenceRows(e)),
        // Task P3: each experience target's result over the period.
        ExperienceReport x => (["target", "targetAr", "metric", "value", "goal", "count", "met"],
            x.Targets.Select(t => (IReadOnlyList<string?>)[t.Total.Name.En, t.Total.Name.Ar, t.Total.Metric.ToString(), ReportBuilder.Figure(t.Total.Value), ReportBuilder.Figure(t.Total.Target),
                N(t.Total.Count), t.Total.Met is null ? null : t.Total.Met.Value ? "met" : "missed"])),
        // Task P2: the themes of the period (the trend is in the dashboard and the PDF).
        ImprovementReport i => (["theme", "themeAr", "complaints", "suggestions", "records"],
            i.Themes.Select(t => (IReadOnlyList<string?>)[t.Name.En, t.Name.Ar, N(t.Complaints), N(t.Suggestions), N(t.Records)])),
        _ => throw new ArgumentException("Unknown report.", nameof(report)),
    };

    private static IEnumerable<IReadOnlyList<string?>> BillingRows(BillingReport b)
    {
        static IReadOnlyList<string?> Row(string section, string key, ReportName? name = null, string? value = null, TimeFigures? time = null, SlaFigures? sla = null) =>
            [section, key, name?.En, name?.Ar, value, time is null ? null : N(time.BillableMinutes), time is null ? null : N(time.NonBillableMinutes), sla is null ? null : N(sla.Met), sla is null ? null : N(sla.Breached)];
        static IEnumerable<IReadOnlyList<string?>> Time(string section, IReadOnlyList<TimeRow>? rows) => (rows ?? []).Select(r => Row(section, r.Key, r.Name, time: r.Time));
        return
        [
            Row("client", b.ClientId.ToString(), b.ClientName, $"{b.From:yyyy-MM}"),
            Row("tickets", "created", value: N(b.Created)),
            Row("tickets", "resolved", value: N(b.Resolved)),
            .. b.ByType.Select(r => Row("type", r.Key, value: N(r.Count))),
            .. b.ByPriority.Select(r => Row("priority", r.Key, value: N(r.Count))),
            .. b.ByChannel.Select(r => Row("channel", r.Key, value: N(r.Count))),
            Row("time", "total", time: b.Time),
            .. Time("workType", b.TimeByWorkType),
            .. Time("group", b.TimeByGroup),
            .. Time("person", b.TimeByPerson),
            Row("sla", "response", sla: b.Response),
            Row("sla", "resolution", sla: b.Resolution),
            .. b.SlaByPriority.SelectMany(r => new[] { Row("slaResponse", r.Key, sla: r.Response), Row("slaResolution", r.Key, sla: r.Resolution) }),
            .. b.Contract is { } c
                ? new[]
                {
                    Row("contract", "hoursPerMonth", c.OverageNote, c.HoursPerMonth.ToString("0.##", CultureInfo.InvariantCulture)),
                    Row("contract", "usedMinutes", value: N(c.UsedMinutes)),
                    Row("contract", "overMinutes", value: N(c.OverMinutes)),
                }
                : [],
        ];
    }

    private static IEnumerable<IReadOnlyList<string?>> EvidenceRows(EvidenceReport e)
    {
        static string? M(DateTimeOffset? at) => at?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        foreach (var section in e.Sections)
        {
            var clauses = string.Join(' ', section.Clauses);
            foreach (var figure in section.Figures)
            {
                yield return [section.Key, clauses, figure.Key, figure.Value?.ToString("0.#", CultureInfo.InvariantCulture), figure.Unit.ToString(), null, null, null, null, null, null, null, null, null, null];
            }

            foreach (var sample in section.Samples ?? [])
            {
                foreach (var decision in sample.Approvals.Count == 0 ? [null] : sample.Approvals.Cast<EvidenceApproval?>())
                {
                    yield return [section.Key, clauses, null, sample.People?.ToString(CultureInfo.InvariantCulture), null, sample.Kind, sample.Number, sample.Title.En, sample.Title.Ar, sample.State, M(sample.At),
                        decision?.Action, decision?.By, M(decision?.At), decision?.Note];
                }
            }
        }

        if (e.Audit is { } audit)
        {
            yield return ["audit", "7.5.3 9.2", "chainVerified", audit.EventsChecked.ToString(CultureInfo.InvariantCulture), nameof(EvidenceUnit.Count), null, null, null, null,
                audit.Valid ? "valid" : "invalid", M(audit.VerifiedAt), null, null, null, audit.HeadHash];
        }
    }

    private static string D(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? P(double? value) => value?.ToString("0.0", CultureInfo.InvariantCulture);
}
