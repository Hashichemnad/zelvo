using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;

namespace Zelvo.Api.Events;

/// <summary>A maintenance window: a manual one (with an id) or one a change opens (with the change).</summary>
internal sealed record MaintenanceWindowResponse(
    Guid? Id, Guid? ChangeId, string? ChangeNumber, LocalizedTextDto Title, string? Reason, DateTimeOffset StartsAt, DateTimeOffset? EndsAt, bool Active,
    IReadOnlyList<EventItem> Items, IReadOnlyList<Guid> ClassIds, string? Etag);

/// <summary>Adds or changes a manual maintenance window.</summary>
public sealed class MaintenanceWindowRequest
{
    /// <summary>Title in English and Arabic.</summary>
    [Required]
    public LocalizedTextInput? Title { get; init; }

    /// <summary>Why.</summary>
    [StringLength(MaintenanceWindow.ReasonMaxLength)]
    public string? Reason { get; init; }

    /// <summary>Start.</summary>
    [Required]
    public DateTimeOffset? StartsAt { get; init; }

    /// <summary>End (after the start, at most a year later).</summary>
    [Required]
    public DateTimeOffset? EndsAt { get; init; }

    /// <summary>Configuration items (business services cover what they run on).</summary>
    public IReadOnlyList<Guid>? ConfigurationItemIds { get; init; }

    /// <summary>Classes (with the classes below them).</summary>
    public IReadOnlyList<Guid>? ClassIds { get; init; }
}

/// <summary>
/// Maintenance windows (module 22, task N2): the windows in force and planned (manual ones and
/// those of changes), manual windows added by administrators and change managers, and the windows
/// that cover a configuration item.
/// </summary>
internal static class MaintenanceWindowEndpoints
{
    /// <summary>Longest list period and window.</summary>
    public const int MaxDays = 400;

    public static RouteGroupBuilder MapMaintenanceWindowEndpoints(this RouteGroupBuilder group)
    {
        var windows = group.MapGroup("/maintenance-windows").WithTags("Events").RequireTenant();
        windows.MapGet("/", ListAsync).WithName("ListMaintenanceWindows")
            .WithSummary("Maintenance windows overlapping from–to (default: now to 31 days on; at most 400 days): manual windows and the windows of scheduled and implementing changes on their items. Needs events.read or changes.read.")
            .RequireAuthorization().Produces<IReadOnlyList<MaintenanceWindowResponse>>().ProducesValidationProblem();
        windows.MapPost("/", CreateAsync).WithName("CreateMaintenanceWindow")
            .WithSummary("Adds a manual window on configuration items, classes or business services. Needs events.manage or changes.manage; audited.")
            .RequirePerson().Produces<MaintenanceWindowResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        windows.MapPut("/{id:guid}", UpdateAsync).WithName("UpdateMaintenanceWindow")
            .WithSummary("Changes a manual window (If-Match). Needs events.manage or changes.manage; audited.")
            .RequirePerson().Produces<MaintenanceWindowResponse>().ProducesValidationProblem();
        windows.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteMaintenanceWindow")
            .WithSummary("Removes a manual window; alerts it suppressed are handled by the event rules within seconds. Needs events.manage or changes.manage; audited.")
            .RequirePerson().Produces(StatusCodes.Status204NoContent);
        group.MapGet("/cmdb/items/{id:guid}/maintenance-windows", ItemAsync).WithName("ListItemMaintenanceWindows").WithTags("Events").RequireTenant()
            .WithSummary("The maintenance windows in force or planned in the next 31 days that cover a configuration item (directly, through what it runs on, its class, or a business service it runs). Needs cmdb.read.")
            .RequirePermission(Permissions.CmdbRead).Produces<IReadOnlyList<MaintenanceWindowResponse>>();
        return group;
    }

    private static bool MayRead(CurrentUser user) => user.Has(Permissions.EventsRead) || user.Has(Permissions.ChangesRead);

    private static bool MayManage(CurrentUser user) => user.Has(Permissions.EventsManage) || user.Has(Permissions.ChangesManage);

    private static IResult Forbidden() => ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "You do not have permission to do this.");

    internal static async Task<IResult> ListAsync(DateTimeOffset? from, DateTimeOffset? to, ZelvoDbContext db, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!MayRead(user))
        {
            return Forbidden();
        }

        var now = time.GetUtcNow();
        var start = from ?? now;
        var end = to ?? start.AddDays(31);
        if (end <= start || (end - start).TotalDays > MaxDays)
        {
            return UserEndpoints.Validation("to", $"Give a period of at most {MaxDays} days that ends after it starts.");
        }

        return TypedResults.Ok(await ResponsesAsync(db, await MaintenanceCoverage.WindowsAsync(db, start, end, cancellationToken), now, cancellationToken));
    }

    internal static async Task<IResult> ItemAsync(Guid id, ZelvoDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!await db.ConfigurationItems.AnyAsync(i => i.Id == id, cancellationToken))
        {
            return FormsCommon.NotFound("configuration-item");
        }

        var now = time.GetUtcNow();
        var covering = new List<ActiveWindow>();
        foreach (var window in await MaintenanceCoverage.WindowsAsync(db, now, now.AddDays(31), cancellationToken))
        {
            if (await MaintenanceCoverage.Of(db, [window]).CoveringAsync(id, cancellationToken) is not null)
            {
                covering.Add(window);
            }
        }

        return TypedResults.Ok(await ResponsesAsync(db, covering, now, cancellationToken));
    }

    internal static async Task<IResult> CreateAsync(
        MaintenanceWindowRequest request, HttpContext http, ZelvoDbContext db, Data.Tenancy.ITenantContext tenant, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!MayManage(user))
        {
            return Forbidden();
        }

        var window = new MaintenanceWindow { Title = new LocalizedText(null, null), CreatedById = user.Account!.Id };
        if (await ApplyAsync(window, request, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        await Data.Clients.ClientAccessRules.FollowAsync(tenant, db, [], request.ConfigurationItemIds?.ToList() ?? [], cancellationToken);
        db.MaintenanceWindows.Add(window);
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.MaintenanceWindows.AsNoTracking().SingleAsync(w => w.Id == window.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/maintenance-windows/{saved.Id}", (await ResponsesAsync(db, [Of(saved)], DateTimeOffset.UtcNow, cancellationToken))[0]);
    }

    internal static async Task<IResult> UpdateAsync(Guid id, MaintenanceWindowRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!MayManage(user))
        {
            return Forbidden();
        }

        var window = await db.MaintenanceWindows.SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (window is null)
        {
            return FormsCommon.NotFound("maintenance-window");
        }

        if (!FormsCommon.Matches(http, window.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        if (await ApplyAsync(window, request, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        window.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.MaintenanceWindows.AsNoTracking().SingleAsync(w => w.Id == window.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok((await ResponsesAsync(db, [Of(saved)], DateTimeOffset.UtcNow, cancellationToken))[0]);
    }

    internal static async Task<IResult> DeleteAsync(Guid id, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!MayManage(user))
        {
            return Forbidden();
        }

        var window = await db.MaintenanceWindows.SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (window is null)
        {
            return FormsCommon.NotFound("maintenance-window");
        }

        db.MaintenanceWindows.Remove(window);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static ActiveWindow Of(MaintenanceWindow w) =>
        new(w.Id, null, null, w.Title, w.StartsAt, w.EndsAt, MaintenanceCoverage.Ids(w.ConfigurationItemIds), MaintenanceCoverage.Ids(w.ClassIds));

    private static async Task<IResult?> ApplyAsync(MaintenanceWindow window, MaintenanceWindowRequest request, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var title = FormsCommon.Clean(request.Title);
        if (title is null || !title.HasAnyValue || (title.En?.Length ?? 0) > MaintenanceWindow.TitleMaxLength || (title.Ar?.Length ?? 0) > MaintenanceWindow.TitleMaxLength)
        {
            return UserEndpoints.Validation("title", $"Give a title of at most {MaintenanceWindow.TitleMaxLength} characters in English or Arabic.");
        }

        if (request.StartsAt is not { } start || request.EndsAt is not { } end || end <= start || (end - start).TotalDays > MaxDays)
        {
            return UserEndpoints.Validation("endsAt", $"The window ends after it starts, at most {MaxDays} days later.");
        }

        var items = (request.ConfigurationItemIds ?? []).Distinct().ToList();
        var classes = (request.ClassIds ?? []).Distinct().ToList();
        if (items.Count + classes.Count == 0 || items.Count + classes.Count > MaintenanceWindow.MaxTargets)
        {
            return UserEndpoints.Validation("configurationItemIds", $"Choose 1 to {MaintenanceWindow.MaxTargets} configuration items or classes.");
        }

        if (await db.ConfigurationItems.CountAsync(i => items.Contains(i.Id), cancellationToken) != items.Count)
        {
            return UserEndpoints.Validation("configurationItemIds", "Choose the tenant's configuration items.");
        }

        if (await db.CiClasses.CountAsync(c => classes.Contains(c.Id), cancellationToken) != classes.Count)
        {
            return UserEndpoints.Validation("classIds", "Choose the tenant's classes.");
        }

        window.Title = title;
        window.Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        window.StartsAt = start;
        window.EndsAt = end;
        window.ConfigurationItemIds = JsonSerializer.Serialize(items);
        window.ClassIds = JsonSerializer.Serialize(classes);
        return null;
    }

    internal static async Task<List<MaintenanceWindowResponse>> ResponsesAsync(ZelvoDbContext db, IReadOnlyList<ActiveWindow> windows, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var items = await EventEndpoints.ItemsAsync(db, windows.SelectMany(w => w.Items).Select(i => (Guid?)i), cancellationToken);
        var manualIds = windows.Select(w => w.WindowId).OfType<Guid>().ToList();
        var manual = await db.MaintenanceWindows.AsNoTracking().Where(w => manualIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, cancellationToken);
        return [.. windows.Select(w => new MaintenanceWindowResponse(
            w.WindowId, w.ChangeId, w.ChangeNumber, LocalizedTextDto.From(w.Title), w.WindowId is { } id && manual.TryGetValue(id, out var m) ? m.Reason : null,
            w.StartsAt, w.EndsAt, w.StartsAt <= now && (w.EndsAt is null || w.EndsAt > now),
            [.. w.Items.Select(i => items.GetValueOrDefault(i)).OfType<EventItem>()], w.Classes,
            w.WindowId is { } wid && manual.TryGetValue(wid, out var mw) ? $"\"{mw.Version}\"" : null))];
    }
}
