using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Incidents;
using Zelvo.Api.Integrations;
using Zelvo.Api.Integrations.Bulk;
using Zelvo.Api.ServiceDesk;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Branding;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Data.Voice;
using Zelvo.Licensing;
using Zelvo.Search;
using Zelvo.Tickets;
using Zelvo.Tickets.Reports;
using Zelvo.Tickets.Sla;

namespace Zelvo.Api.Improvement;

/// <summary>
/// The continual improvement register (module 25, task P2; ISO/IEC 20000-1 clause 10; product
/// owner decision 18): items numbered <c>CSI-000123</c> from themes, suggestions, complaints,
/// problems, reviews, surveys or by hand, with owner, target date, status, benefit expected and
/// achieved, and linked records. When an item is done, or a change linked to it closes as
/// successful, its suggestions are implemented and their submitters told (C6's own notification).
/// </summary>
internal static class ImprovementEndpoints
{
    /// <summary>Allowed status moves (decision 18).</summary>
    public static IReadOnlyDictionary<ImprovementStatus, ImprovementStatus[]> Moves { get; } = new Dictionary<ImprovementStatus, ImprovementStatus[]>
    {
        [ImprovementStatus.Proposed] = [ImprovementStatus.Approved, ImprovementStatus.Rejected],
        [ImprovementStatus.Approved] = [ImprovementStatus.InProgress, ImprovementStatus.Done, ImprovementStatus.Rejected],
        [ImprovementStatus.InProgress] = [ImprovementStatus.Done, ImprovementStatus.Rejected],
        [ImprovementStatus.Done] = [ImprovementStatus.InProgress],
        [ImprovementStatus.Rejected] = [ImprovementStatus.Proposed],
    };

    public static RouteGroupBuilder MapImprovementEndpoints(this RouteGroupBuilder group)
    {
        var items = group.MapGroup("/improvement-items").WithTags("Continual improvement").RequireTenant();
        items.MapGet("/", ListAsync).WithName("ListImprovementItems")
            .WithSummary("The continual improvement register, newest first: filter by status, source, owner (ownerId), theme (themeId), a linked record (ticketId) or words of the number or title (q). Needs improvement.read.")
            .RequirePermission(Permissions.ImprovementRead).Produces<PageResult<ImprovementItemResponse>>();
        items.MapGet("/export", ExportTableAsync).WithName("ExportImprovementRegister")
            .WithSummary("The whole register as CSV (UTF-8 with BOM) or Excel (format=csv|xlsx; csv by default), as ISO/IEC 20000 evidence; cells that look like formulas are neutralised. Needs improvement.read; audited.")
            .RequirePermission(Permissions.ImprovementRead).Produces<string>(contentType: "text/csv");
        items.MapPost("/exports", ExportPdfAsync).WithName("ExportImprovementRegisterPdf")
            .WithSummary("Asks for a branded PDF of the register in en or ar (language; the caller's by default), made by the worker; poll GET /exports/{id}. Needs improvement.read and a person; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementRead).Produces(StatusCodes.Status202Accepted);
        items.MapGet("/{id:guid}", GetAsync).WithName("GetImprovementItem")
            .WithSummary("One improvement item with its linked records and the statuses it can move to. Returns an ETag. Needs improvement.read.")
            .RequirePermission(Permissions.ImprovementRead).Produces<ImprovementItemResponse>();
        items.MapPost("/", CreateAsync).WithName("CreateImprovementItem")
            .WithSummary("Add an item to the register (status Proposed). From a theme (themeId) its complaints and suggestions are linked; ticketIds link other records. Needs improvement.manage and a person; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<ImprovementItemResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        items.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateImprovementItem")
            .WithSummary("Change an item's title, description, owner, owner group, target date or benefits (only what is sent). Send If-Match. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<ImprovementItemResponse>().ProducesValidationProblem();
        items.MapPost("/{id:guid}/transitions", TransitionAsync).WithName("ChangeImprovementItemStatus")
            .WithSummary("Move an item: Proposed → Approved or Rejected; Approved → In progress, Done or Rejected; In progress → Done or Rejected; Done → In progress; Rejected → Proposed. Rejecting needs a reason. Done implements the linked suggestions and tells their submitters. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<ImprovementItemResponse>().ProducesValidationProblem();
        items.MapPost("/{id:guid}/links", LinkAsync).WithName("LinkImprovementItem")
            .WithSummary("Link a record (by ticketId or number): the suggestions and complaints it answers, problems and the changes that deliver it. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<ImprovementItemResponse>().ProducesValidationProblem();
        items.MapDelete("/{id:guid}/links/{ticketId:guid}", UnlinkAsync).WithName("UnlinkImprovementItem")
            .WithSummary("Remove a linked record. Needs improvement.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.ImprovementManage).Produces<ImprovementItemResponse>();
        return group;
    }

    internal static async Task<IResult> ListAsync(
        [AsParameters] PageQuery page, ImprovementStatus? status, ImprovementSource? source, Guid? ownerId, Guid? themeId, Guid? ticketId, string? q,
        ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var query = db.ImprovementItems.AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(i => i.Status == s);
        }

        if (source is { } so)
        {
            query = query.Where(i => i.Source == so);
        }

        if (ownerId is { } owner)
        {
            query = query.Where(i => i.OwnerId == owner);
        }

        if (themeId is { } theme)
        {
            query = query.Where(i => i.ThemeId == theme);
        }

        if (ticketId is { } ticket)
        {
            query = query.Where(i => db.ImprovementItemTickets.Any(l => l.ItemId == i.Id && l.TicketId == ticket));
        }

        if (q?.Trim() is { Length: > 0 } text)
        {
            var pattern = $"%{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
            query = query.Where(i => EF.Functions.ILike(i.Number, pattern) || EF.Functions.ILike(i.Title.En ?? "", pattern) || EF.Functions.ILike(i.Title.Ar ?? "", pattern));
        }

        var ordered = query.OrderByDescending(i => i.Sequence);
        var total = await ordered.LongCountAsync(cancellationToken);
        var rows = await ordered.Skip(page.Skip).Take(page.Size).ToListAsync(cancellationToken);
        return TypedResults.Ok(new PageResult<ImprovementItemResponse>(await ResponsesAsync(db, rows, withLinks: false, cancellationToken), page.Number, page.Size, total));
    }

    internal static async Task<IResult> GetAsync(Guid id, HttpContext http, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var item = await db.ImprovementItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (item is null)
        {
            return NotFound();
        }

        FormsCommon.SetETag(http, item.Version);
        return TypedResults.Ok((await ResponsesAsync(db, [item], withLinks: true, cancellationToken)).Single());
    }

    internal static async Task<IResult> CreateAsync(
        CreateImprovementItemRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, TenantSettingsStore settings,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        var title = ImprovementText.Clean(request.Title, ImprovementItem.TitleMaxLength);
        if (title is not { HasAnyValue: true })
        {
            return UserEndpoints.Validation("title", $"Give a title in English or Arabic, up to {ImprovementItem.TitleMaxLength} characters.");
        }

        var description = ImprovementText.Clean(request.Description, ImprovementItem.DescriptionMaxLength) ?? new LocalizedText(null, null);
        var expected = ImprovementText.Clean(request.BenefitExpected, ImprovementItem.TextMaxLength) ?? new LocalizedText(null, null);
        if (await CheckOwnersAsync(db, request.OwnerId, request.OwnerGroupId, cancellationToken) is { } ownerProblem)
        {
            return ownerProblem;
        }

        VoiceTheme? theme = null;
        if (request.ThemeId is { } themeId)
        {
            theme = await db.VoiceThemes.AsNoTracking().SingleOrDefaultAsync(t => t.Id == themeId && t.Status == VoiceThemeStatus.Open, cancellationToken);
            if (theme is null)
            {
                return UserEndpoints.Validation("themeId", "Choose an open customer voice theme.");
            }
        }

        var ticketIds = (request.TicketIds ?? []).Distinct().ToList();
        if (theme is not null)
        {
            ticketIds.AddRange(await db.VoiceThemeRecords.AsNoTracking().Where(r => r.ThemeId == theme.Id).Select(r => r.TicketId).ToListAsync(cancellationToken));
            ticketIds = [.. ticketIds.Distinct()];
        }

        if (ticketIds.Count > ImprovementItem.MaxLinks)
        {
            ticketIds = [.. ticketIds.Take(ImprovementItem.MaxLinks)];
        }

        var found = await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id)).Select(t => new { t.Id, t.Type }).ToListAsync(cancellationToken);
        if (found.Count != ticketIds.Count)
        {
            return UserEndpoints.Validation("ticketIds", "Choose records that exist.");
        }

        await Data.Clients.ClientAccessRules.FollowAsync(tenant, db, ticketIds, [], cancellationToken);
        var source = request.Source ?? (theme is not null ? ImprovementSource.Theme : SourceOf(found.Select(f => f.Type)));
        var prefix = (await settings.GetAsync(ImprovementSettings.Register, cancellationToken)).NumberPrefix;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var sequence = (await db.Database.SqlQuery<long>($"""
            INSERT INTO improvement_number_sequences (tenant_id, last_value) VALUES ({tenant.TenantId!.Value}, 1)
            ON CONFLICT (tenant_id) DO UPDATE SET last_value = improvement_number_sequences.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(cancellationToken)).Single();
        var now = DateTimeOffset.UtcNow;
        var item = new ImprovementItem
        {
            Number = TicketNumbers.Format(prefix, sequence),
            Sequence = sequence,
            Title = title,
            Description = description,
            Source = source,
            ThemeId = theme?.Id,
            OwnerId = request.OwnerId,
            OwnerGroupId = request.OwnerGroupId,
            TargetDate = request.TargetDate,
            BenefitExpected = expected,
            CreatedById = user.Account!.Id,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.ImprovementItems.Add(item);
        foreach (var ticketId in ticketIds)
        {
            db.ImprovementItemTickets.Add(new ImprovementItemTicket { ItemId = item.Id, TicketId = ticketId, LinkedById = user.Account.Id, LinkedAt = now });
        }

        audit.Add(AuditCategory.Change, "improvement.item.created", "improvement_item", item.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = item.Number, ["source"] = source.ToString(), ["themeId"] = theme?.Id, ["links"] = ticketIds.Count });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var saved = await db.ImprovementItems.AsNoTracking().SingleAsync(i => i.Id == item.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/improvement-items/{saved.Id}", (await ResponsesAsync(db, [saved], withLinks: true, cancellationToken)).Single());
    }

    internal static async Task<IResult> UpdateAsync(
        Guid id, UpdateImprovementItemRequest request, HttpContext http, ZelvoDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (item, problem) = await LoadAsync(http, db, id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (request.Title is not null)
        {
            var title = ImprovementText.Clean(request.Title, ImprovementItem.TitleMaxLength);
            if (title is not { HasAnyValue: true })
            {
                return UserEndpoints.Validation("title", $"Give a title in English or Arabic, up to {ImprovementItem.TitleMaxLength} characters.");
            }

            item!.Title = title;
        }

        if (request.Description is not null)
        {
            item!.Description = ImprovementText.Clean(request.Description, ImprovementItem.DescriptionMaxLength) ?? item.Description;
        }

        if (request.BenefitExpected is not null)
        {
            item!.BenefitExpected = ImprovementText.Clean(request.BenefitExpected, ImprovementItem.TextMaxLength) ?? item.BenefitExpected;
        }

        if (request.BenefitAchieved is not null)
        {
            item!.BenefitAchieved = ImprovementText.Clean(request.BenefitAchieved, ImprovementItem.TextMaxLength) ?? item.BenefitAchieved;
        }

        var ownerId = request.ClearOwner ? null : request.OwnerId ?? item!.OwnerId;
        var groupId = request.ClearOwnerGroup ? null : request.OwnerGroupId ?? item!.OwnerGroupId;
        if (await CheckOwnersAsync(db, ownerId == item!.OwnerId ? null : ownerId, groupId == item.OwnerGroupId ? null : groupId, cancellationToken) is { } ownerProblem)
        {
            return ownerProblem;
        }

        item.OwnerId = ownerId;
        item.OwnerGroupId = groupId;
        item.TargetDate = request.ClearTargetDate ? null : request.TargetDate ?? item.TargetDate;
        item.UpdatedAt = DateTimeOffset.UtcNow;
        return await SaveAsync(http, db, item, cancellationToken);
    }

    internal static async Task<IResult> TransitionAsync(
        Guid id, ImprovementTransitionRequest request, HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, ISearchIndexer indexer,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        var (item, problem) = await LoadAsync(http, db, id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var to = request.Status!.Value;
        if (!Moves[item!.Status].Contains(to))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "status-not-allowed", $"An item that is {item.Status} cannot move to {to}.");
        }

        var reason = request.Reason?.Trim();
        if (to == ImprovementStatus.Rejected && string.IsNullOrEmpty(reason))
        {
            return UserEndpoints.Validation("reason", "Give the reason for rejecting the item.");
        }

        if (reason?.Length > ImprovementItem.TextMaxLength)
        {
            return UserEndpoints.Validation("reason", $"The reason is at most {ImprovementItem.TextMaxLength} characters.");
        }

        if (request.BenefitAchieved is not null)
        {
            item.BenefitAchieved = ImprovementText.Clean(request.BenefitAchieved, ImprovementItem.TextMaxLength) ?? item.BenefitAchieved;
        }

        var from = item.Status;
        var now = DateTimeOffset.UtcNow;
        item.Status = to;
        item.RejectionReason = to == ImprovementStatus.Rejected ? reason : null;
        item.CompletedAt = to == ImprovementStatus.Done ? now : null;
        item.UpdatedAt = now;
        // One transaction: the item and the suggestions it implements change together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var told = to == ImprovementStatus.Done
            ? await ImprovementOutcomes.TellSubmittersAsync(db, settings, indexer, audit, [item.Id], now, "done", cancellationToken)
            : 0;
        audit.Add(AuditCategory.Change, "improvement.item.status-changed", "improvement_item", item.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = item.Number, ["from"] = from.ToString(), ["to"] = to.ToString(), ["submittersTold"] = told });
        var result = await SaveAsync(http, db, item, cancellationToken);
        if (result is not ProblemHttpResult)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    internal static async Task<IResult> LinkAsync(
        Guid id, LinkImprovementItemRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (item, problem) = await LoadAsync(http, db, id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var number = request.Number?.Trim().ToUpperInvariant();
        var ticket = request.TicketId is { } ticketId
            ? await db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.Id == ticketId, cancellationToken)
            : number is { Length: > 0 } ? await db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.Number == number, cancellationToken) : null;
        if (ticket is null)
        {
            return UserEndpoints.Validation("ticketId", "Choose a record that exists, by its id or number.");
        }

        if (await db.ImprovementItemTickets.AnyAsync(l => l.ItemId == id && l.TicketId == ticket.Id, cancellationToken))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "already-linked", "The record is already linked to this item.");
        }

        if (await db.ImprovementItemTickets.CountAsync(l => l.ItemId == id, cancellationToken) >= ImprovementItem.MaxLinks)
        {
            return UserEndpoints.Validation("ticketId", $"An item has at most {ImprovementItem.MaxLinks} linked records.");
        }

        db.ImprovementItemTickets.Add(new ImprovementItemTicket { ItemId = id, TicketId = ticket.Id, LinkedById = user.Account!.Id });
        item!.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Change, "improvement.item.linked", "improvement_item", id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = item.Number, ["ticketId"] = ticket.Id, ["ticket"] = ticket.Number, ["type"] = ticket.Type.ToString() });
        return await SaveAsync(http, db, item, cancellationToken);
    }

    internal static async Task<IResult> UnlinkAsync(Guid id, Guid ticketId, HttpContext http, ZelvoDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (item, problem) = await LoadAsync(http, db, id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var link = await db.ImprovementItemTickets.SingleOrDefaultAsync(l => l.ItemId == id && l.TicketId == ticketId, cancellationToken);
        if (link is null)
        {
            return FormsCommon.NotFound("improvement-link");
        }

        db.ImprovementItemTickets.Remove(link);
        item!.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Change, "improvement.item.unlinked", "improvement_item", id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = item.Number, ["ticketId"] = ticketId });
        return await SaveAsync(http, db, item, cancellationToken);
    }

    internal static async Task<IResult> ExportTableAsync(
        string? format, string? language, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, IAuditLog audit, IInstallationWatermark watermark,
        TimeProvider time, CancellationToken cancellationToken)
    {
        var tabular = string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase) ? TabularFormat.Xlsx : TabularFormat.Csv;
        var lang = await LanguageAsync(language, user, settings, cancellationToken);
        var rows = await SheetAsync(db, user, lang, time, cancellationToken);
        await audit.RecordAsync(AuditCategory.View, "improvement.register.exported", "improvement_item", null,
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["format"] = tabular.ToString(), ["rows"] = rows.Rows.Count }, cancellationToken);
        var content = TabularFile.Write(tabular,
            ["number", "title", "status", "source", "owner", "targetDate", "benefitExpected", "benefitAchieved", "linkedRecords"],
            rows.Rows.Select(r => (IReadOnlyList<string?>)[r.Number, r.Title, r.Status, r.Source, r.Owner, r.Target, r.BenefitExpected, r.BenefitAchieved, r.Links.ToString(CultureInfo.InvariantCulture)]),
            watermark.Current);
        return TypedResults.File(content, TabularFile.ContentType(tabular), $"improvement-register.{TabularFile.Extension(tabular)}");
    }

    internal static async Task<IResult> ExportPdfAsync(
        ExportRegisterRequest? body, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, IAuditLog audit, TimeProvider time, CancellationToken cancellationToken)
    {
        var me = user.Account!;
        if (await db.DocumentExports.CountAsync(e => e.RequestedById == me.Id && e.Status == ExportStatus.Pending, cancellationToken) >= 5)
        {
            return ApiProblem.Create(StatusCodes.Status429TooManyRequests, "too-many-exports", "Wait for your other exports to finish.");
        }

        var language = await LanguageAsync(body?.Language, user, settings, cancellationToken);
        var sheet = await SheetAsync(db, user, language, time, cancellationToken);
        var export = new DocumentExport { Kind = ExportKind.ImprovementRegister, Parameters = sheet.Write(), Language = language, StaffView = true, RequestedById = me.Id };
        db.DocumentExports.Add(export);
        audit.Add(AuditCategory.View, "improvement.register.requested", "improvement_item", null,
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["exportId"] = export.Id.ToString(), ["rows"] = sheet.Rows.Count, ["language"] = language });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Accepted($"/api/v1/exports/{export.Id}", new Assets.ExportStarted(export.Id, export.Status));
    }

    private static async Task<string> LanguageAsync(string? asked, CurrentUser user, TenantSettingsStore settings, CancellationToken cancellationToken) =>
        asked is LocalizedText.Arabic or LocalizedText.English ? asked
        : user.Account?.PreferredLanguage is LocalizedText.Arabic or LocalizedText.English ? user.Account.PreferredLanguage!
        : await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken) is LocalizedText.Arabic ? LocalizedText.Arabic : LocalizedText.English;

    /// <summary>The register as rows in <paramref name="language"/>, with dates in the person's calendar and digits.</summary>
    private static async Task<RegisterSheet> SheetAsync(ZelvoDbContext db, CurrentUser user, string language, TimeProvider time, CancellationToken cancellationToken)
    {
        var items = await db.ImprovementItems.AsNoTracking().OrderBy(i => i.Sequence).Take(RegisterSheet.MaxRows).ToListAsync(cancellationToken);
        var responses = await ResponsesAsync(db, items, withLinks: false, cancellationToken);
        var renderer = new ReportRenderer(db, time);
        var format = await renderer.FormatAsync(user.Account?.Id ?? Guid.Empty, language, cancellationToken);
        string Text(LocalizedText text) => text.GetOrFallback(language) ?? string.Empty;
        var none = ReportTexts.Get(language, "registerDocument.none");
        var rows = items.Zip(responses).Select(pair =>
        {
            var (item, response) = pair;
            var owner = response.Owner?.DisplayName ?? (response.OwnerGroup is { } g ? (language == LocalizedText.Arabic ? g.Name.Ar ?? g.Name.En : g.Name.En ?? g.Name.Ar) : null) ?? none;
            return new RegisterRow(item.Number, Text(item.Title), ReportTexts.Get(language, $"improvementStatuses.{item.Status}"),
                ReportTexts.Get(language, $"improvementSources.{item.Source}"), owner, item.TargetDate is { } target ? format.Day(target) : none,
                Text(item.BenefitExpected), Text(item.BenefitAchieved), response.LinkCount);
        }).ToList();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), format.TimeZone).DateTime);
        return new RegisterSheet(format.Day(today), rows);
    }

    private static async Task<IResult?> CheckOwnersAsync(ZelvoDbContext db, Guid? ownerId, Guid? groupId, CancellationToken cancellationToken)
    {
        if (ownerId is { } owner && !await db.Users.AnyAsync(u => u.Id == owner && u.Status == Data.Identity.UserStatus.Active, cancellationToken))
        {
            return UserEndpoints.Validation("ownerId", "Choose an active person as the owner.");
        }

        if (groupId is { } group && !await db.SupportGroups.AnyAsync(g => g.Id == group && g.Active, cancellationToken))
        {
            return UserEndpoints.Validation("ownerGroupId", "Choose an active group.");
        }

        return null;
    }

    private static ImprovementSource SourceOf(IEnumerable<TicketType> types)
    {
        var list = types.ToList();
        return list.Contains(TicketType.Suggestion) ? ImprovementSource.Suggestion
            : list.Contains(TicketType.Complaint) ? ImprovementSource.Complaint
            : list.Contains(TicketType.Problem) ? ImprovementSource.Problem
            : ImprovementSource.Manual;
    }

    private static async Task<(ImprovementItem? Item, IResult? Problem)> LoadAsync(HttpContext http, ZelvoDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var item = await db.ImprovementItems.SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (item is null)
        {
            return (null, NotFound());
        }

        var ifMatch = http.Request.Headers.IfMatch.ToString();
        if (ifMatch.Length > 0)
        {
            if (!uint.TryParse(ifMatch.Trim().Replace("W/", "", StringComparison.Ordinal).Trim('"'), out var version) || version != item.Version)
            {
                return (null, FormsCommon.VersionMismatch());
            }

            db.Entry(item).Property(i => i.Version).OriginalValue = version;
        }

        return (item, null);
    }

    private static async Task<IResult> SaveAsync(HttpContext http, ZelvoDbContext db, ImprovementItem item, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FormsCommon.VersionMismatch();
        }

        var saved = await db.ImprovementItems.AsNoTracking().SingleAsync(i => i.Id == item.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok((await ResponsesAsync(db, [saved], withLinks: true, cancellationToken)).Single());
    }

    private static ProblemHttpResult NotFound() => FormsCommon.NotFound("improvement-item");

    internal static async Task<List<ImprovementItemResponse>> ResponsesAsync(ZelvoDbContext db, IReadOnlyList<ImprovementItem> rows, bool withLinks, CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var counts = await db.ImprovementItemTickets.AsNoTracking().Where(l => ids.Contains(l.ItemId)).GroupBy(l => l.ItemId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var links = withLinks
            ? await db.ImprovementItemTickets.AsNoTracking().Where(l => ids.Contains(l.ItemId))
                .Join(db.Tickets.AsNoTracking(), l => l.TicketId, t => t.Id, (l, t) => new
                {
                    l.ItemId, t.Id, t.Number, t.Type, t.Title, t.State, l.LinkedAt, Review = t.Voice != null ? t.Voice.Review : null,
                    Outcome = t.Change != null ? t.Change.Outcome : null,
                })
                .OrderBy(x => x.LinkedAt).ToListAsync(cancellationToken)
            : [];
        var themeIds = rows.Select(r => r.ThemeId).OfType<Guid>().ToList();
        var themes = await db.VoiceThemes.AsNoTracking().Where(t => themeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Title, cancellationToken);
        var names = await IncidentEndpoints.Names(db, rows.SelectMany(r => new[] { r.OwnerId ?? Guid.Empty, r.CreatedById ?? Guid.Empty }), cancellationToken);
        var refs = await DirectoryRefs.LoadAsync(db, cancellationToken);
        return [.. rows.Select(i => new ImprovementItemResponse(
            i.Id, i.Number, LocalizedTextDto.From(i.Title), LocalizedTextDto.From(i.Description), i.Source, i.Status, Moves[i.Status],
            i.ThemeId is { } theme && themes.TryGetValue(theme, out var themeTitle) ? new ThemeRef(theme, LocalizedTextDto.From(themeTitle)) : null,
            i.OwnerId is { } owner ? new PersonResponse(owner, names.GetValueOrDefault(owner)) : null, refs.Group(i.OwnerGroupId), i.TargetDate,
            i.RejectionReason, LocalizedTextDto.From(i.BenefitExpected), LocalizedTextDto.From(i.BenefitAchieved), counts.GetValueOrDefault(i.Id),
            withLinks ? [.. links.Where(l => l.ItemId == i.Id).Select(l => new ImprovementLinkResponse(l.Id, l.Number, l.Type, l.Title, l.State, l.Review, l.Outcome, l.LinkedAt))] : null,
            i.CreatedById is { } by ? new PersonResponse(by, names.GetValueOrDefault(by)) : null, $"\"{i.Version}\"", i.CreatedAt, i.UpdatedAt, i.CompletedAt))];
    }
}

/// <summary>
/// Telling submitters (module 25, task P2; decision 18): the open suggestions linked to items that
/// were done, or whose linked change closed as successful, move to Implemented (resolving them when
/// still open) with the item's benefit achieved as feedback in the submitter's language, else its
/// title; customer voice's own notification <c>suggestion.reviewed</c> tells signed-in submitters,
/// and anonymous ones see it with their tracking code. Staged in the caller's save.
/// </summary>
internal static class ImprovementOutcomes
{
    /// <summary>Stages the suggestions of <paramref name="itemIds"/> as implemented; returns how many.</summary>
    public static async Task<int> TellSubmittersAsync(
        ZelvoDbContext db, TenantSettingsStore settings, ISearchIndexer indexer, IAuditLog audit, IReadOnlyCollection<Guid> itemIds, DateTimeOffset now, string reason,
        CancellationToken cancellationToken)
    {
        // Tracked: an item being changed in the same save is read with its new values.
        var items = await db.ImprovementItems.Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, cancellationToken).ConfigureAwait(false);
        var links = await db.ImprovementItemTickets.AsNoTracking().Where(l => itemIds.Contains(l.ItemId)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ticketIds = links.Select(l => l.TicketId).Distinct().ToList();
        var suggestions = await db.Tickets.Include(t => t.Voice).Include(t => t.Requester)
            .Where(t => ticketIds.Contains(t.Id) && t.Type == TicketType.Suggestion && t.Voice != null
                && t.Voice.Review != SuggestionReview.Implemented && t.Voice.Review != SuggestionReview.Declined)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (suggestions.Count == 0)
        {
            return 0;
        }

        var defaultLanguage = await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken).ConfigureAwait(false);
        var staffRoles = await VoiceSearch.StaffRolesAsync(db, cancellationToken).ConfigureAwait(false);
        var resolved = new List<Ticket>();
        foreach (var ticket in suggestions)
        {
            var item = links.Where(l => l.TicketId == ticket.Id).Select(l => items.GetValueOrDefault(l.ItemId)).OfType<ImprovementItem>().OrderBy(i => i.Sequence).First();
            var language = ticket.Requester?.PreferredLanguage is LocalizedText.Arabic or LocalizedText.English ? ticket.Requester.PreferredLanguage! : defaultLanguage;
            var feedback = (item.BenefitAchieved.GetOrFallback(language) ?? item.Title.GetOrFallback(language) ?? item.Number).Trim();
            if (feedback.Length > CustomerVoiceRecord.TextMaxLength)
            {
                feedback = feedback[..CustomerVoiceRecord.TextMaxLength];
            }

            ticket.Voice!.Review = SuggestionReview.Implemented;
            ticket.Voice.ReviewFeedback = feedback;
            if (TicketWorkflow.IsOpen(ticket.State))
            {
                TicketWorkflow.Apply(ticket, TicketState.Resolved, null, feedback, now);
                resolved.Add(ticket);
            }

            ticket.UpdatedAt = now;
            indexer.Upsert(VoiceSearch.Document(ticket, staffRoles));
            audit.Add(AuditCategory.Change, "improvement.submitter-told", "ticket", ticket.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = ticket.Number, ["itemId"] = item.Id, ["item"] = item.Number, ["reason"] = reason });
        }

        if (resolved.Count > 0)
        {
            await new SlaTracker(db, audit).UpdateAsync(resolved, now, cancellationToken).ConfigureAwait(false);
        }

        return suggestions.Count;
    }

    /// <summary>A change closed as successful: tell the submitters of the items it is linked to.</summary>
    public static async Task<int> ChangeSucceededAsync(
        ZelvoDbContext db, TenantSettingsStore settings, ISearchIndexer indexer, IAuditLog audit, Guid changeId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var itemIds = await db.ImprovementItemTickets.AsNoTracking().Where(l => l.TicketId == changeId).Select(l => l.ItemId).ToListAsync(cancellationToken).ConfigureAwait(false);
        return itemIds.Count == 0 ? 0 : await TellSubmittersAsync(db, settings, indexer, audit, itemIds, now, "change-successful", cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Register settings: the number prefix (Settings → Improvement).</summary>
/// <param name="NumberPrefix">Prefix of item numbers (<c>CSI-000123</c>).</param>
public sealed record ImprovementSettingsValue(string NumberPrefix)
{
    /// <summary>Decision 18: CSI.</summary>
    public static ImprovementSettingsValue Default { get; } = new("CSI");

    /// <summary>A valid prefix.</summary>
    public bool IsValid() => Knowledge.KnowledgeSettings.IsPrefix(NumberPrefix);
}

/// <summary>Settings of the improvement register.</summary>
internal static class ImprovementSettings
{
    public static SettingDefinition<ImprovementSettingsValue> Register { get; } =
        new("improvement.register", ImprovementSettingsValue.Default, Permissions.ImprovementManage, v => v.IsValid());
}

/// <summary>A theme named by an item.</summary>
internal sealed record ThemeRef(Guid Id, LocalizedTextDto Title);

/// <summary>A record linked to an item, with a suggestion's review and a change's outcome.</summary>
internal sealed record ImprovementLinkResponse(
    Guid Id, string Number, TicketType Type, string Title, TicketState State, SuggestionReview? Review, Data.Changes.ChangeOutcome? Outcome, DateTimeOffset LinkedAt);

/// <summary>An item of the continual improvement register.</summary>
/// <param name="Id">Id.</param>
/// <param name="Number">Its number, for example CSI-000123.</param>
/// <param name="Title">Title in English and Arabic.</param>
/// <param name="Description">Description in English and Arabic.</param>
/// <param name="Source">Where it came from.</param>
/// <param name="Status">Proposed, Approved, InProgress, Done or Rejected.</param>
/// <param name="NextStatuses">The statuses it can move to.</param>
/// <param name="Theme">The theme it came from.</param>
/// <param name="Owner">The person who owns it.</param>
/// <param name="OwnerGroup">The group that owns it.</param>
/// <param name="TargetDate">When it should be done.</param>
/// <param name="RejectionReason">Why it was rejected.</param>
/// <param name="BenefitExpected">The benefit expected.</param>
/// <param name="BenefitAchieved">The benefit achieved; told to submitters.</param>
/// <param name="LinkCount">How many records are linked.</param>
/// <param name="Links">The linked records (single items only).</param>
/// <param name="CreatedBy">Who entered it.</param>
/// <param name="Etag">Send as If-Match when changing it.</param>
/// <param name="CreatedAt">When it was entered.</param>
/// <param name="UpdatedAt">When it last changed.</param>
/// <param name="CompletedAt">When it was done.</param>
internal sealed record ImprovementItemResponse(
    Guid Id, string Number, LocalizedTextDto Title, LocalizedTextDto Description, ImprovementSource Source, ImprovementStatus Status,
    IReadOnlyList<ImprovementStatus> NextStatuses, ThemeRef? Theme, PersonResponse? Owner, NamedRef? OwnerGroup, DateOnly? TargetDate, string? RejectionReason,
    LocalizedTextDto BenefitExpected, LocalizedTextDto BenefitAchieved, int LinkCount, IReadOnlyList<ImprovementLinkResponse>? Links, PersonResponse? CreatedBy,
    string Etag, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? CompletedAt);

/// <summary>A new improvement item.</summary>
public sealed class CreateImprovementItemRequest
{
    /// <summary>Title in English and/or Arabic.</summary>
    [Required]
    public LocalizedTextInput? Title { get; init; }

    /// <summary>Description.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>Where it came from (by default: the theme, else the linked records' type, else Manual).</summary>
    public ImprovementSource? Source { get; init; }

    /// <summary>An open theme; its complaints and suggestions are linked.</summary>
    public Guid? ThemeId { get; init; }

    /// <summary>Other records to link.</summary>
    [MaxLength(ImprovementItem.MaxLinks)]
    public IReadOnlyList<Guid>? TicketIds { get; init; }

    /// <summary>The person who owns it.</summary>
    public Guid? OwnerId { get; init; }

    /// <summary>The group that owns it.</summary>
    public Guid? OwnerGroupId { get; init; }

    /// <summary>When it should be done.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>The benefit expected.</summary>
    public LocalizedTextInput? BenefitExpected { get; init; }
}

/// <summary>Changes to an item; only what is sent changes.</summary>
public sealed class UpdateImprovementItemRequest
{
    /// <summary>Title.</summary>
    public LocalizedTextInput? Title { get; init; }

    /// <summary>Description.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>Owner.</summary>
    public Guid? OwnerId { get; init; }

    /// <summary>Remove the owner.</summary>
    public bool ClearOwner { get; init; }

    /// <summary>Owner group.</summary>
    public Guid? OwnerGroupId { get; init; }

    /// <summary>Remove the owner group.</summary>
    public bool ClearOwnerGroup { get; init; }

    /// <summary>Target date.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>Remove the target date.</summary>
    public bool ClearTargetDate { get; init; }

    /// <summary>Benefit expected.</summary>
    public LocalizedTextInput? BenefitExpected { get; init; }

    /// <summary>Benefit achieved.</summary>
    public LocalizedTextInput? BenefitAchieved { get; init; }
}

/// <summary>Moving an item to another status.</summary>
public sealed class ImprovementTransitionRequest
{
    /// <summary>The new status.</summary>
    [Required]
    public ImprovementStatus? Status { get; init; }

    /// <summary>Why it was rejected (needed to reject).</summary>
    public string? Reason { get; init; }

    /// <summary>The benefit achieved, told to the submitters of linked suggestions when it is done.</summary>
    public LocalizedTextInput? BenefitAchieved { get; init; }
}

/// <summary>Linking a record to an item.</summary>
public sealed class LinkImprovementItemRequest
{
    /// <summary>The record's ticket id.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>Or its number, for example SUG-000123 or CHG-000045.</summary>
    [StringLength(30)]
    public string? Number { get; init; }
}

/// <summary>Asking for the register as a PDF.</summary>
public sealed class ExportRegisterRequest
{
    /// <summary><c>en</c> or <c>ar</c>; the caller's language by default.</summary>
    public string? Language { get; init; }
}
