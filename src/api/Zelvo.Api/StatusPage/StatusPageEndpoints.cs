using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Branding;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.StatusPage;

/// <summary>A component as staff see it: its item, the published status and Zelvo's suggestion.</summary>
internal sealed record StatusComponentResponse(
    Guid Id, Guid ConfigurationItemId, string ItemNumber, string ItemName, CiFamily Family, LocalizedTextDto Name, LocalizedTextDto Description, LocalizedTextDto Group,
    int SortOrder, bool Active, ComponentStatus Status, DateTimeOffset StatusChangedAt, ComponentSuggestionResponse? Suggestion, string Etag);

/// <summary>Zelvo's suggestion for a component, waiting for a person.</summary>
/// <param name="Status">The suggested status.</param>
/// <param name="TicketId">The major incident it comes from.</param>
/// <param name="TicketNumber">Its number.</param>
/// <param name="AlertGroupId">The alert group it comes from (task N4).</param>
/// <param name="SuggestedAt">When.</param>
internal sealed record ComponentSuggestionResponse(ComponentStatus Status, Guid? TicketId, string? TicketNumber, Guid? AlertGroupId, DateTimeOffset? SuggestedAt);

/// <summary>A status incident or maintenance notice as staff see it.</summary>
internal sealed record StatusIncidentResponse(
    Guid Id, StatusIncidentKind Kind, LocalizedTextDto Title, StatusIncidentState State, ComponentStatus Impact, IReadOnlyList<NamedComponent> Components,
    Guid? TicketId, string? TicketNumber, DateTimeOffset? ScheduledStart, DateTimeOffset? ScheduledEnd, DateTimeOffset StartedAt, DateTimeOffset? ResolvedAt,
    IReadOnlyList<StatusIncidentUpdateResponse> Updates, DateTimeOffset CreatedAt, string Etag);

/// <summary>A component named on a notice.</summary>
internal sealed record NamedComponent(Guid Id, LocalizedTextDto Name);

/// <summary>An update, newest first.</summary>
internal sealed record StatusIncidentUpdateResponse(Guid Id, StatusIncidentState State, LocalizedTextDto Body, string? PostedBy, DateTimeOffset PostedAt, bool FromMajorIncident);

/// <summary>Settings → Status page, with the verified custom domains that can be the page's own host.</summary>
internal sealed record StatusPageSettingsResponse(bool Enabled, bool AutomaticPublishing, string? Host, IReadOnlyList<string> Hosts, string Etag);

/// <summary>Adds a component.</summary>
public sealed class CreateStatusComponentRequest
{
    /// <summary>A business service or application of the CMDB.</summary>
    [Required]
    public Guid? ConfigurationItemId { get; init; }

    /// <summary>Public name (default: the item's name).</summary>
    public LocalizedTextInput? Name { get; init; }

    /// <summary>Public description.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>The group it is shown under.</summary>
    public LocalizedTextInput? Group { get; init; }

    /// <summary>Place (default: last).</summary>
    public int? SortOrder { get; init; }
}

/// <summary>Changes a component; only what is sent changes.</summary>
public sealed class UpdateStatusComponentRequest
{
    /// <summary>Public name.</summary>
    public LocalizedTextInput? Name { get; init; }

    /// <summary>Public description.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>The group (send empty texts for none).</summary>
    public LocalizedTextInput? Group { get; init; }

    /// <summary>Remove the group.</summary>
    public bool ClearGroup { get; init; }

    /// <summary>Place.</summary>
    public int? SortOrder { get; init; }

    /// <summary>Shown on the page.</summary>
    public bool? Active { get; init; }
}

/// <summary>Publishes a status.</summary>
public sealed class PublishComponentStatusRequest
{
    /// <summary>The status visitors see.</summary>
    [Required]
    public ComponentStatus? Status { get; init; }
}

/// <summary>Accepts or dismisses Zelvo's suggestion.</summary>
public sealed class DecideSuggestionRequest
{
    /// <summary>True publishes the suggested status; false dismisses it.</summary>
    public bool Accept { get; init; }
}

/// <summary>A new status incident or maintenance notice.</summary>
public sealed class CreateStatusIncidentRequest
{
    /// <summary>Incident (default) or Maintenance.</summary>
    public StatusIncidentKind Kind { get; init; } = StatusIncidentKind.Incident;

    /// <summary>Public title in English and/or Arabic.</summary>
    [Required]
    public LocalizedTextInput? Title { get; init; }

    /// <summary>The first update.</summary>
    [Required]
    public StatusUpdateText? Body { get; init; }

    /// <summary>Incidents: Investigating (default), Identified or Monitoring. Maintenance: Scheduled (default) or InProgress.</summary>
    public StatusIncidentState? State { get; init; }

    /// <summary>Incidents: the status it gives its components (default PartialOutage; not Maintenance).</summary>
    public ComponentStatus? Impact { get; init; }

    /// <summary>Components (default for a major incident: those its items touch).</summary>
    [MaxLength(StatusIncident.MaxComponents)]
    public IReadOnlyList<Guid>? ComponentIds { get; init; }

    /// <summary>The major incident it is about.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>Maintenance: planned start.</summary>
    public DateTimeOffset? ScheduledStart { get; init; }

    /// <summary>Maintenance: planned end.</summary>
    public DateTimeOffset? ScheduledEnd { get; init; }
}

/// <summary>Changes a notice; only what is sent changes.</summary>
public sealed class UpdateStatusIncidentRequest
{
    /// <summary>Title.</summary>
    public LocalizedTextInput? Title { get; init; }

    /// <summary>Incidents: the status it gives its components.</summary>
    public ComponentStatus? Impact { get; init; }

    /// <summary>Components.</summary>
    [MaxLength(StatusIncident.MaxComponents)]
    public IReadOnlyList<Guid>? ComponentIds { get; init; }

    /// <summary>Maintenance: planned start.</summary>
    public DateTimeOffset? ScheduledStart { get; init; }

    /// <summary>Maintenance: planned end.</summary>
    public DateTimeOffset? ScheduledEnd { get; init; }
}

/// <summary>An update of a notice; it may move the notice to another state.</summary>
public sealed class PostStatusUpdateRequest
{
    /// <summary>The state (default: unchanged).</summary>
    public StatusIncidentState? State { get; init; }

    /// <summary>The update in English and/or Arabic.</summary>
    [Required]
    public StatusUpdateText? Body { get; init; }
}

/// <summary>The text of an update in English and/or Arabic.</summary>
public sealed class StatusUpdateText
{
    /// <summary>English.</summary>
    [StringLength(StatusIncidentUpdate.BodyMaxLength)]
    public string? En { get; init; }

    /// <summary>Arabic.</summary>
    [StringLength(StatusIncidentUpdate.BodyMaxLength)]
    public string? Ar { get; init; }

    /// <summary>The text, blank languages left out.</summary>
    public LocalizedText ToValue() => new(En?.Trim() is { Length: > 0 } en ? en : null, Ar?.Trim() is { Length: > 0 } ar ? ar : null);
}

/// <summary>Changes Settings → Status page.</summary>
public sealed class StatusPageSettingsRequest
{
    /// <summary>The public page is shown.</summary>
    public bool Enabled { get; init; }

    /// <summary>Zelvo publishes its suggestions itself.</summary>
    public bool AutomaticPublishing { get; init; }

    /// <summary>A verified custom domain that shows the page at its root (none: only /status).</summary>
    [StringLength(TenantDomain.HostMaxLength)]
    public string? Host { get; init; }
}

/// <summary>
/// The status page for staff (module 26, task N3; decision 7): components and their published
/// statuses with Zelvo's suggestions, status incidents and maintenance notices with their updates,
/// and Settings → Status page. Everything needs <c>statuspage.manage</c>; changes are audited.
/// </summary>
internal static class StatusPageEndpoints
{
    public static RouteGroupBuilder MapStatusPageEndpoints(this RouteGroupBuilder group)
    {
        var components = group.MapGroup("/status-page/components").WithTags("Status page").RequireTenant();
        components.MapGet("/", ListComponentsAsync).WithName("ListStatusComponents")
            .WithSummary("The status page's components in their order, with their published status and Zelvo's suggestion waiting for a person.")
            .RequirePermission(Permissions.StatusPageManage).Produces<IReadOnlyList<StatusComponentResponse>>();
        components.MapPost("/", CreateComponentAsync).WithName("CreateStatusComponent")
            .WithSummary("Puts a business service or application of the CMDB on the status page with a public name in English and Arabic (once each; at most 100). Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusComponentResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        components.MapPut("/{id:guid}", UpdateComponentAsync).WithName("UpdateStatusComponent")
            .WithSummary("Changes a component's public name, description, group, place or whether it is shown (If-Match). Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusComponentResponse>().ProducesValidationProblem();
        components.MapDelete("/{id:guid}", DeleteComponentAsync).WithName("DeleteStatusComponent")
            .WithSummary("Takes a component off the status page (its history goes with it). Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces(StatusCodes.Status204NoContent);
        components.MapPut("/{id:guid}/status", PublishAsync).WithName("PublishComponentStatus")
            .WithSummary("Publishes the status visitors see for a component (If-Match); a waiting suggestion is dropped. Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusComponentResponse>().ProducesValidationProblem();
        components.MapPost("/{id:guid}/suggestion", DecideAsync).WithName("DecideComponentSuggestion")
            .WithSummary("Publishes Zelvo's suggested status (accept) or dismisses it, so it is not suggested again until Zelvo's suggestion changes. 409 no-suggestion when none waits. Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusComponentResponse>();
        group.MapPost("/status-page/refresh", RefreshAsync).WithTags("Status page").RequireTenant().WithName("RefreshStatusSuggestions")
            .WithSummary("Looks at open major incidents and maintenance now (the status job does every minute) and answers the components with their suggestions; with automatic publishing on, publishes them.")
            .RequirePermission(Permissions.StatusPageManage).Produces<IReadOnlyList<StatusComponentResponse>>();

        var incidents = group.MapGroup("/status-incidents").WithTags("Status page").RequireTenant();
        incidents.MapGet("/", ListIncidentsAsync).WithName("ListStatusIncidents")
            .WithSummary("Status incidents and maintenance notices: open ones (default) or all of the last 90 days; ?ticketId= those of a major incident.")
            .RequirePermission(Permissions.StatusPageManage).Produces<IReadOnlyList<StatusIncidentResponse>>();
        incidents.MapGet("/{id:guid}", GetIncidentAsync).WithName("GetStatusIncident")
            .WithSummary("A status incident or maintenance notice with its updates.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusIncidentResponse>();
        incidents.MapPost("/", CreateIncidentAsync).WithName("CreateStatusIncident")
            .WithSummary("Posts a status incident (by hand or from a major incident: its components default to those the incident's configuration items touch) or a maintenance notice, with its first update in English and/or Arabic. Its components show its impact while it is open. Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusIncidentResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        incidents.MapPut("/{id:guid}", UpdateIncidentAsync).WithName("UpdateStatusIncident")
            .WithSummary("Changes a notice's title, impact, components or planned times (If-Match). Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusIncidentResponse>().ProducesValidationProblem();
        incidents.MapPost("/{id:guid}/updates", PostUpdateAsync).WithName("PostStatusIncidentUpdate")
            .WithSummary("Posts an update in English and/or Arabic, optionally moving the notice on (Investigating, Identified, Monitoring, Resolved; Scheduled, InProgress, Completed). Resolving gives its components back their other notices' status, or operational. Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusIncidentResponse>(StatusCodes.Status201Created).ProducesValidationProblem();

        group.MapGet("/settings/status-page", GetSettingsAsync).WithTags("Status page").RequireTenant().WithName("GetStatusPageSettings")
            .WithSummary("Settings → Status page: on or off, automatic publishing (off by default) and the page's own host among the verified custom domains.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusPageSettingsResponse>();
        group.MapPut("/settings/status-page", PutSettingsAsync).WithTags("Status page").RequireTenant().WithName("UpdateStatusPageSettings")
            .WithSummary("Changes Settings → Status page (If-Match). The host must be a verified custom domain of the tenant. Audited.")
            .RequirePermission(Permissions.StatusPageManage).Produces<StatusPageSettingsResponse>().ProducesValidationProblem();
        return group;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult NotFound(string what) => FormsCommon.NotFound(what);

    internal static async Task<IResult> ListComponentsAsync(ZelvoDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok(await ComponentResponsesAsync(db, await db.StatusComponents.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.CreatedAt).ToListAsync(cancellationToken), cancellationToken));

    internal static async Task<IResult> CreateComponentAsync(
        CreateStatusComponentRequest request, HttpContext http, ZelvoDbContext db, ITenantContext tenant, StatusPageCache cache, CancellationToken cancellationToken)
    {
        var item = await db.ConfigurationItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == request.ConfigurationItemId, cancellationToken);
        if (item is null)
        {
            return UserEndpoints.Validation("configurationItemId", "Choose a configuration item of the CMDB.");
        }

        var family = await db.CiClasses.AsNoTracking().Where(c => c.Id == item.ClassId).Select(c => c.Family).SingleAsync(cancellationToken);
        if (family is not (CiFamily.BusinessService or CiFamily.Application))
        {
            return UserEndpoints.Validation("configurationItemId", "Choose a business service or an application.");
        }

        if (await db.StatusComponents.AnyAsync(c => c.ConfigurationItemId == item.Id, cancellationToken))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "component-exists", "This item is on the status page already.");
        }

        var count = await db.StatusComponents.CountAsync(cancellationToken);
        if (count >= StatusComponent.MaxPerTenant)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "too-many-components", $"The status page has {StatusComponent.MaxPerTenant} components already.");
        }

        var name = FormsCommon.Clean(request.Name) ?? new LocalizedText(item.Name, null);
        if (Problem(name, request.Description, request.Group) is { } problem)
        {
            return problem;
        }

        var component = new StatusComponent
        {
            ConfigurationItemId = item.Id,
            ClientId = item.ClientId,
            Name = name,
            Description = FormsCommon.Clean(request.Description) ?? new LocalizedText(null, null),
            Group = FormsCommon.Clean(request.Group) ?? new LocalizedText(null, null),
            SortOrder = request.SortOrder ?? (count == 0 ? 0 : await db.StatusComponents.MaxAsync(c => c.SortOrder, cancellationToken) + 1),
        };
        db.StatusComponents.Add(component);
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        var saved = await db.StatusComponents.AsNoTracking().SingleAsync(c => c.Id == component.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/status-page/components/{saved.Id}", (await ComponentResponsesAsync(db, [saved], cancellationToken))[0]);
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem? Problem(LocalizedText name, LocalizedTextInput? description, LocalizedTextInput? group)
    {
        if (!name.HasAnyValue || (name.En?.Length ?? 0) > StatusComponent.NameMaxLength || (name.Ar?.Length ?? 0) > StatusComponent.NameMaxLength)
        {
            return UserEndpoints.Validation("name", $"Give a public name of at most {StatusComponent.NameMaxLength} characters in English or Arabic.");
        }

        if ((description?.En?.Length ?? 0) > StatusComponent.DescriptionMaxLength || (description?.Ar?.Length ?? 0) > StatusComponent.DescriptionMaxLength)
        {
            return UserEndpoints.Validation("description", $"Keep the description to {StatusComponent.DescriptionMaxLength} characters.");
        }

        return (group?.En?.Length ?? 0) > StatusComponent.NameMaxLength || (group?.Ar?.Length ?? 0) > StatusComponent.NameMaxLength
            ? UserEndpoints.Validation("group", $"Keep the group's name to {StatusComponent.NameMaxLength} characters.")
            : null;
    }

    internal static async Task<IResult> UpdateComponentAsync(
        Guid id, UpdateStatusComponentRequest request, HttpContext http, ZelvoDbContext db, ITenantContext tenant, StatusPageCache cache, CancellationToken cancellationToken)
    {
        var component = await db.StatusComponents.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (component is null)
        {
            return NotFound("status-component");
        }

        if (!FormsCommon.Matches(http, component.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        var name = FormsCommon.Clean(request.Name) ?? component.Name;
        if (Problem(name, request.Description, request.Group) is { } problem)
        {
            return problem;
        }

        component.Name = name;
        if (request.Description is not null)
        {
            component.Description = FormsCommon.Clean(request.Description) ?? new LocalizedText(null, null);
        }

        if (request.ClearGroup)
        {
            component.Group = new LocalizedText(null, null);
        }
        else if (request.Group is not null)
        {
            component.Group = FormsCommon.Clean(request.Group) ?? new LocalizedText(null, null);
        }

        component.SortOrder = request.SortOrder ?? component.SortOrder;
        component.Active = request.Active ?? component.Active;
        component.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        return await ComponentOkAsync(http, db, id, cancellationToken);
    }

    internal static async Task<IResult> DeleteComponentAsync(Guid id, ZelvoDbContext db, ITenantContext tenant, StatusPageCache cache, CancellationToken cancellationToken)
    {
        var component = await db.StatusComponents.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (component is null)
        {
            return NotFound("status-component");
        }

        db.StatusComponents.Remove(component);
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        return TypedResults.NoContent();
    }

    internal static async Task<IResult> PublishAsync(
        Guid id, PublishComponentStatusRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, StatusPageCache cache,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        var component = await db.StatusComponents.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (component is null)
        {
            return NotFound("status-component");
        }

        if (!FormsCommon.Matches(http, component.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        StatusPageCore.Publish(component, request.Status!.Value, user.Account?.Id, DateTimeOffset.UtcNow);
        component.DismissedStatus = null;
        audit.Add(AuditCategory.Change, "statuspage.status-published", "status-component", id.ToString(),
            new Dictionary<string, object?> { ["status"] = request.Status.Value.ToString() });
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        return await ComponentOkAsync(http, db, id, cancellationToken);
    }

    internal static async Task<IResult> DecideAsync(
        Guid id, DecideSuggestionRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, StatusPageCache cache,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        var component = await db.StatusComponents.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (component is null)
        {
            return NotFound("status-component");
        }

        if (component.SuggestedStatus is not { } suggested)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "no-suggestion", "No suggestion waits for this component.");
        }

        if (request.Accept)
        {
            StatusPageCore.Publish(component, suggested, user.Account?.Id, DateTimeOffset.UtcNow);
        }
        else
        {
            component.DismissedStatus = suggested;
            component.SuggestedStatus = null;
            component.SuggestedByTicketId = null;
            component.SuggestedByAlertGroupId = null;
            component.SuggestedAt = null;
        }

        audit.Add(AuditCategory.Change, request.Accept ? "statuspage.suggestion-accepted" : "statuspage.suggestion-dismissed", "status-component", id.ToString(),
            new Dictionary<string, object?> { ["status"] = suggested.ToString() });
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        return await ComponentOkAsync(http, db, id, cancellationToken);
    }

    internal static async Task<IResult> RefreshAsync(ZelvoDbContext db, TenantSettingsStore settings, ITenantContext tenant, StatusPageCache cache, CancellationToken cancellationToken)
    {
        await StatusPageCore.RefreshAsync(db, settings, DateTimeOffset.UtcNow, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        return await ListComponentsAsync(db, cancellationToken);
    }

    private static async Task<IResult> ComponentOkAsync(HttpContext http, ZelvoDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var saved = await db.StatusComponents.AsNoTracking().SingleAsync(c => c.Id == id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok((await ComponentResponsesAsync(db, [saved], cancellationToken))[0]);
    }

    internal static async Task<List<StatusComponentResponse>> ComponentResponsesAsync(ZelvoDbContext db, IReadOnlyList<StatusComponent> components, CancellationToken cancellationToken)
    {
        var itemIds = components.Select(c => c.ConfigurationItemId).ToList();
        var items = await db.ConfigurationItems.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Join(db.CiClasses.AsNoTracking(), i => i.ClassId, c => c.Id, (i, c) => new { i.Id, i.Number, i.Name, c.Family })
            .ToDictionaryAsync(i => i.Id, cancellationToken);
        var ticketIds = components.Select(c => c.SuggestedByTicketId).OfType<Guid>().ToList();
        var numbers = await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Number, cancellationToken);
        return [.. components.Select(c =>
        {
            var item = items[c.ConfigurationItemId];
            return new StatusComponentResponse(
                c.Id, c.ConfigurationItemId, item.Number, item.Name, item.Family, LocalizedTextDto.From(c.Name), LocalizedTextDto.From(c.Description), LocalizedTextDto.From(c.Group),
                c.SortOrder, c.Active, c.Status, c.StatusChangedAt,
                c.SuggestedStatus is { } s
                    ? new ComponentSuggestionResponse(s, c.SuggestedByTicketId, c.SuggestedByTicketId is { } t ? numbers.GetValueOrDefault(t) : null, c.SuggestedByAlertGroupId, c.SuggestedAt)
                    : null,
                $"\"{c.Version}\"");
        })];
    }

    internal static async Task<IResult> ListIncidentsAsync(bool? all, Guid? ticketId, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-StatusPageCore.HistoryDays);
        var query = db.StatusIncidents.AsNoTracking();
        query = ticketId is { } t ? query.Where(i => i.TicketId == t)
            : all == true ? query.Where(i => i.ResolvedAt == null || i.ResolvedAt >= since)
            : query.Where(i => i.ResolvedAt == null);
        var incidents = await query.OrderByDescending(i => i.StartedAt).Take(200).ToListAsync(cancellationToken);
        return TypedResults.Ok(await IncidentResponsesAsync(db, incidents, cancellationToken));
    }

    internal static async Task<IResult> GetIncidentAsync(Guid id, HttpContext http, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var incident = await db.StatusIncidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (incident is null)
        {
            return NotFound("status-incident");
        }

        FormsCommon.SetETag(http, incident.Version);
        return TypedResults.Ok((await IncidentResponsesAsync(db, [incident], cancellationToken))[0]);
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem? BodyProblem(LocalizedText? body) =>
        body is null || !body.HasAnyValue || (body.En?.Length ?? 0) > StatusIncidentUpdate.BodyMaxLength || (body.Ar?.Length ?? 0) > StatusIncidentUpdate.BodyMaxLength
            ? UserEndpoints.Validation("body", $"Write the update in English or Arabic, at most {StatusIncidentUpdate.BodyMaxLength} characters.")
            : null;

    private static async Task<IResult?> ComponentsProblemAsync(ZelvoDbContext db, List<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count > StatusIncident.MaxComponents || await db.StatusComponents.CountAsync(c => ids.Contains(c.Id), cancellationToken) != ids.Count
            ? UserEndpoints.Validation("componentIds", $"Choose up to {StatusIncident.MaxComponents} components of the status page.")
            : null;

    internal static async Task<IResult> CreateIncidentAsync(
        CreateStatusIncidentRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, StatusPageCache cache,
        CancellationToken cancellationToken)
    {
        var title = FormsCommon.Clean(request.Title);
        if (title is null || !title.HasAnyValue || (title.En?.Length ?? 0) > StatusIncident.TitleMaxLength || (title.Ar?.Length ?? 0) > StatusIncident.TitleMaxLength)
        {
            return UserEndpoints.Validation("title", $"Give a public title of at most {StatusIncident.TitleMaxLength} characters in English or Arabic.");
        }

        var body = request.Body?.ToValue();
        if (BodyProblem(body) is { } bodyProblem)
        {
            return bodyProblem;
        }

        var maintenance = request.Kind == StatusIncidentKind.Maintenance;
        var state = request.State ?? (maintenance ? StatusIncidentState.Scheduled : StatusIncidentState.Investigating);
        if (!StatusPageCore.StateFits(request.Kind, state) || state is StatusIncidentState.Resolved or StatusIncidentState.Completed)
        {
            return UserEndpoints.Validation("state", maintenance ? "A new maintenance notice is Scheduled or InProgress." : "A new incident is Investigating, Identified or Monitoring.");
        }

        var impact = maintenance ? ComponentStatus.Maintenance : request.Impact ?? ComponentStatus.PartialOutage;
        if (!maintenance && impact is ComponentStatus.Operational or ComponentStatus.Maintenance)
        {
            return UserEndpoints.Validation("impact", "An incident's impact is Degraded, PartialOutage or MajorOutage.");
        }

        if (maintenance && (request.ScheduledStart is not { } start || request.ScheduledEnd is not { } end || end <= start || (end - start).TotalDays > 31))
        {
            return UserEndpoints.Validation("scheduledEnd", "Planned maintenance ends after it starts, at most 31 days later.");
        }

        Ticket? ticket = null;
        if (request.TicketId is { } ticketId)
        {
            ticket = await db.Tickets.AsNoTracking().Include(t => t.Incident).SingleOrDefaultAsync(t => t.Id == ticketId && t.Type == TicketType.Incident, cancellationToken);
            if (ticket is null || ticket.Incident?.IsMajor != true)
            {
                return UserEndpoints.Validation("ticketId", "Choose a major incident.");
            }
        }

        var components = (request.ComponentIds ?? (ticket is null ? [] : await StatusPageCore.ComponentsOfTicketAsync(db, ticket.Id, cancellationToken))).Distinct().ToList();
        if (await ComponentsProblemAsync(db, components, cancellationToken) is { } componentsProblem)
        {
            return componentsProblem;
        }

        var now = DateTimeOffset.UtcNow;
        var incident = new StatusIncident
        {
            Kind = request.Kind,
            Title = title,
            State = state,
            Impact = impact,
            ComponentIds = StatusPageCore.Json(components),
            TicketId = ticket?.Id,
            ScheduledStart = maintenance ? request.ScheduledStart : null,
            ScheduledEnd = maintenance ? request.ScheduledEnd : null,
            StartedAt = maintenance && state == StatusIncidentState.Scheduled ? request.ScheduledStart!.Value : now,
            CreatedById = user.Account?.Id,
        };
        db.StatusIncidents.Add(incident);
        var first = new StatusIncidentUpdate { StatusIncidentId = incident.Id, State = state, Body = body!, PostedById = user.Account?.Id, PostedAt = now };
        db.StatusIncidentUpdates.Add(first);
        // Task N4: subscribers get it.
        await StatusSubscriptions.QueueAsync(db, incident, first, now, cancellationToken);
        await StatusPageCore.FollowNoticesAsync(db, components, user.Account?.Id, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        var saved = await db.StatusIncidents.AsNoTracking().SingleAsync(i => i.Id == incident.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/status-incidents/{saved.Id}", (await IncidentResponsesAsync(db, [saved], cancellationToken))[0]);
    }

    internal static async Task<IResult> UpdateIncidentAsync(
        Guid id, UpdateStatusIncidentRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, StatusPageCache cache,
        CancellationToken cancellationToken)
    {
        var incident = await db.StatusIncidents.SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (incident is null)
        {
            return NotFound("status-incident");
        }

        if (!FormsCommon.Matches(http, incident.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        var title = FormsCommon.Clean(request.Title) ?? incident.Title;
        if ((title.En?.Length ?? 0) > StatusIncident.TitleMaxLength || (title.Ar?.Length ?? 0) > StatusIncident.TitleMaxLength)
        {
            return UserEndpoints.Validation("title", $"Keep the title to {StatusIncident.TitleMaxLength} characters.");
        }

        if (request.Impact is { } impact && (incident.Kind == StatusIncidentKind.Maintenance || impact is ComponentStatus.Operational or ComponentStatus.Maintenance))
        {
            return UserEndpoints.Validation("impact", "An incident's impact is Degraded, PartialOutage or MajorOutage; maintenance has none to choose.");
        }

        var before = StatusPageCore.Ids(incident.ComponentIds);
        var components = request.ComponentIds?.Distinct().ToList() ?? before;
        if (await ComponentsProblemAsync(db, components, cancellationToken) is { } componentsProblem)
        {
            return componentsProblem;
        }

        if (incident.Kind == StatusIncidentKind.Maintenance)
        {
            var start = request.ScheduledStart ?? incident.ScheduledStart;
            var end = request.ScheduledEnd ?? incident.ScheduledEnd;
            if (start is null || end is null || end <= start || (end.Value - start.Value).TotalDays > 31)
            {
                return UserEndpoints.Validation("scheduledEnd", "Planned maintenance ends after it starts, at most 31 days later.");
            }

            incident.ScheduledStart = start;
            incident.ScheduledEnd = end;
            if (incident.State == StatusIncidentState.Scheduled)
            {
                incident.StartedAt = start.Value;
            }
        }

        incident.Title = title;
        incident.Impact = request.Impact ?? incident.Impact;
        incident.ComponentIds = StatusPageCore.Json(components);
        var now = DateTimeOffset.UtcNow;
        incident.UpdatedAt = now;
        await StatusPageCore.FollowNoticesAsync(db, before.Concat(components), user.Account?.Id, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        return await GetIncidentAsync(id, http, db, cancellationToken);
    }

    internal static async Task<IResult> PostUpdateAsync(
        Guid id, PostStatusUpdateRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, StatusPageCache cache,
        CancellationToken cancellationToken)
    {
        var incident = await db.StatusIncidents.SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (incident is null)
        {
            return NotFound("status-incident");
        }

        var body = request.Body?.ToValue();
        if (BodyProblem(body) is { } problem)
        {
            return problem;
        }

        var state = request.State ?? incident.State;
        if (!StatusPageCore.StateFits(incident.Kind, state))
        {
            return UserEndpoints.Validation("state", incident.Kind == StatusIncidentKind.Maintenance
                ? "Maintenance is Scheduled, InProgress or Completed."
                : "An incident is Investigating, Identified, Monitoring or Resolved.");
        }

        await PostAsync(db, incident, state, body!, user.Account?.Id, null, DateTimeOffset.UtcNow, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        var saved = await db.StatusIncidents.AsNoTracking().SingleAsync(i => i.Id == id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/status-incidents/{id}", (await IncidentResponsesAsync(db, [saved], cancellationToken))[0]);
    }

    /// <summary>
    /// B1's requesters' update posted to the open status incidents of a major incident too, for
    /// holders of <c>statuspage.manage</c> while module 26 is licensed. Saving is the caller's.
    /// </summary>
    internal static async Task<bool> PostWithMajorIncidentAsync(
        ZelvoDbContext db, CurrentUser user, IServiceProvider services, Guid ticketId, LocalizedText body, Guid updateId, CancellationToken cancellationToken)
    {
        if (!user.Has(Permissions.StatusPageManage)
            || services.GetService<Zelvo.Licensing.ILicenseService>()?.IsModuleLicensed(Zelvo.Licensing.LicensedModules.StatusPage) == false)
        {
            return false;
        }

        var notices = await db.StatusIncidents.Where(i => i.TicketId == ticketId && i.ResolvedAt == null).ToListAsync(cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        foreach (var notice in notices)
        {
            await PostAsync(db, notice, notice.State, body, user.Account?.Id, updateId, now, cancellationToken).ConfigureAwait(false);
        }

        return notices.Count > 0;
    }

    /// <summary>Adds an update and moves the notice to <paramref name="state"/>, with its components following. Saving is the caller's.</summary>
    internal static async Task PostAsync(
        ZelvoDbContext db, StatusIncident incident, StatusIncidentState state, LocalizedText body, Guid? byId, Guid? majorUpdateId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (incident.State != state)
        {
            if (state == StatusIncidentState.InProgress && incident.State == StatusIncidentState.Scheduled)
            {
                incident.StartedAt = now;
            }

            incident.State = state;
            incident.ResolvedAt = incident.IsOver ? now : null;
        }

        incident.UpdatedAt = now;
        var update = new StatusIncidentUpdate
        {
            StatusIncidentId = incident.Id, State = state, Body = body, PostedById = byId, MajorIncidentUpdateId = majorUpdateId, PostedAt = now,
        };
        db.StatusIncidentUpdates.Add(update);
        // Task N4: subscribers get it.
        await StatusSubscriptions.QueueAsync(db, incident, update, now, cancellationToken).ConfigureAwait(false);
        await StatusPageCore.FollowNoticesAsync(db, StatusPageCore.Ids(incident.ComponentIds), byId, now, cancellationToken);
    }

    internal static async Task<List<StatusIncidentResponse>> IncidentResponsesAsync(ZelvoDbContext db, IReadOnlyList<StatusIncident> incidents, CancellationToken cancellationToken)
    {
        var componentIds = incidents.SelectMany(i => StatusPageCore.Ids(i.ComponentIds)).Distinct().ToList();
        var components = await db.StatusComponents.AsNoTracking().Where(c => componentIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var ids = incidents.Select(i => i.Id).ToList();
        var updates = (await db.StatusIncidentUpdates.AsNoTracking().Where(u => ids.Contains(u.StatusIncidentId)).ToListAsync(cancellationToken))
            .GroupBy(u => u.StatusIncidentId).ToDictionary(g => g.Key, g => g.OrderByDescending(u => u.PostedAt).ToList());
        var posterIds = updates.Values.SelectMany(u => u).Select(u => u.PostedById).OfType<Guid>().Distinct().ToList();
        var posters = await db.Users.AsNoTracking().Where(u => posterIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);
        var ticketIds = incidents.Select(i => i.TicketId).OfType<Guid>().ToList();
        var numbers = await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Number, cancellationToken);
        return [.. incidents.Select(i => new StatusIncidentResponse(
            i.Id, i.Kind, LocalizedTextDto.From(i.Title), i.State, i.Impact,
            [.. StatusPageCore.Ids(i.ComponentIds).Where(components.ContainsKey).Select(c => new NamedComponent(c, LocalizedTextDto.From(components[c].Name)))],
            i.TicketId, i.TicketId is { } t ? numbers.GetValueOrDefault(t) : null, i.ScheduledStart, i.ScheduledEnd, i.StartedAt, i.ResolvedAt,
            [.. (updates.GetValueOrDefault(i.Id) ?? []).Select(u => new StatusIncidentUpdateResponse(
                u.Id, u.State, LocalizedTextDto.From(u.Body), u.PostedById is { } p ? posters.GetValueOrDefault(p) : null, u.PostedAt, u.MajorIncidentUpdateId is not null))],
            i.CreatedAt, $"\"{i.Version}\""))];
    }

    internal static async Task<IResult> GetSettingsAsync(HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, CancellationToken cancellationToken)
    {
        var value = await settings.GetAsync(StatusPageSettings.Page, cancellationToken);
        var hosts = await db.TenantDomains.AsNoTracking().Where(d => d.Status == DomainStatus.Verified).OrderBy(d => d.Host).Select(d => d.Host).ToListAsync(cancellationToken);
        var etag = $"\"{(await settings.LastChangedAsync([StatusPageSettings.Page], cancellationToken))?.ToUnixTimeMilliseconds() ?? 0}\"";
        http.Response.Headers.ETag = etag;
        return TypedResults.Ok(new StatusPageSettingsResponse(value.Enabled, value.AutomaticPublishing, value.Host, hosts, etag));
    }

    internal static async Task<IResult> PutSettingsAsync(
        StatusPageSettingsRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, ITenantContext tenant, StatusPageCache cache,
        CancellationToken cancellationToken)
    {
        if (user.ClientId is not null)
        {
            return ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "Only the organisation changes the status page's settings.");
        }

        var etag = $"\"{(await settings.LastChangedAsync([StatusPageSettings.Page], cancellationToken))?.ToUnixTimeMilliseconds() ?? 0}\"";
        if (http.Request.Headers.IfMatch.Count > 0 && http.Request.Headers.IfMatch.ToString().Trim() != etag)
        {
            return FormsCommon.VersionMismatch();
        }

        var host = string.IsNullOrWhiteSpace(request.Host) ? null : request.Host.Trim().TrimEnd('.').ToLowerInvariant();
        if (host is not null && !await db.TenantDomains.AnyAsync(d => d.Host == host && d.Status == DomainStatus.Verified, cancellationToken))
        {
            return UserEndpoints.Validation("host", "Choose one of the tenant's verified custom domains (Settings → Branding).");
        }

        await settings.SetAsync(StatusPageSettings.Page, new StatusPageSettingsValue(request.Enabled, request.AutomaticPublishing, host), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        cache.Forget(tenant.TenantId!.Value);
        return await GetSettingsAsync(http, db, settings, cancellationToken);
    }
}
