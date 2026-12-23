using System.Text;
using System.Xml;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Tenancy;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Notifications;
using Zelvo.Search;
using Zelvo.Tickets;
using Zelvo.Tickets.Sla;

namespace Zelvo.Api.StatusPage;

/// <summary>An outage shown in the portal before a ticket is raised (task N3).</summary>
/// <param name="Id">The status incident.</param>
/// <param name="Kind">Incident, or maintenance under way.</param>
/// <param name="Title">Public title.</param>
/// <param name="State">Where it is.</param>
/// <param name="Impact">The status it gives its components.</param>
/// <param name="Components">The components' public names.</param>
/// <param name="StartedAt">When it started.</param>
/// <param name="LatestUpdate">The newest update.</param>
/// <param name="CanJoin">The caller is signed in and may say "I am affected too": the outage has an open major incident.</param>
/// <param name="JoinedNumber">The number of the caller's own incident under the major incident, once they joined it.</param>
internal sealed record PortalOutageResponse(
    Guid Id, StatusIncidentKind Kind, LocalizedTextDto Title, StatusIncidentState State, ComponentStatus Impact, IReadOnlyList<LocalizedTextDto> Components,
    DateTimeOffset StartedAt, LocalizedTextDto? LatestUpdate, bool CanJoin, string? JoinedNumber);

/// <summary>The caller's incident under the major incident.</summary>
/// <param name="TicketId">Their incident.</param>
/// <param name="Number">Its number.</param>
/// <param name="Created">False when they had joined already.</param>
internal sealed record AffectedResponse(Guid TicketId, string Number, bool Created);

/// <summary>
/// The public status page (module 26, task N3; decision 6): the summary as JSON and an Atom feed,
/// served without sign-in and kept 30 seconds per tenant, with no personal data; and the portal's
/// outage notice with "I am affected too" (decision 9), which adds the signed-in person to the major
/// incident as a child incident without a new triage.
/// </summary>
internal static class StatusPagePublicEndpoints
{
    /// <summary>Most entries of the feed.</summary>
    public const int FeedEntries = 50;

    public static RouteGroupBuilder MapStatusPagePublicEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/public/status", SummaryAsync).WithTags("Status page").WithName("GetPublicStatus")
            .WithSummary("The public status page, open to visitors: each component's status by group, incidents and maintenance under way, planned maintenance and 90 days of history, in English and Arabic. No personal data; kept 30 seconds. 404 status-page-off while Settings → Status page has it off.")
            .AllowAnonymousAccess().Produces<PublicStatusResponse>();
        group.MapGet("/public/status/feed", FeedAsync).WithTags("Status page").WithName("GetPublicStatusFeed")
            .WithSummary("The status page's updates of the last 90 days as an Atom feed (application/atom+xml), in English or Arabic (?lang=ar). Open to visitors.")
            .AllowAnonymousAccess().Produces<string>(StatusCodes.Status200OK, "application/atom+xml");
        group.MapGet("/portal/outages", OutagesAsync).WithTags("Status page").WithName("ListPortalOutages")
            .WithSummary("Active outages for the portal's notice before a ticket is raised: open status incidents and maintenance under way, all or those matching a category (its own, above or below), a catalog service's categories or a configuration item. Open to visitors; signed-in people see whether they may say they are affected too. Empty while the status page is off.")
            .AllowAnonymousAccess().Produces<IReadOnlyList<PortalOutageResponse>>();
        group.MapPost("/portal/outages/{id:guid}/affected", AffectedAsync).WithTags("Status page").WithName("JoinPortalOutage")
            .WithSummary("\"I am affected too\" (decision 9): the signed-in person joins the outage's major incident as a child incident (its group, category and priority; no new triage), so they receive its updates. Answers their incident; once only (200 when they had joined already). 409 cannot-join without an open major incident.")
            .RequirePerson().RequireTenant().Produces<AffectedResponse>(StatusCodes.Status201Created);
        return group;
    }

    private static IResult Off() => ApiProblem.Create(StatusCodes.Status404NotFound, "status-page-off", "This organisation does not show a status page.");

    private static async Task<PublicStatusResponse?> LoadAsync(ZelvoDbContext db, TenantSettingsStore settings, ITenantContext tenant, StatusPageCache cache, TimeProvider time,
        CancellationToken cancellationToken) =>
        await cache.GetAsync(tenant.TenantId!.Value, tenant.Clients.OneClient, async () =>
        {
            var page = await settings.GetAsync(StatusPageSettings.Page, cancellationToken).ConfigureAwait(false);
            return page.Enabled ? await StatusPageCore.SummaryAsync(db, page, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) : null;
        }).ConfigureAwait(false);

    internal static async Task<IResult> SummaryAsync(
        HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, ITenantContext tenant, StatusPageCache cache, TimeProvider time, CancellationToken cancellationToken)
    {
        var summary = await LoadAsync(db, settings, tenant, cache, time, cancellationToken);
        if (summary is null)
        {
            return Off();
        }

        http.Response.Headers.CacheControl = "public, max-age=30";
        return TypedResults.Ok(summary);
    }

    internal static async Task<IResult> FeedAsync(
        string? lang, HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, ITenantContext tenant, StatusPageCache cache, TimeProvider time,
        NotificationOptions options, CancellationToken cancellationToken)
    {
        var summary = await LoadAsync(db, settings, tenant, cache, time, cancellationToken);
        if (summary is null)
        {
            return Off();
        }

        var language = lang == LocalizedText.Arabic ? LocalizedText.Arabic : LocalizedText.English;
        var name = await db.Tenants.AsNoTracking().Where(t => t.Id == tenant.TenantId).Select(t => t.Name).SingleAsync(cancellationToken);
        var page = PageUrl(summary.Host, options.WebUrl, language);
        var xml = Feed(summary, Text(name, language) ?? tenant.Slug ?? "Status", language, page);
        http.Response.Headers.CacheControl = "public, max-age=30";
        return TypedResults.Text(xml, "application/atom+xml; charset=utf-8");
    }

    /// <summary>The public page's address: the page's own host, else the installation's web address.</summary>
    public static Uri PageUrl(string? host, Uri webUrl, string language) =>
        host is null ? new Uri(webUrl, $"{language}/status") : new Uri($"https://{host}/{language}/status");

    private static string? Text(LocalizedText text, string language) => language == LocalizedText.Arabic ? text.Ar ?? text.En : text.En ?? text.Ar;

    private static string? Text(LocalizedTextDto text, string language) => language == LocalizedText.Arabic ? text.Ar ?? text.En : text.En ?? text.Ar;

    /// <summary>The Atom feed of a summary's updates, newest first.</summary>
    public static string Feed(PublicStatusResponse summary, string organisation, string language, Uri page)
    {
        var arabic = language == LocalizedText.Arabic;
        var entries = summary.Active.Concat(summary.Upcoming).Concat(summary.History)
            .SelectMany(n => n.Updates.Select(u => (Notice: n, Update: u)))
            .OrderByDescending(e => e.Update.PostedAt).Take(FeedEntries).ToList();
        var builder = new StringBuilder();
        using (var writer = XmlWriter.Create(builder, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = false, Encoding = Encoding.UTF8 }))
        {
            const string atom = "http://www.w3.org/2005/Atom";
            writer.WriteStartElement("feed", atom);
            writer.WriteAttributeString("xml", "lang", null, language);
            writer.WriteElementString("title", atom, arabic ? $"حالة الخدمات - {organisation}" : $"{organisation} service status");
            writer.WriteElementString("id", atom, page.AbsoluteUri);
            writer.WriteElementString("updated", atom, XmlConvert.ToString((entries.Count > 0 ? entries[0].Update.PostedAt : summary.UpdatedAt).UtcDateTime, XmlDateTimeSerializationMode.Utc));
            writer.WriteStartElement("link", atom);
            writer.WriteAttributeString("href", page.AbsoluteUri);
            writer.WriteEndElement();
            writer.WriteStartElement("author", atom);
            writer.WriteElementString("name", atom, organisation);
            writer.WriteEndElement();
            foreach (var (notice, update) in entries)
            {
                writer.WriteStartElement("entry", atom);
                var title = Text(notice.Title, language) ?? string.Empty;
                var state = Text(StatusPageCore.StateName(update.State), language);
                writer.WriteElementString("title", atom, $"{title} - {state}");
                writer.WriteElementString("id", atom, $"urn:zelvo:status:{notice.Id}:{update.PostedAt.ToUnixTimeMilliseconds()}");
                writer.WriteElementString("updated", atom, XmlConvert.ToString(update.PostedAt.UtcDateTime, XmlDateTimeSerializationMode.Utc));
                writer.WriteStartElement("link", atom);
                writer.WriteAttributeString("href", $"{page.AbsoluteUri}#notice-{notice.Id}");
                writer.WriteEndElement();
                writer.WriteStartElement("content", atom);
                writer.WriteAttributeString("type", "text");
                writer.WriteString(Text(update.Body, language) ?? string.Empty);
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        // XmlWriter over a StringBuilder declares UTF-16; the response is UTF-8.
        return builder.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"", StringComparison.Ordinal);
    }

    internal static async Task<IResult> OutagesAsync(
        Guid? categoryId, Guid? serviceId, Guid? configurationItemId, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, CancellationToken cancellationToken)
    {
        if (!(await settings.GetAsync(StatusPageSettings.Page, cancellationToken)).Enabled)
        {
            return TypedResults.Ok(Array.Empty<PortalOutageResponse>());
        }

        return TypedResults.Ok(await OutageResponsesAsync(db, user, await StatusPageCore.OutagesAsync(db, categoryId, serviceId, configurationItemId, cancellationToken), cancellationToken));
    }

    internal static async Task<List<PortalOutageResponse>> OutageResponsesAsync(ZelvoDbContext db, CurrentUser user, IReadOnlyList<StatusIncident> outages, CancellationToken cancellationToken)
    {
        var componentIds = outages.SelectMany(o => StatusPageCore.Ids(o.ComponentIds)).Distinct().ToList();
        var names = await db.StatusComponents.AsNoTracking().Where(c => componentIds.Contains(c.Id) && c.Active).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var ids = outages.Select(o => o.Id).ToList();
        var latest = (await db.StatusIncidentUpdates.AsNoTracking().Where(u => ids.Contains(u.StatusIncidentId)).ToListAsync(cancellationToken))
            .GroupBy(u => u.StatusIncidentId).ToDictionary(g => g.Key, g => g.MaxBy(u => u.PostedAt)!.Body);
        var tickets = outages.Select(o => o.TicketId).OfType<Guid>().ToList();
        var open = await db.Tickets.AsNoTracking().Where(t => tickets.Contains(t.Id) && t.State != TicketState.Resolved && t.State != TicketState.Closed && t.ParentId == null)
            .Select(t => new { t.Id, t.RequesterId }).ToDictionaryAsync(t => t.Id, t => t.RequesterId, cancellationToken);
        var person = user.Account?.Id;
        var joined = person is { } p
            ? await db.Tickets.AsNoTracking().Where(t => t.ParentId != null && tickets.Contains(t.ParentId.Value) && t.RequesterId == p)
                .OrderByDescending(t => t.CreatedAt).Select(t => new { Parent = t.ParentId!.Value, t.Number }).ToListAsync(cancellationToken)
            : [];
        return [.. outages.Select(o => new PortalOutageResponse(
            o.Id, o.Kind, LocalizedTextDto.From(o.Title), o.State, o.Impact,
            [.. StatusPageCore.Ids(o.ComponentIds).Where(names.ContainsKey).Select(c => LocalizedTextDto.From(names[c]))], o.StartedAt,
            latest.TryGetValue(o.Id, out var body) ? LocalizedTextDto.From(body) : null,
            person is not null && o.Kind == StatusIncidentKind.Incident && o.TicketId is { } t && open.TryGetValue(t, out var requester) && requester != person,
            o.TicketId is { } tt ? joined.FirstOrDefault(j => j.Parent == tt)?.Number : null))];
    }

    internal static async Task<IResult> AffectedAsync(
        Guid id, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, TenantSettingsStore settings, ISearchIndexer indexer, Data.Auditing.IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var outage = await db.StatusIncidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (outage is null || !(await settings.GetAsync(StatusPageSettings.Page, cancellationToken)).Enabled)
        {
            return Forms.FormsCommon.NotFound("status-incident");
        }

        var person = user.Account!;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        Ticket? major = null;
        if (outage.TicketId is { } ticketId && outage.Kind == StatusIncidentKind.Incident && !outage.IsOver)
        {
            // The major incident's row stays locked until the child is saved, so a double click joins once.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM tickets WHERE id = {ticketId} FOR UPDATE", cancellationToken);
            major = await db.Tickets.Include(t => t.Incident).SingleOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
        }

        if (major is null || major.State is TicketState.Resolved or TicketState.Closed || major.ParentId is not null || major.Incident?.IsMajor != true)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "cannot-join", "This outage has no open major incident to join. Report an incident instead.");
        }

        if (major.RequesterId == person.Id)
        {
            return TypedResults.Ok(new AffectedResponse(major.Id, major.Number, false));
        }

        var existing = await db.Tickets.AsNoTracking().Where(t => t.ParentId == major.Id && t.RequesterId == person.Id).OrderByDescending(t => t.CreatedAt)
            .Select(t => new { t.Id, t.Number }).FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return TypedResults.Ok(new AffectedResponse(existing.Id, existing.Number, false));
        }

        var language = person.PreferredLanguage is { } preferred ? preferred
            : await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken);
        var title = Text(outage.Title, language) ?? major.Title;
        var now = DateTimeOffset.UtcNow;
        var intake = new IncidentIntake(db, indexer, new SlaTracker(db, audit));
        var child = await intake.CreateAsync(tenant.TenantId!.Value, new IncidentIntakeRequest(
            title, language == LocalizedText.Arabic ? "أُبلغ من صفحة الحالة: أنا متأثر أيضًا." : "Reported from the status page: I am affected too.",
            TicketChannel.Portal, person.Id, CreatedById: person.Id, CategoryId: major.CategoryId, GroupId: major.GroupId,
            Impact: major.Incident.Impact, Urgency: major.Incident.Urgency, ParentId: major.Id), now, cancellationToken);
        audit.Add(Data.Auditing.AuditCategory.Create, "statuspage.affected-too", "ticket", child.Id.ToString(),
            new Dictionary<string, object?> { ["statusIncidentId"] = outage.Id, ["parentId"] = major.Id });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/my-tickets/{child.Id}", new AffectedResponse(child.Id, child.Number, true));
    }

    /// <summary>
    /// The virtual agent's outage notice (task N3): before it answers a new chat, the active outages
    /// in the chat's language, so a person sees them before a ticket is raised; none while the status
    /// page is off or there are none.
    /// </summary>
    public static async Task<string?> AssistantNoticeAsync(ZelvoDbContext db, TenantSettingsStore settings, string language, CancellationToken cancellationToken)
    {
        if (!(await settings.GetAsync(StatusPageSettings.Page, cancellationToken).ConfigureAwait(false)).Enabled)
        {
            return null;
        }

        var outages = await StatusPageCore.OutagesAsync(db, null, null, null, cancellationToken).ConfigureAwait(false);
        if (outages.Count == 0)
        {
            return null;
        }

        var arabic = language == LocalizedText.Arabic;
        var lines = outages.Take(5).Select(o => $"- {Text(o.Title, language)} ({Text(StatusPageCore.StateName(o.State), language)})");
        return (arabic ? "تنبيه: نعمل حاليًا على ما يلي، ويمكنكم متابعة التحديثات في صفحة الحالة:" : "Please note: we are currently working on the following. You can follow the updates on our status page:")
            + "\n" + string.Join("\n", lines);
    }
}
