using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Conventions;
using Zelvo.Api.Identity;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Branding;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Localization;
using Zelvo.Data.StatusPage;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.StatusPage;

/// <summary>Settings → Status page (task N3): on or off, automatic publishing and the page's own host.</summary>
/// <param name="Enabled">The public page is shown (off by default).</param>
/// <param name="AutomaticPublishing">Zelvo publishes its suggested statuses itself instead of waiting for a person (decision 7: off by default).</param>
/// <param name="Host">A verified custom domain of the tenant that shows the status page at its root, for example <c>status.example.ae</c>.</param>
public sealed record StatusPageSettingsValue(bool Enabled, bool AutomaticPublishing, string? Host)
{
    /// <summary>Off.</summary>
    public static StatusPageSettingsValue Default { get; } = new(false, false, null);

    /// <summary>A host that could be a DNS name.</summary>
    public bool IsValid() => Host is null || (Host.Length <= TenantDomain.HostMaxLength && string.Equals(Host, Host.Trim().ToLowerInvariant(), StringComparison.Ordinal) && Host.Contains('.'));
}

/// <summary>The status page's settings.</summary>
internal static class StatusPageSettings
{
    public static SettingDefinition<StatusPageSettingsValue> Page { get; } =
        new("statuspage.settings", StatusPageSettingsValue.Default, Permissions.StatusPageManage, v => v.IsValid());
}

/// <summary>What Zelvo suggests for a component and why.</summary>
internal sealed record ComponentSuggestion(ComponentStatus Status, Guid? TicketId, Guid? AlertGroupId);

/// <summary>
/// The status page's rules (module 26, task N3): which components open major incidents touch and the
/// status that suggests, component statuses following status incidents and maintenance notices, the
/// active outages the portal shows, and the public summary kept for a few seconds per tenant.
/// </summary>
internal static class StatusPageCore
{
    /// <summary>How far impact traversal looks from an incident's configuration items.</summary>
    public const int ImpactDepth = 10;

    /// <summary>Days of history on the public page.</summary>
    public const int HistoryDays = 90;

    /// <summary>How bad a status is, for "the worst of".</summary>
    public static int Rank(ComponentStatus status) => status switch
    {
        ComponentStatus.MajorOutage => 4,
        ComponentStatus.PartialOutage => 3,
        ComponentStatus.Degraded => 2,
        ComponentStatus.Maintenance => 1,
        _ => 0,
    };

    public static ComponentStatus Worst(IEnumerable<ComponentStatus> statuses) =>
        statuses.DefaultIfEmpty(ComponentStatus.Operational).MaxBy(Rank);

    /// <summary>The status a major incident of a priority suggests: P1 a major outage, P2 a partial one, others degraded.</summary>
    public static ComponentStatus OfPriority(int priority) => priority switch
    {
        <= 1 => ComponentStatus.MajorOutage,
        2 => ComponentStatus.PartialOutage,
        _ => ComponentStatus.Degraded,
    };

    public static List<Guid> Ids(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<Guid>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string Json(IEnumerable<Guid> ids) => JsonSerializer.Serialize(ids.Distinct().ToList());

    /// <summary>Whether a notice gives its components its impact now: open incidents, and maintenance under way.</summary>
    public static bool InForce(StatusIncident incident) =>
        incident.Kind == StatusIncidentKind.Incident ? !incident.IsOver : incident.State == StatusIncidentState.InProgress;

    /// <summary>The states a notice of a kind may take.</summary>
    public static bool StateFits(StatusIncidentKind kind, StatusIncidentState state) => kind == StatusIncidentKind.Incident
        ? state is StatusIncidentState.Investigating or StatusIncidentState.Identified or StatusIncidentState.Monitoring or StatusIncidentState.Resolved
        : state is StatusIncidentState.Scheduled or StatusIncidentState.InProgress or StatusIncidentState.Completed;

    /// <summary>Configuration items a fault of <paramref name="start"/> reaches, the start included.</summary>
    public static async Task<HashSet<Guid>> ReachAsync(ZelvoDbContext db, IReadOnlyCollection<Guid> start, CancellationToken cancellationToken)
    {
        var reached = new HashSet<Guid>(start);
        if (start.Count > 0)
        {
            foreach (var item in (await CmdbGraph.ImpactAsync(db, start, ImpactDepth, cancellationToken).ConfigureAwait(false)).Items)
            {
                reached.Add(item.Id);
            }
        }

        return reached;
    }

    /// <summary>The components an incident's configuration items touch (directly or through what depends on them).</summary>
    public static async Task<List<Guid>> ComponentsOfTicketAsync(ZelvoDbContext db, Guid ticketId, CancellationToken cancellationToken)
    {
        var items = await db.TicketConfigurationItems.AsNoTracking().Where(l => l.TicketId == ticketId).Select(l => l.ConfigurationItemId).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var reached = await ReachAsync(db, items, cancellationToken).ConfigureAwait(false);
        return await db.StatusComponents.AsNoTracking().Where(c => reached.Contains(c.ConfigurationItemId)).OrderBy(c => c.SortOrder).Select(c => c.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Zelvo's suggested status of each component (decision 7): the worst of the open major incidents
    /// on it or on what it runs on (P1 major outage, P2 partial outage, otherwise degraded) and of
    /// maintenance notices under way, and (task N4) of N1's open critical and high alert groups;
    /// operational without any.
    /// </summary>
    public static async Task<Dictionary<Guid, ComponentSuggestion>> SuggestAsync(
        ZelvoDbContext db, IReadOnlyList<StatusComponent> components, CancellationToken cancellationToken)
    {
        var suggestions = components.ToDictionary(c => c.Id, _ => new ComponentSuggestion(ComponentStatus.Operational, null, null));
        var byItem = components.GroupBy(c => c.ConfigurationItemId).ToDictionary(g => g.Key, g => g.Select(c => c.Id).ToList());
        void Offer(Guid componentId, ComponentSuggestion suggestion)
        {
            if (Rank(suggestion.Status) > Rank(suggestions[componentId].Status))
            {
                suggestions[componentId] = suggestion;
            }
        }

        var majors = await db.Tickets.AsNoTracking()
            .Where(t => t.Type == TicketType.Incident && t.Incident!.IsMajor && t.State != TicketState.Resolved && t.State != TicketState.Closed)
            .Select(t => new { t.Id, t.Incident!.Priority }).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var major in majors.OrderBy(m => m.Priority))
        {
            var items = await db.TicketConfigurationItems.AsNoTracking().Where(l => l.TicketId == major.Id).Select(l => l.ConfigurationItemId)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var item in await ReachAsync(db, items, cancellationToken).ConfigureAwait(false))
            {
                foreach (var componentId in byItem.GetValueOrDefault(item) ?? [])
                {
                    Offer(componentId, new ComponentSuggestion(OfPriority(major.Priority), major.Id, null));
                }
            }
        }

        // Task N4: open alert groups (N1) on an item: critical ones suggest a partial outage, high ones degraded.
        var groups = await db.AlertGroups.AsNoTracking()
            .Where(g => g.State != Data.Events.AlertGroupState.Cleared && g.RootConfigurationItemId != null
                && g.Outcome != Data.Events.AlertGroupOutcome.Ignored && g.Outcome != Data.Events.AlertGroupOutcome.Suppressed
                && (g.Severity == Data.Events.AlertSeverity.Critical || g.Severity == Data.Events.AlertSeverity.High))
            .Select(g => new { g.Id, g.Severity, Item = g.RootConfigurationItemId!.Value }).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var group in groups.OrderBy(g => g.Severity))
        {
            var status = group.Severity == Data.Events.AlertSeverity.Critical ? ComponentStatus.PartialOutage : ComponentStatus.Degraded;
            foreach (var item in await ReachAsync(db, [group.Item], cancellationToken).ConfigureAwait(false))
            {
                foreach (var componentId in byItem.GetValueOrDefault(item) ?? [])
                {
                    Offer(componentId, new ComponentSuggestion(status, null, group.Id));
                }
            }
        }

        var maintenance = await db.StatusIncidents.AsNoTracking()
            .Where(i => i.Kind == StatusIncidentKind.Maintenance && i.State == StatusIncidentState.InProgress).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var notice in maintenance)
        {
            foreach (var componentId in Ids(notice.ComponentIds).Where(suggestions.ContainsKey))
            {
                Offer(componentId, new ComponentSuggestion(ComponentStatus.Maintenance, null, null));
            }
        }

        return suggestions;
    }

    /// <summary>
    /// Looks again at every component: a suggestion that differs from the published status waits
    /// for a person, or is published at once when the tenant publishes automatically. A dismissed
    /// suggestion is not made again until Zelvo's suggestion changes. Saving is the caller's.
    /// Returns how many statuses changed and how many suggestions wait.
    /// </summary>
    public static async Task<(int Published, int Waiting)> RefreshAsync(ZelvoDbContext db, TenantSettingsStore settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var page = await settings.GetAsync(StatusPageSettings.Page, cancellationToken).ConfigureAwait(false);
        var components = await db.StatusComponents.Where(c => c.Active).ToListAsync(cancellationToken).ConfigureAwait(false);
        var suggestions = await SuggestAsync(db, components, cancellationToken).ConfigureAwait(false);
        var (published, waiting) = (0, 0);
        foreach (var component in components)
        {
            var suggestion = suggestions[component.Id];
            if (suggestion.Status == component.Status)
            {
                Clear(component);
                component.DismissedStatus = null;
                continue;
            }

            if (component.DismissedStatus is { } dismissed && dismissed == suggestion.Status)
            {
                Clear(component);
                continue;
            }

            component.DismissedStatus = null;
            if (page.AutomaticPublishing)
            {
                Publish(component, suggestion.Status, null, now);
                published++;
                continue;
            }

            if (component.SuggestedStatus != suggestion.Status || component.SuggestedByTicketId != suggestion.TicketId || component.SuggestedByAlertGroupId != suggestion.AlertGroupId)
            {
                component.SuggestedStatus = suggestion.Status;
                component.SuggestedByTicketId = suggestion.TicketId;
                component.SuggestedByAlertGroupId = suggestion.AlertGroupId;
                component.SuggestedAt = now;
            }

            waiting++;
        }

        return (published, waiting);
    }

    /// <summary>Publishes a status (and drops the suggestion).</summary>
    public static void Publish(StatusComponent component, ComponentStatus status, Guid? byId, DateTimeOffset now)
    {
        if (component.Status != status)
        {
            component.Status = status;
            component.StatusChangedAt = now;
            component.StatusChangedById = byId;
            component.UpdatedAt = now;
        }

        Clear(component);
    }

    private static void Clear(StatusComponent component)
    {
        component.SuggestedStatus = null;
        component.SuggestedByTicketId = null;
        component.SuggestedByAlertGroupId = null;
        component.SuggestedAt = null;
    }

    /// <summary>
    /// After a notice changed: its components (now and before) show the worst impact of the notices
    /// in force on them, or operational when none is. Saving is the caller's.
    /// </summary>
    public static async Task FollowNoticesAsync(ZelvoDbContext db, IEnumerable<Guid> componentIds, Guid? byId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var ids = componentIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var notices = await db.StatusIncidents.Where(i => i.ResolvedAt == null).ToListAsync(cancellationToken).ConfigureAwait(false);
        // The tracked copies, so a notice changed in this request counts as it is now.
        notices = [.. notices.Select(n => db.StatusIncidents.Local.FirstOrDefault(l => l.Id == n.Id) ?? n)];
        foreach (var local in db.StatusIncidents.Local.Where(l => notices.All(n => n.Id != l.Id)))
        {
            notices.Add(local);
        }

        var components = await db.StatusComponents.Where(c => ids.Contains(c.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var component in components)
        {
            var status = Worst(notices.Where(n => InForce(n) && Ids(n.ComponentIds).Contains(component.Id)).Select(n => n.Impact));
            Publish(component, status, byId, now);
        }
    }

    /// <summary>The tenant's time zone (its default business calendar's, as reports use).</summary>
    public static async Task<TimeZoneInfo> TimeZoneAsync(ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var id = await db.BusinessCalendars.AsNoTracking().Where(c => c.IsDefault).Select(c => c.TimeZone).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? Data.Sla.BusinessCalendar.DefaultTimeZone;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>The public summary (no personal data): components by group, notices in force, planned maintenance and 90 days of history.</summary>
    public static async Task<PublicStatusResponse> SummaryAsync(ZelvoDbContext db, StatusPageSettingsValue page, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var components = await db.StatusComponents.AsNoTracking().Where(c => c.Active).OrderBy(c => c.SortOrder).ThenBy(c => c.CreatedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var since = now.AddDays(-HistoryDays);
        var notices = await db.StatusIncidents.AsNoTracking()
            .Where(i => i.ResolvedAt == null || i.ResolvedAt >= since).OrderByDescending(i => i.StartedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        var noticeIds = notices.Select(n => n.Id).ToList();
        var updates = (await db.StatusIncidentUpdates.AsNoTracking().Where(u => noticeIds.Contains(u.StatusIncidentId)).ToListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(u => u.StatusIncidentId).ToDictionary(g => g.Key, g => g.OrderByDescending(u => u.PostedAt).ToList());
        var shown = components.Select(c => c.Id).ToHashSet();
        PublicStatusIncident Of(StatusIncident n) => new(
            n.Id, n.Kind, LocalizedTextDto.From(n.Title), n.State, n.Impact, [.. Ids(n.ComponentIds).Where(shown.Contains)], n.StartedAt,
            n.ScheduledStart, n.ScheduledEnd, n.ResolvedAt,
            [.. (updates.GetValueOrDefault(n.Id) ?? []).Select(u => new PublicStatusUpdate(u.State, LocalizedTextDto.From(u.Body), u.PostedAt))]);

        var zone = await TimeZoneAsync(db, cancellationToken).ConfigureAwait(false);
        DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var today = Day(now);
        var first = today.AddDays(-(HistoryDays - 1));
        var days = new Dictionary<Guid, Dictionary<DateOnly, ComponentStatus>>();
        foreach (var notice in notices.Where(n => n.Kind == StatusIncidentKind.Incident || n.State != StatusIncidentState.Scheduled))
        {
            var from = Day(notice.StartedAt) < first ? first : Day(notice.StartedAt);
            var to = notice.ResolvedAt is { } end ? Day(end) : today;
            foreach (var componentId in Ids(notice.ComponentIds).Where(shown.Contains))
            {
                var map = days.TryGetValue(componentId, out var known) ? known : days[componentId] = [];
                for (var day = from; day <= to && day <= today; day = day.AddDays(1))
                {
                    map[day] = Worst([map.GetValueOrDefault(day, ComponentStatus.Operational), notice.Impact]);
                }
            }
        }

        var groups = components.GroupBy(c => (c.Group.En ?? string.Empty, c.Group.Ar ?? string.Empty))
            .Select(g => new PublicComponentGroup(
                g.First().Group.HasAnyValue ? LocalizedTextDto.From(g.First().Group) : null,
                [.. g.Select(c => new PublicComponent(c.Id, LocalizedTextDto.From(c.Name), LocalizedTextDto.From(c.Description), c.Status,
                    [.. (days.GetValueOrDefault(c.Id) ?? []).OrderBy(d => d.Key).Select(d => new PublicStatusDay(d.Key, d.Value))]))]))
            .ToList();
        // Task N4: the channels visitors may subscribe by (email always; SMS and WhatsApp with the tenant's E3 channels).
        var kinds = await db.MessagingChannels.AsNoTracking().Where(c => c.Active).Select(c => c.Kind).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        List<SubscriptionChannel> channels = [SubscriptionChannel.Email];
        if (kinds.Contains(Data.Channels.MessagingKind.Sms))
        {
            channels.Add(SubscriptionChannel.Sms);
        }

        if (kinds.Contains(Data.Channels.MessagingKind.WhatsApp))
        {
            channels.Add(SubscriptionChannel.WhatsApp);
        }

        // When anything shown last changed (stable between changes, so the static copy is published only when it changes).
        var changes = components.Select(c => c.StatusChangedAt).Concat(components.Select(c => c.UpdatedAt)).Concat(notices.Select(n => n.UpdatedAt))
            .Concat(updates.Values.SelectMany(u => u).Select(u => u.PostedAt)).ToList();
        var updatedAt = changes.Count > 0 ? changes.Max() : now;
        return new PublicStatusResponse(
            Worst(components.Select(c => c.Status)), updatedAt, groups,
            [.. notices.Where(n => !n.IsOver && n.State != StatusIncidentState.Scheduled).Select(Of)],
            [.. notices.Where(n => n.State == StatusIncidentState.Scheduled).OrderBy(n => n.ScheduledStart).Select(Of)],
            [.. notices.Where(n => n.IsOver).OrderByDescending(n => n.ResolvedAt).Select(Of)],
            page.Host, first, today, zone.Id, channels);
    }

    /// <summary>
    /// The active outages the portal shows before a ticket is raised (task N3): open status
    /// incidents and maintenance under way, all of them, or those matching a category (its own,
    /// above or below), a catalog service's categories, or a configuration item (a component, an item
    /// of the major incident, or one its fault reaches).
    /// </summary>
    public static async Task<List<StatusIncident>> OutagesAsync(
        ZelvoDbContext db, Guid? categoryId, Guid? serviceId, Guid? configurationItemId, CancellationToken cancellationToken)
    {
        var active = (await db.StatusIncidents.AsNoTracking().Where(i => i.ResolvedAt == null).OrderByDescending(i => i.StartedAt).ToListAsync(cancellationToken)
            .ConfigureAwait(false)).Where(InForce).ToList();
        if (active.Count == 0 || (categoryId is null && serviceId is null && configurationItemId is null))
        {
            return active;
        }

        var categories = new HashSet<Guid>();
        if (categoryId is { } category)
        {
            categories.Add(category);
        }

        if (serviceId is { } service)
        {
            foreach (var id in await db.CatalogServices.AsNoTracking().Where(s => s.Id == service).Select(s => s.CategoryIds).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? [])
            {
                categories.Add(id);
            }
        }

        var tree = await db.Categories.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToDictionaryAsync(c => c.Id, c => c.ParentId, cancellationToken).ConfigureAwait(false);
        IEnumerable<Guid> Up(Guid id)
        {
            for (Guid? at = id; at is { } current && tree.ContainsKey(current); at = tree[current])
            {
                yield return current;
            }
        }

        var line = categories.SelectMany(Up).ToHashSet();
        var tickets = active.Select(a => a.TicketId).OfType<Guid>().ToList();
        var ticketCategories = await db.Tickets.AsNoTracking().Where(t => tickets.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.CategoryId, cancellationToken).ConfigureAwait(false);
        var componentItems = await db.StatusComponents.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.ConfigurationItemId, cancellationToken).ConfigureAwait(false);
        var matched = new List<StatusIncident>();
        foreach (var outage in active)
        {
            var ticketCategory = outage.TicketId is { } t ? ticketCategories.GetValueOrDefault(t) : null;
            // The person's category is the outage's, or one above or below it.
            if (ticketCategory is { } tc && (line.Contains(tc) || Up(tc).Any(categories.Contains)))
            {
                matched.Add(outage);
                continue;
            }

            if (configurationItemId is { } item)
            {
                var items = Ids(outage.ComponentIds).Select(c => componentItems.GetValueOrDefault(c)).Where(i => i != Guid.Empty).ToList();
                if (items.Contains(item))
                {
                    matched.Add(outage);
                    continue;
                }

                if (outage.TicketId is { } ticketId)
                {
                    var start = await db.TicketConfigurationItems.AsNoTracking().Where(l => l.TicketId == ticketId).Select(l => l.ConfigurationItemId).ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    if ((await ReachAsync(db, start, cancellationToken).ConfigureAwait(false)).Contains(item))
                    {
                        matched.Add(outage);
                    }
                }
            }
        }

        return matched;
    }

    /// <summary>The names of the states in English and Arabic, for the feed and automatic updates.</summary>
    public static LocalizedText StateName(StatusIncidentState state) => StatusTexts.StateName(state);
}

/// <summary>
/// The public summary of each tenant and, on a client's portal, of each client (task T2), kept for 30 seconds so a busy page does not reach the
/// database for every visitor; changes made through Zelvo forget it at once.
/// </summary>
internal sealed class StatusPageCache(TimeProvider time)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<(Guid Tenant, Guid? Client), (DateTimeOffset Expires, PublicStatusResponse? Value)> _entries = new();

    public async Task<PublicStatusResponse?> GetAsync(Guid tenantId, Guid? client, Func<Task<PublicStatusResponse?>> load)
    {
        var now = time.GetUtcNow();
        if (_entries.TryGetValue((tenantId, client), out var entry) && entry.Expires > now)
        {
            return entry.Value;
        }

        var value = await load().ConfigureAwait(false);
        _entries[(tenantId, client)] = (now + Lifetime, value);
        return value;
    }

    /// <summary>Forgets the organisation's page and its clients'.</summary>
    public void Forget(Guid tenantId)
    {
        foreach (var key in _entries.Keys.Where(k => k.Tenant == tenantId))
        {
            _entries.TryRemove(key, out _);
        }
    }
}

/// <summary>The public status page: what visitors see. No personal data.</summary>
/// <param name="Overall">The worst status of the components.</param>
/// <param name="UpdatedAt">When anything shown last changed.</param>
/// <param name="Groups">Components by group, in their order.</param>
/// <param name="Active">Open incidents and maintenance under way.</param>
/// <param name="Upcoming">Planned maintenance.</param>
/// <param name="History">Notices over in the last 90 days.</param>
/// <param name="Host">The page's own host, when the tenant set one.</param>
/// <param name="HistoryFrom">The first day of the history (the tenant's time zone).</param>
/// <param name="HistoryTo">Today (the tenant's time zone).</param>
/// <param name="TimeZone">The tenant's time zone.</param>
/// <param name="SubscriptionChannels">Task N4: how visitors may subscribe.</param>
internal sealed record PublicStatusResponse(
    ComponentStatus Overall, DateTimeOffset UpdatedAt, IReadOnlyList<PublicComponentGroup> Groups, IReadOnlyList<PublicStatusIncident> Active,
    IReadOnlyList<PublicStatusIncident> Upcoming, IReadOnlyList<PublicStatusIncident> History, string? Host, DateOnly HistoryFrom, DateOnly HistoryTo, string TimeZone,
    IReadOnlyList<SubscriptionChannel> SubscriptionChannels);

/// <summary>Components under one group (none: ungrouped).</summary>
internal sealed record PublicComponentGroup(LocalizedTextDto? Name, IReadOnlyList<PublicComponent> Components);

/// <summary>A component as visitors see it, with the days of the last 90 that had a notice.</summary>
internal sealed record PublicComponent(Guid Id, LocalizedTextDto Name, LocalizedTextDto Description, ComponentStatus Status, IReadOnlyList<PublicStatusDay> Days);

/// <summary>A day with a notice and the worst status it gave.</summary>
internal sealed record PublicStatusDay(DateOnly Date, ComponentStatus Status);

/// <summary>A status incident or maintenance notice as visitors see it.</summary>
internal sealed record PublicStatusIncident(
    Guid Id, StatusIncidentKind Kind, LocalizedTextDto Title, StatusIncidentState State, ComponentStatus Impact, IReadOnlyList<Guid> ComponentIds,
    DateTimeOffset StartedAt, DateTimeOffset? ScheduledStart, DateTimeOffset? ScheduledEnd, DateTimeOffset? ResolvedAt, IReadOnlyList<PublicStatusUpdate> Updates);

/// <summary>An update, newest first.</summary>
internal sealed record PublicStatusUpdate(StatusIncidentState State, LocalizedTextDto Body, DateTimeOffset PostedAt);
