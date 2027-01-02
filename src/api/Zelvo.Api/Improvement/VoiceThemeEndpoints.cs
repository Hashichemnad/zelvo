using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Incidents;
using Zelvo.Api.Integrations;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Data.Voice;

namespace Zelvo.Api.Improvement;

/// <summary>
/// Customer voice themes (module 25, task P2; product owner decision 17): complaints and
/// suggestions grouped on Zelvo's side and named by the AI, kept and edited by people (rename,
/// merge, split, dismiss), with their trends by service, channel and the requester's department,
/// month by month (GOV-3).
/// </summary>
internal static class VoiceThemeEndpoints
{
    public static RouteGroupBuilder MapVoiceThemeEndpoints(this RouteGroupBuilder group)
    {
        var themes = group.MapGroup("/voice-themes").WithTags("Continual improvement").RequireTenant();
        themes.MapGet("/", ListAsync).WithName("ListVoiceThemes")
            .WithSummary("Customer voice themes, largest first: status Open (default), Dismissed or Merged. Each has its title and description in English and Arabic and how many complaints and suggestions it holds. Needs improvement.read.")
            .RequirePermission(Permissions.ImprovementRead).Produces<PageResult<VoiceThemeResponse>>();
        themes.MapGet("/trends", TrendsAsync).WithName("GetVoiceThemeTrends")
            .WithSummary("Open themes with their records month by month and per service, channel and the requester's department for a period (from, to: dates; the last 12 months by default, at most 2 years), records counted by when they were sent. Needs improvement.read.")
            .RequirePermission(Permissions.ImprovementRead).Produces<VoiceThemeTrends>().ProducesValidationProblem();
        themes.MapGet("/{id:guid}", GetAsync).WithName("GetVoiceTheme")
            .WithSummary("One theme with its trend over the last 12 months, the improvement items made from it and, for holders of voice.read, its complaints and suggestions. Returns an ETag. Needs improvement.read.")
            .RequirePermission(Permissions.ImprovementRead).Produces<VoiceThemeDetail>();
        themes.MapPatch("/{id:guid}", RenameAsync).WithName("RenameVoiceTheme")
            .WithSummary("Rename a theme or change its description in English and Arabic; the AI never renames it afterwards. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<VoiceThemeDetail>().ProducesValidationProblem();
        themes.MapPost("/{id:guid}/merge", MergeAsync).WithName("MergeVoiceTheme")
            .WithSummary("Merge this open theme into another open one: its records move there and it is kept as Merged. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<VoiceThemeDetail>().ProducesValidationProblem();
        themes.MapPost("/{id:guid}/split", SplitAsync).WithName("SplitVoiceTheme")
            .WithSummary("Move chosen records of an open theme into a new theme with a title given by the person. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<VoiceThemeDetail>(StatusCodes.Status201Created).ProducesValidationProblem();
        themes.MapPost("/{id:guid}/dismiss", DismissAsync).WithName("DismissVoiceTheme")
            .WithSummary("Dismiss an open theme with a reason; its records are not grouped into a theme again. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<VoiceThemeDetail>().ProducesValidationProblem();
        themes.MapPost("/detect", DetectAsync).WithName("DetectVoiceThemes")
            .WithSummary("Look for themes now instead of waiting for the weekly run. 409 while a run is going on. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<VoiceThemeRun>();

        var settings = group.MapGroup("/settings/improvement/themes").WithTags("Settings").RequireTenant();
        settings.MapGet("/", SettingsAsync).WithName("GetVoiceThemeSettings")
            .WithSummary("Customer voice theme settings (on, 30–180 days, fewest records) and whether the AI feature voiceThemes can be used. Needs improvement.manage.")
            .RequirePermission(Permissions.ImprovementManage).Produces<VoiceThemeSettingsResponse>();
        settings.MapPut("/", UpdateSettingsAsync).WithName("UpdateVoiceThemeSettings")
            .WithSummary("Change the customer voice theme settings. Needs improvement.manage; audited.")
            .RequirePermission(Permissions.ImprovementManage).Produces<VoiceThemeSettingsResponse>().ProducesValidationProblem();
        return group;
    }

    internal static async Task<IResult> ListAsync([AsParameters] PageQuery page, VoiceThemeStatus? status, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var wanted = status is null or VoiceThemeStatus.NotConfirmed ? VoiceThemeStatus.Open : status.Value;
        var query = db.VoiceThemes.AsNoTracking().Where(t => t.Status == wanted);
        var ordered = wanted == VoiceThemeStatus.Open ? query.OrderByDescending(t => t.RecordCount).ThenByDescending(t => t.WindowEnd) : query.OrderByDescending(t => t.DecidedAt).ThenByDescending(t => t.Id);
        var total = await ordered.LongCountAsync(cancellationToken);
        var rows = await ordered.Skip(page.Skip).Take(page.Size).ToListAsync(cancellationToken);
        return TypedResults.Ok(new PageResult<VoiceThemeResponse>(await ResponsesAsync(db, rows, cancellationToken), page.Number, page.Size, total));
    }

    internal static async Task<IResult> GetAsync(Guid id, HttpContext http, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        var theme = await db.VoiceThemes.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id && t.Status != VoiceThemeStatus.NotConfirmed, cancellationToken);
        if (theme is null)
        {
            return NotFound();
        }

        FormsCommon.SetETag(http, theme.Version);
        return TypedResults.Ok(await DetailAsync(db, user, theme, cancellationToken));
    }

    internal static async Task<IResult> RenameAsync(
        Guid id, RenameVoiceThemeRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (theme, problem) = await LoadOpenAsync(http, db, id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var title = ImprovementText.Clean(request.Title, VoiceTheme.TitleMaxLength);
        var description = request.Description is null ? theme!.Description : ImprovementText.Clean(request.Description, VoiceTheme.TextMaxLength);
        if (request.Title is not null && title is not { HasAnyValue: true })
        {
            return UserEndpoints.Validation("title", $"Give a title in English or Arabic, up to {VoiceTheme.TitleMaxLength} characters.");
        }

        if (description is null)
        {
            return UserEndpoints.Validation("description", $"A description is at most {VoiceTheme.TextMaxLength} characters in each language.");
        }

        theme!.Title = title ?? theme.Title;
        theme.Description = description;
        theme.EditedById = user.Account!.Id;
        theme.UpdatedAt = DateTimeOffset.UtcNow;
        VoiceThemeDetector.Audit(audit, theme, "improvement.theme.renamed");
        return await SaveAsync(http, db, user, theme, cancellationToken);
    }

    internal static async Task<IResult> MergeAsync(
        Guid id, MergeVoiceThemeRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (theme, problem) = await LoadOpenAsync(http, db, id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var into = request.IntoId is { } target && target != id
            ? await db.VoiceThemes.SingleOrDefaultAsync(t => t.Id == target && t.Status == VoiceThemeStatus.Open, cancellationToken)
            : null;
        if (into is null)
        {
            return UserEndpoints.Validation("intoId", "Choose another open theme to merge into.");
        }

        var now = DateTimeOffset.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var moved = await db.VoiceThemeRecords.Where(r => r.ThemeId == id).ExecuteUpdateAsync(r => r.SetProperty(x => x.ThemeId, into.Id), cancellationToken);
        into.RecordCount = await db.VoiceThemeRecords.CountAsync(r => r.ThemeId == into.Id, cancellationToken);
        into.WindowStart = into.WindowStart < theme!.WindowStart ? into.WindowStart : theme.WindowStart;
        into.WindowEnd = into.WindowEnd > theme.WindowEnd ? into.WindowEnd : theme.WindowEnd;
        into.UpdatedAt = now;
        theme.Status = VoiceThemeStatus.Merged;
        theme.MergedIntoId = into.Id;
        theme.RecordCount = 0;
        theme.DecidedById = user.Account!.Id;
        theme.DecidedAt = now;
        theme.UpdatedAt = now;
        await db.ImprovementItems.Where(i => i.ThemeId == id).ExecuteUpdateAsync(i => i.SetProperty(x => x.ThemeId, into.Id), cancellationToken);
        VoiceThemeDetector.Audit(audit, theme, "improvement.theme.merged", new Dictionary<string, object?>(StringComparer.Ordinal) { ["intoId"] = into.Id, ["moved"] = moved });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FormsCommon.VersionMismatch();
        }

        await transaction.CommitAsync(cancellationToken);
        var saved = await db.VoiceThemes.AsNoTracking().SingleAsync(t => t.Id == into.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok(await DetailAsync(db, user, saved, cancellationToken));
    }

    internal static async Task<IResult> SplitAsync(
        Guid id, SplitVoiceThemeRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (theme, problem) = await LoadOpenAsync(http, db, id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var title = ImprovementText.Clean(request.Title, VoiceTheme.TitleMaxLength);
        if (title is not { HasAnyValue: true })
        {
            return UserEndpoints.Validation("title", $"Give the new theme a title in English or Arabic, up to {VoiceTheme.TitleMaxLength} characters.");
        }

        var wanted = (request.TicketIds ?? []).Distinct().ToList();
        var records = await db.VoiceThemeRecords.Where(r => r.ThemeId == id && wanted.Contains(r.TicketId)).ToListAsync(cancellationToken);
        var remaining = await db.VoiceThemeRecords.CountAsync(r => r.ThemeId == id, cancellationToken) - records.Count;
        if (records.Count == 0 || records.Count != wanted.Count || remaining < 1)
        {
            return UserEndpoints.Validation("ticketIds", "Choose some, but not all, of the theme's records.");
        }

        var dates = await db.Tickets.AsNoTracking().Where(t => wanted.Contains(t.Id)).Select(t => t.CreatedAt).ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var created = new VoiceTheme
        {
            ClientId = theme!.ClientId,
            Title = title,
            Description = ImprovementText.Clean(request.Description, VoiceTheme.TextMaxLength) ?? new LocalizedText(null, null),
            RecordCount = records.Count,
            WindowStart = dates.Min(),
            WindowEnd = dates.Max(),
            EditedById = user.Account!.Id,
        };
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.VoiceThemes.Add(created);
        await db.SaveChangesAsync(cancellationToken);
        await db.VoiceThemeRecords.Where(r => r.ThemeId == id && wanted.Contains(r.TicketId))
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.ThemeId, created.Id).SetProperty(x => x.AddedAt, now), cancellationToken);
        theme!.RecordCount = remaining;
        theme.UpdatedAt = now;
        VoiceThemeDetector.Audit(audit, created, "improvement.theme.split", new Dictionary<string, object?>(StringComparer.Ordinal) { ["fromId"] = id });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FormsCommon.VersionMismatch();
        }

        await transaction.CommitAsync(cancellationToken);
        var saved = await db.VoiceThemes.AsNoTracking().SingleAsync(t => t.Id == created.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/voice-themes/{saved.Id}", await DetailAsync(db, user, saved, cancellationToken));
    }

    internal static async Task<IResult> DismissAsync(
        Guid id, DismissVoiceThemeRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (theme, problem) = await LoadOpenAsync(http, db, id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (request.Reason?.Trim() is not { Length: > 0 } reason)
        {
            return UserEndpoints.Validation("reason", "Give the reason for dismissing the theme.");
        }

        var now = DateTimeOffset.UtcNow;
        theme!.Status = VoiceThemeStatus.Dismissed;
        theme.DismissReason = reason;
        theme.DecidedById = user.Account!.Id;
        theme.DecidedAt = now;
        theme.UpdatedAt = now;
        VoiceThemeDetector.Audit(audit, theme, "improvement.theme.dismissed", new Dictionary<string, object?>(StringComparer.Ordinal) { ["reasonLength"] = reason.Length });
        return await SaveAsync(http, db, user, theme, cancellationToken);
    }

    internal static async Task<IResult> DetectAsync(
        ITenantContext tenant, VoiceThemeJobs jobs, IAuditLog audit, ZelvoDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        audit.Add(AuditCategory.Admin, "improvement.themes.requested", "tenant", tenant.TenantId!.Value.ToString());
        await db.SaveChangesAsync(cancellationToken);
        var run = await jobs.RunTenantAsync(tenant.TenantId.Value, tenant.Slug!, time.GetUtcNow(), cancellationToken);
        return run is null
            ? ApiProblem.Create(StatusCodes.Status409Conflict, "themes-running", "Zelvo is already looking for themes. Try again in a minute.")
            : TypedResults.Ok(run);
    }

    internal static async Task<IResult> TrendsAsync(DateOnly? from, DateOnly? to, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        // The 12 months up to the period's last day (not the day after it, which on a month's last day is the next month).
        var last = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var end = last.AddDays(1);
        var start = from ?? new DateOnly(last.Year, last.Month, 1).AddMonths(-11);
        if (start >= end || end.DayNumber - start.DayNumber > 731)
        {
            return UserEndpoints.Validation("from", "Give a period of at most 731 days with from before to.");
        }

        return TypedResults.Ok(await BuildTrendsAsync(db, null, Instant(start), Instant(end), cancellationToken));
    }

    internal static async Task<IResult> SettingsAsync(TenantSettingsStore store, IAiGateway gateway, CancellationToken cancellationToken) =>
        TypedResults.Ok(await SettingsResponseAsync(store, gateway, cancellationToken));

    internal static async Task<Results<Ok<VoiceThemeSettingsResponse>, ValidationProblem>> UpdateSettingsAsync(
        UpdateVoiceThemeSettingsRequest request, TenantSettingsStore store, IAiGateway gateway, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(VoiceThemeDetector.Settings, cancellationToken);
        var value = new VoiceThemeSettingsValue(request.Enabled ?? current.Enabled, request.WindowDays ?? current.WindowDays, request.MinimumRecords ?? current.MinimumRecords);
        if (!value.IsValid())
        {
            return UserEndpoints.Validation("themes", "Compare complaints and suggestions over 30–180 days with at least 3–100 records for a theme.");
        }

        await store.SetAsync(VoiceThemeDetector.Settings, value, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await SettingsResponseAsync(store, gateway, cancellationToken));
    }

    private static async Task<VoiceThemeSettingsResponse> SettingsResponseAsync(TenantSettingsStore store, IAiGateway gateway, CancellationToken cancellationToken)
    {
        var value = await store.GetAsync(VoiceThemeDetector.Settings, cancellationToken);
        var ai = (await gateway.AvailabilityAsync(cancellationToken)).FirstOrDefault(a => a.Feature == AiFeatures.VoiceThemes);
        return new VoiceThemeSettingsResponse(value.Enabled, value.WindowDays, value.MinimumRecords, ai is { Available: true }, ai is { Available: true } ? null : ai?.Reason ?? "ai-off");
    }

    private static async Task<(VoiceTheme? Theme, IResult? Problem)> LoadOpenAsync(HttpContext http, ZelvoDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var theme = await db.VoiceThemes.SingleOrDefaultAsync(t => t.Id == id && t.Status != VoiceThemeStatus.NotConfirmed, cancellationToken);
        if (theme is null)
        {
            return (null, NotFound());
        }

        if (http.Request.Headers.IfMatch.Count > 0 && !FormsCommon.Matches(http, theme.Version))
        {
            return (null, FormsCommon.VersionMismatch());
        }

        return theme.Status != VoiceThemeStatus.Open
            ? (null, ApiProblem.Create(StatusCodes.Status409Conflict, "theme-not-open", "This theme was dismissed or merged."))
            : (theme, null);
    }

    private static async Task<IResult> SaveAsync(HttpContext http, ZelvoDbContext db, CurrentUser user, VoiceTheme theme, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FormsCommon.VersionMismatch();
        }

        var saved = await db.VoiceThemes.AsNoTracking().SingleAsync(t => t.Id == theme.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok(await DetailAsync(db, user, saved, cancellationToken));
    }

    private static ProblemHttpResult NotFound() => FormsCommon.NotFound("voice-theme");

    private static DateTimeOffset Instant(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    internal static async Task<List<VoiceThemeResponse>> ResponsesAsync(ZelvoDbContext db, IReadOnlyList<VoiceTheme> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var counts = await db.VoiceThemeRecords.AsNoTracking().Where(r => ids.Contains(r.ThemeId))
            .Join(db.Tickets.AsNoTracking(), r => r.TicketId, t => t.Id, (r, t) => new { r.ThemeId, t.Type })
            .GroupBy(x => new { x.ThemeId, x.Type }).Select(g => new { g.Key.ThemeId, g.Key.Type, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var names = await IncidentEndpoints.Names(db, rows.Select(r => r.DecidedById ?? Guid.Empty), cancellationToken);
        return [.. rows.Select(t => new VoiceThemeResponse(
            t.Id, t.Status, LocalizedTextDto.From(t.Title), LocalizedTextDto.From(t.Description), t.Confidence, t.RecordCount,
            counts.Where(c => c.ThemeId == t.Id && c.Type == TicketType.Complaint).Sum(c => c.Count),
            counts.Where(c => c.ThemeId == t.Id && c.Type == TicketType.Suggestion).Sum(c => c.Count),
            t.WindowStart, t.WindowEnd, t.EditedById is not null, t.MergedIntoId, t.DismissReason,
            t.DecidedById is { } by ? new PersonResponse(by, names.GetValueOrDefault(by)) : null, t.DecidedAt,
            $"\"{t.Version}\"", t.CreatedAt, t.UpdatedAt))];
    }

    private static async Task<VoiceThemeDetail> DetailAsync(ZelvoDbContext db, CurrentUser user, VoiceTheme theme, CancellationToken cancellationToken)
    {
        var response = (await ResponsesAsync(db, [theme], cancellationToken)).Single();
        IReadOnlyList<VoiceThemeRecordResponse>? records = null;
        if (user.Has(Permissions.VoiceRead))
        {
            records = await db.VoiceThemeRecords.AsNoTracking().Where(r => r.ThemeId == theme.Id)
                .Join(db.Tickets.AsNoTracking(), r => r.TicketId, t => t.Id, (r, t) => new { r.AddedAt, t.Id, t.Number, t.Type, t.Title, t.State, t.Channel, t.CreatedAt, Review = t.Voice!.Review, t.Voice.Anonymous })
                .OrderByDescending(x => x.CreatedAt).Take(VoiceTheme.MaxRecords)
                .Select(x => new VoiceThemeRecordResponse(x.Id, x.Number, x.Type, x.Title, x.State, x.Channel, x.Review, x.Anonymous, x.CreatedAt, x.AddedAt))
                .ToListAsync(cancellationToken);
        }

        var items = await db.ImprovementItems.AsNoTracking().Where(i => i.ThemeId == theme.Id).OrderByDescending(i => i.CreatedAt)
            .Select(i => new ImprovementItemRef(i.Id, i.Number, LocalizedTextDto.From(i.Title), i.Status)).ToListAsync(cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
        var trend = (await BuildTrendsAsync(db, theme.Id, Instant(start), Instant(today.AddDays(1)), cancellationToken)).Themes is [var first, ..] ? first : null;
        return new VoiceThemeDetail(response, records, items, trend);
    }

    /// <summary>
    /// Records of open themes (or of one theme) sent in [from, to): month by month and per service,
    /// channel and the requester's department (GOV-3), largest themes first, at most 20.
    /// </summary>
    internal static async Task<VoiceThemeTrends> BuildTrendsAsync(ZelvoDbContext db, Guid? themeId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var themes = themeId is { } only
            ? await db.VoiceThemes.AsNoTracking().Where(t => t.Id == only).ToListAsync(cancellationToken)
            : await db.VoiceThemes.AsNoTracking().Where(t => t.Status == VoiceThemeStatus.Open).OrderByDescending(t => t.RecordCount).Take(20).ToListAsync(cancellationToken);
        var ids = themes.Select(t => t.Id).ToList();
        var rows = await db.VoiceThemeRecords.AsNoTracking().Where(r => ids.Contains(r.ThemeId))
            .Join(db.Tickets.AsNoTracking().Where(t => t.CreatedAt >= from && t.CreatedAt < to), r => r.TicketId, t => t.Id,
                (r, t) => new { r.ThemeId, t.Type, t.Channel, t.CreatedAt, ServiceId = t.Voice!.ServiceId, t.Requester!.DepartmentId })
            .ToListAsync(cancellationToken);
        var serviceIds = rows.Select(r => r.ServiceId).OfType<Guid>().Distinct().ToList();
        var services = await db.CatalogServices.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var departmentIds = rows.Select(r => r.DepartmentId).OfType<Guid>().Distinct().ToList();
        var departments = await db.Departments.AsNoTracking().Where(d => departmentIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken);
        var months = new List<string>();
        for (var month = new DateTimeOffset(from.Year, from.Month, 1, 0, 0, 0, TimeSpan.Zero); month < to; month = month.AddMonths(1))
        {
            months.Add(month.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        }

        var responses = themes.Select(theme =>
        {
            var mine = rows.Where(r => r.ThemeId == theme.Id).ToList();
            return new VoiceThemeTrend(
                theme.Id, LocalizedTextDto.From(theme.Title), mine.Count,
                mine.Count(r => r.Type == TicketType.Complaint), mine.Count(r => r.Type == TicketType.Suggestion),
                [.. months.Select(m => new ThemeMonth(m, mine.Count(r => r.CreatedAt.ToString("yyyy-MM", CultureInfo.InvariantCulture) == m)))],
                [.. mine.GroupBy(r => r.ServiceId).Select(g => new ThemeNamedCount(g.Key, g.Key is { } s && services.TryGetValue(s, out var n) ? LocalizedTextDto.From(n) : null, g.Count()))
                    .OrderByDescending(c => c.Count).Take(10)],
                [.. mine.GroupBy(r => r.Channel).Select(g => new ThemeKeyCount(g.Key.ToString(), g.Count())).OrderByDescending(c => c.Count)],
                [.. mine.GroupBy(r => r.DepartmentId).Select(g => new ThemeNamedCount(g.Key, g.Key is { } d && departments.TryGetValue(d, out var n) ? LocalizedTextDto.From(n) : null, g.Count()))
                    .OrderByDescending(c => c.Count).Take(10)]);
        }).OrderByDescending(t => t.Records).ToList();
        return new VoiceThemeTrends(from, to, months, responses);
    }
}

/// <summary>Cleaning bilingual input of continual improvement.</summary>
internal static class ImprovementText
{
    /// <summary>Trimmed values, or null when one is longer than <paramref name="max"/>.</summary>
    public static LocalizedText? Clean(LocalizedTextInput? input, int max)
    {
        var en = string.IsNullOrWhiteSpace(input?.En) ? null : input.En.Trim();
        var ar = string.IsNullOrWhiteSpace(input?.Ar) ? null : input.Ar.Trim();
        return en?.Length > max || ar?.Length > max ? null : new LocalizedText(en, ar);
    }

    /// <summary>The text in <paramref name="language"/>, else the other language.</summary>
    public static string? In(LocalizedText text, string language) => text.GetOrFallback(language);
}

/// <summary>A customer voice theme (task P2).</summary>
/// <param name="Id">Id.</param>
/// <param name="Status">Open, Dismissed or Merged.</param>
/// <param name="Title">Title in English and Arabic.</param>
/// <param name="Description">What customers say, in English and Arabic.</param>
/// <param name="Confidence">How sure the AI was.</param>
/// <param name="RecordCount">Complaints and suggestions in it.</param>
/// <param name="Complaints">Complaints in it.</param>
/// <param name="Suggestions">Suggestions in it.</param>
/// <param name="WindowStart">When the earliest was sent.</param>
/// <param name="WindowEnd">When the latest was sent.</param>
/// <param name="EditedByPerson">A person renamed it (the AI no longer does).</param>
/// <param name="MergedIntoId">The theme it was merged into.</param>
/// <param name="DismissReason">Why it was dismissed.</param>
/// <param name="DecidedBy">Who dismissed or merged it.</param>
/// <param name="DecidedAt">When.</param>
/// <param name="Etag">Send as If-Match when changing it.</param>
/// <param name="CreatedAt">When it was found.</param>
/// <param name="UpdatedAt">When it last changed.</param>
internal sealed record VoiceThemeResponse(
    Guid Id, VoiceThemeStatus Status, LocalizedTextDto Title, LocalizedTextDto Description, int? Confidence, int RecordCount, int Complaints, int Suggestions,
    DateTimeOffset WindowStart, DateTimeOffset WindowEnd, bool EditedByPerson, Guid? MergedIntoId, string? DismissReason, PersonResponse? DecidedBy,
    DateTimeOffset? DecidedAt, string Etag, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>A complaint or suggestion of a theme.</summary>
internal sealed record VoiceThemeRecordResponse(
    Guid Id, string Number, TicketType Type, string Title, TicketState State, TicketChannel Channel, SuggestionReview? Review, bool Anonymous,
    DateTimeOffset CreatedAt, DateTimeOffset AddedAt);

/// <summary>An improvement item named elsewhere.</summary>
internal sealed record ImprovementItemRef(Guid Id, string Number, LocalizedTextDto Title, ImprovementStatus Status);

/// <summary>A theme with its records (for holders of voice.read), its improvement items and its trend.</summary>
internal sealed record VoiceThemeDetail(
    VoiceThemeResponse Theme, IReadOnlyList<VoiceThemeRecordResponse>? Records, IReadOnlyList<ImprovementItemRef> Items, VoiceThemeTrend? Trend);

/// <summary>Records of a month (<c>yyyy-MM</c>).</summary>
internal sealed record ThemeMonth(string Month, int Count);

/// <summary>Records per named thing (service, department); name null when there is none.</summary>
internal sealed record ThemeNamedCount(Guid? Id, LocalizedTextDto? Name, int Count);

/// <summary>Records per key (channel).</summary>
internal sealed record ThemeKeyCount(string Key, int Count);

/// <summary>A theme's records in the period.</summary>
internal sealed record VoiceThemeTrend(
    Guid Id, LocalizedTextDto Title, int Records, int Complaints, int Suggestions, IReadOnlyList<ThemeMonth> Months,
    IReadOnlyList<ThemeNamedCount> ByService, IReadOnlyList<ThemeKeyCount> ByChannel, IReadOnlyList<ThemeNamedCount> ByDepartment);

/// <summary>Open themes' trends over a period (GOV-3).</summary>
internal sealed record VoiceThemeTrends(DateTimeOffset From, DateTimeOffset To, IReadOnlyList<string> Months, IReadOnlyList<VoiceThemeTrend> Themes);

/// <summary>Theme settings with whether the AI feature can be used.</summary>
internal sealed record VoiceThemeSettingsResponse(bool Enabled, int WindowDays, int MinimumRecords, bool AiAvailable, string? AiReason);

/// <summary>Renaming a theme.</summary>
public sealed class RenameVoiceThemeRequest
{
    /// <summary>Title in English and/or Arabic.</summary>
    public LocalizedTextInput? Title { get; init; }

    /// <summary>Description in English and/or Arabic.</summary>
    public LocalizedTextInput? Description { get; init; }
}

/// <summary>Merging a theme into another.</summary>
public sealed class MergeVoiceThemeRequest
{
    /// <summary>The open theme that keeps the records.</summary>
    [Required]
    public Guid? IntoId { get; init; }
}

/// <summary>Splitting records off into a new theme.</summary>
public sealed class SplitVoiceThemeRequest
{
    /// <summary>The records that move.</summary>
    [Required]
    [MaxLength(VoiceTheme.MaxRecords)]
    public IReadOnlyList<Guid>? TicketIds { get; init; }

    /// <summary>The new theme's title.</summary>
    [Required]
    public LocalizedTextInput? Title { get; init; }

    /// <summary>The new theme's description.</summary>
    public LocalizedTextInput? Description { get; init; }
}

/// <summary>Dismissing a theme.</summary>
public sealed class DismissVoiceThemeRequest
{
    /// <summary>Why; kept with the theme.</summary>
    [StringLength(VoiceTheme.TextMaxLength)]
    public string? Reason { get; init; }
}

/// <summary>Changes to the theme settings.</summary>
public sealed class UpdateVoiceThemeSettingsRequest
{
    /// <summary>Look for themes.</summary>
    public bool? Enabled { get; init; }

    /// <summary>Days compared, 30–180.</summary>
    public int? WindowDays { get; init; }

    /// <summary>Fewest records for a theme, 3–100.</summary>
    public int? MinimumRecords { get; init; }
}
