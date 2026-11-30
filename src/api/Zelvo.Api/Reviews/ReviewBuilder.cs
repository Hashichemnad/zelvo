using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Changes;
using Zelvo.Api.Cmdb;
using Zelvo.Data;
using Zelvo.Data.Changes;
using Zelvo.Data.Localization;
using Zelvo.Data.Sla;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Reviews;

/// <summary>Where a timeline entry came from: the record it points to (decision 16: every statement points to its source event).</summary>
/// <param name="Type">ticket (the incident's audit history), update (major-incident update), comment, chat, alert, alertGroup, change or child.</param>
/// <param name="Id">The record's id.</param>
/// <param name="Label">Its number or a short name, when it has one.</param>
internal sealed record TimelineSource(string Type, string Id, string? Label);

/// <summary>
/// One entry of a review's timeline (task P1), built from the incident's own records. Zelvo never
/// names people on it (blameless reviews); the incident manager can hide an entry or add a note.
/// </summary>
/// <param name="Ref">Its reference, for example <c>e3</c>; statements point to these.</param>
/// <param name="At">When it happened.</param>
/// <param name="Kind">What happened: created, state, assigned, group, priority, major, update, reply, note, chat, alert, alertCleared, alertGroup, changeStarted, changeImplemented, child, childResolved.</param>
/// <param name="Detail">The value or text it carries (a state, a priority, an excerpt), as recorded.</param>
/// <param name="Source">The record it comes from.</param>
/// <param name="Hidden">Hidden by the incident manager (left out of the PDF and the AI draft).</param>
/// <param name="Note">The incident manager's note in English and Arabic.</param>
internal sealed record TimelineEntry(string Ref, DateTimeOffset At, string Kind, string? Detail, TimelineSource Source, bool Hidden = false, ReviewText? Note = null);

/// <summary>A short text in English and Arabic.</summary>
internal sealed record ReviewText(string? En, string? Ar);

/// <summary>A business service affected.</summary>
internal sealed record ImpactService(Guid Id, string Name);

/// <summary>An SLA clock's result.</summary>
internal sealed record ImpactSla(SlaMetric Metric, SlaClockState State, bool Breached, int? TargetMinutes, long ElapsedMinutes);

/// <summary>
/// The impact figures of a review (task P1): how long the incident lasted, its priority, the child
/// incidents and requesters affected, the business services and people affected (G1's impact
/// traversal of its configuration items, as H5 counts them) and the SLA results.
/// </summary>
internal sealed record ImpactFacts(
    DateTimeOffset StartedAt, DateTimeOffset? MajorDeclaredAt, DateTimeOffset? ResolvedAt, long? DurationMinutes, int Priority, bool Major,
    int ChildIncidents, int Requesters, int ConfigurationItems, IReadOnlyList<ImpactService> Services, int PeopleAffected, int Alerts,
    IReadOnlyList<ImpactSla> Sla);

/// <summary>
/// Builds a review's timeline and impact from the incident's own records (task P1): its audit
/// history, major-incident updates, conversation and chats, N1's alerts and alert groups, the
/// changes linked to it (H3) and its child incidents. Read-only.
/// </summary>
internal static class ReviewBuilder
{
    /// <summary>Most timeline entries kept.</summary>
    public const int MaxEntries = 300;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static List<TimelineEntry> ReadTimeline(string? json)
    {
        try
        {
            return json is null ? [] : JsonSerializer.Deserialize<List<TimelineEntry>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string WriteTimeline(IReadOnlyList<TimelineEntry> entries) => JsonSerializer.Serialize(entries, Json);

    public static ImpactFacts? ReadImpact(string? json)
    {
        try
        {
            return json is null or "{}" ? null : JsonSerializer.Deserialize<ImpactFacts>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static Dictionary<string, List<string>> ReadSources(string? json)
    {
        try
        {
            return json is null ? [] : JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The timeline of <paramref name="incident"/>, oldest first, keeping the notes and hidden marks of <paramref name="earlier"/> for entries that are still there.</summary>
    public static async Task<List<TimelineEntry>> TimelineAsync(ZelvoDbContext db, Ticket incident, IReadOnlyList<TimelineEntry> earlier, CancellationToken cancellationToken)
    {
        var raw = new List<(DateTimeOffset At, string Kind, string? Detail, TimelineSource Source)>();
        var self = new TimelineSource("ticket", incident.Id.ToString(), incident.Number);
        var id = incident.Id.ToString();

        // The incident's audit history: creation, state, assignment, group, priority, major.
        var events = await db.AuditEvents.AsNoTracking()
            .Where(e => (e.EntityType == "ticket" || e.EntityType == "incident") && e.EntityId == id)
            .OrderBy(e => e.Sequence).Take(1000).Select(e => new { e.OccurredAt, e.Action, e.Changes }).ToListAsync(cancellationToken);
        var created = false;
        foreach (var e in events)
        {
            var changes = e.Changes is null ? null : JsonNode.Parse(e.Changes) as JsonObject;
            if (!created && (e.Action.EndsWith(".created", StringComparison.Ordinal) || e.Action == "create"))
            {
                created = true;
                raw.Add((e.OccurredAt, "created", null, self));
                continue;
            }

            if (changes is null)
            {
                continue;
            }

            if (New(changes, "state") is { } state)
            {
                raw.Add((e.OccurredAt, "state", state, self));
            }

            if (changes.ContainsKey("assigneeId"))
            {
                raw.Add((e.OccurredAt, "assigned", New(changes, "assigneeId") is null ? "none" : null, self));
            }

            if (New(changes, "groupId") is { } group && Guid.TryParse(group, out var groupId))
            {
                var name = await db.SupportGroups.AsNoTracking().Where(g => g.Id == groupId).Select(g => g.Name).SingleOrDefaultAsync(cancellationToken);
                raw.Add((e.OccurredAt, "group", name?.En ?? name?.Ar, self));
            }

            if (New(changes, "priority") is { } priority)
            {
                raw.Add((e.OccurredAt, "priority", priority, self));
            }

            if (New(changes, "isMajor") is "true" or "True")
            {
                raw.Add((e.OccurredAt, "major", null, self));
            }
        }

        if (!created)
        {
            raw.Add((incident.CreatedAt, "created", null, self));
        }

        if (incident.Incident is { IsMajor: true, MajorDeclaredAt: { } declared } && !raw.Any(r => r.Kind == "major"))
        {
            raw.Add((declared, "major", null, self));
        }

        if (incident.ResolvedAt is { } resolvedAt && !raw.Any(r => r.Kind == "state" && r.Detail == nameof(TicketState.Resolved)))
        {
            raw.Add((resolvedAt, "state", nameof(TicketState.Resolved), self));
        }

        // Major-incident updates (their communication timeline).
        foreach (var update in await db.MajorIncidentUpdates.AsNoTracking().Where(u => u.TicketId == incident.Id).OrderBy(u => u.PostedAt).ToListAsync(cancellationToken))
        {
            raw.Add((update.PostedAt, "update", Excerpt(update.Body.En ?? update.Body.Ar), new TimelineSource("update", update.Id.ToString(), update.Audience.ToString())));
        }

        // The conversation: public replies and internal notes, as excerpts.
        foreach (var comment in await db.TicketComments.AsNoTracking().Where(c => c.TicketId == incident.Id).OrderBy(c => c.CreatedAt).Take(200)
            .Select(c => new { c.Id, c.CreatedAt, c.Visibility, c.Body, c.ByStaff, c.Source }).ToListAsync(cancellationToken))
        {
            raw.Add((comment.CreatedAt, comment.Visibility == CommentVisibility.Internal ? "note" : "reply", Excerpt(comment.Body),
                new TimelineSource("comment", comment.Id.ToString(), comment.ByStaff ? "staff" : "requester")));
        }

        // Chats that became or joined the incident.
        foreach (var chat in await db.ChatSessions.AsNoTracking().Where(c => c.TicketId == incident.Id).Select(c => new { c.Id, c.StartedAt, c.EndedAt }).ToListAsync(cancellationToken))
        {
            raw.Add((chat.StartedAt, "chat", chat.EndedAt is { } ended ? ((long)(ended - chat.StartedAt).TotalMinutes).ToString(CultureInfo.InvariantCulture) : null,
                new TimelineSource("chat", chat.Id.ToString(), null)));
        }

        // N1: alerts and alert groups of the incident.
        foreach (var group in await db.AlertGroups.AsNoTracking().Where(g => g.TicketId == incident.Id).ToListAsync(cancellationToken))
        {
            raw.Add((group.OpenedAt, "alertGroup", group.Title, new TimelineSource("alertGroup", group.Id.ToString(), group.Title)));
        }

        foreach (var alert in await db.MonitoringAlerts.AsNoTracking().Where(a => a.TicketId == incident.Id).OrderBy(a => a.FirstSeenAt).Take(100)
            .Select(a => new { a.Id, a.FirstSeenAt, a.ClearedAt, a.Summary, a.Severity, a.Host }).ToListAsync(cancellationToken))
        {
            var label = Excerpt(alert.Summary);
            raw.Add((alert.FirstSeenAt, "alert", $"{alert.Severity}: {label}", new TimelineSource("alert", alert.Id.ToString(CultureInfo.InvariantCulture), alert.Host)));
            if (alert.ClearedAt is { } cleared)
            {
                raw.Add((cleared, "alertCleared", label, new TimelineSource("alert", alert.Id.ToString(CultureInfo.InvariantCulture), alert.Host)));
            }
        }

        // H3: changes linked to the incident (that caused it).
        var linkedChanges = await db.ChangeLinks.AsNoTracking().Where(l => l.TicketId == incident.Id)
            .Join(db.Tickets.AsNoTracking().Include(t => t.Change), l => l.ChangeId, t => t.Id, (l, t) => t).ToListAsync(cancellationToken);
        foreach (var change in linkedChanges)
        {
            var source = new TimelineSource("change", change.Id.ToString(), change.Number);
            if (change.Change?.ActualStart is { } start)
            {
                raw.Add((start, "changeStarted", change.Title, source));
            }

            if (change.Change?.ActualEnd is { } end)
            {
                raw.Add((end, "changeImplemented", change.Title, source));
            }
        }

        // Child incidents.
        foreach (var child in await db.Tickets.AsNoTracking().Where(t => t.ParentId == incident.Id).OrderBy(t => t.CreatedAt).Take(100)
            .Select(t => new { t.Id, t.Number, t.CreatedAt, t.ResolvedAt }).ToListAsync(cancellationToken))
        {
            var source = new TimelineSource("child", child.Id.ToString(), child.Number);
            raw.Add((child.CreatedAt, "child", child.Number, source));
            if (child.ResolvedAt is { } resolved)
            {
                raw.Add((resolved, "childResolved", child.Number, source));
            }
        }

        var kept = earlier.ToDictionary(e => (e.Kind, e.Source.Type, e.Source.Id, e.At), e => e);
        return [.. raw.OrderBy(r => r.At).ThenBy(r => r.Kind, StringComparer.Ordinal).Take(MaxEntries).Select((r, n) =>
        {
            var before = kept.GetValueOrDefault((r.Kind, r.Source.Type, r.Source.Id, r.At));
            return new TimelineEntry($"e{(n + 1).ToString(CultureInfo.InvariantCulture)}", r.At, r.Kind, r.Detail, r.Source, before?.Hidden ?? false, before?.Note);
        })];
    }

    /// <summary>The impact figures of <paramref name="incident"/>.</summary>
    public static async Task<ImpactFacts> ImpactAsync(ZelvoDbContext db, Ticket incident, CancellationToken cancellationToken)
    {
        var children = await db.Tickets.AsNoTracking().Where(t => t.ParentId == incident.Id).Select(t => new { t.Id, t.RequesterId }).ToListAsync(cancellationToken);
        var requesters = children.Select(c => c.RequesterId).Append(incident.RequesterId).Distinct().Count();
        var ticketIds = children.Select(c => c.Id).Append(incident.Id).ToList();
        var items = await db.TicketConfigurationItems.AsNoTracking().Where(l => ticketIds.Contains(l.TicketId))
            .Join(db.ConfigurationItems.AsNoTracking(), l => l.ConfigurationItemId, i => i.Id, (l, i) => new { i.Id, i.Number, i.Name })
            .Distinct().ToListAsync(cancellationToken);
        var services = new List<ImpactService>();
        var people = 0;
        if (items.Count > 0)
        {
            var blast = await ChangeSimulator.BlastAsync(db, [.. items.Select(i => new ConflictItem(i.Id, i.Number, i.Name))], cancellationToken);
            services = [.. blast.Impact.BusinessServices.Select(s => new ImpactService(s.Node.Id, s.Node.Name ?? s.Node.Number ?? string.Empty)).Take(50)];
            people = blast.PeopleCount;
        }

        var alerts = await db.MonitoringAlerts.AsNoTracking().CountAsync(a => a.TicketId != null && ticketIds.Contains(a.TicketId.Value), cancellationToken);
        var sla = await db.TicketSlas.AsNoTracking().Where(s => s.TicketId == incident.Id).OrderBy(s => s.Metric).ToListAsync(cancellationToken);
        var start = incident.CreatedAt;
        long? duration = incident.ResolvedAt is { } resolved ? (long)Math.Max(0, (resolved - start).TotalMinutes) : null;
        return new ImpactFacts(start, incident.Incident?.MajorDeclaredAt, incident.ResolvedAt, duration, incident.Incident?.Priority ?? 3, incident.Incident?.IsMajor ?? false,
            children.Count, requesters, items.Count, services, people, alerts,
            [.. sla.Select(s => new ImpactSla(s.Metric, s.State, s.BreachedAt is not null, s.TargetMinutes, s.ElapsedSeconds / 60))]);
    }

    /// <summary>The impact figures as plain English for the AI.</summary>
    public static string ImpactText(ImpactFacts facts)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Priority P{facts.Priority}{(facts.Major ? ", major incident" : string.Empty)}. ");
        text.Append(CultureInfo.InvariantCulture, $"Started {facts.StartedAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC");
        text.Append(facts.ResolvedAt is { } r ? string.Create(CultureInfo.InvariantCulture, $", resolved {r.UtcDateTime:yyyy-MM-dd HH:mm} UTC after {facts.DurationMinutes} minutes. ") : ", not resolved yet. ");
        text.Append(CultureInfo.InvariantCulture, $"{facts.ChildIncidents} child incidents, {facts.Requesters} requesters, {facts.Alerts} monitoring alerts, {facts.ConfigurationItems} configuration items. ");
        if (facts.Services.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"Business services affected: {string.Join(", ", facts.Services.Select(s => s.Name))}; about {facts.PeopleAffected} people use them. ");
        }

        foreach (var sla in facts.Sla)
        {
            text.Append(CultureInfo.InvariantCulture, $"SLA {sla.Metric}: {(sla.Breached ? "breached" : "met or running")}, {sla.ElapsedMinutes} of {sla.TargetMinutes?.ToString(CultureInfo.InvariantCulture) ?? "no"} target minutes. ");
        }

        return text.ToString().Trim();
    }

    /// <summary>The linked problems' root-cause analysis (H1) as plain text for the AI, or null.</summary>
    public static async Task<string?> AnalysisAsync(ZelvoDbContext db, Guid incidentId, CancellationToken cancellationToken)
    {
        var problems = await db.ProblemIncidents.AsNoTracking().Where(l => l.IncidentId == incidentId)
            .Join(db.Tickets.AsNoTracking().Include(t => t.Problem), l => l.ProblemId, t => t.Id, (l, t) => t).Take(3).ToListAsync(cancellationToken);
        if (problems.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder();
        foreach (var problem in problems)
        {
            text.Append(CultureInfo.InvariantCulture, $"Problem {problem.Number}: {problem.Title}\n");
            if (problem.Problem?.RootCause is { Length: > 0 } cause)
            {
                text.Append(CultureInfo.InvariantCulture, $"Root cause: {cause}\n");
            }

            if (problem.Problem?.FiveWhys is { Length: > 2 } whys)
            {
                text.Append(CultureInfo.InvariantCulture, $"5 Whys: {whys}\n");
            }

            if (problem.Problem?.Fishbone is { Length: > 2 } fishbone)
            {
                text.Append(CultureInfo.InvariantCulture, $"Fishbone: {fishbone}\n");
            }
        }

        return text.ToString();
    }

    /// <summary>A timeline entry as one line of English for the AI.</summary>
    public static string Describe(TimelineEntry entry)
    {
        var what = entry.Kind switch
        {
            "created" => "The incident was raised",
            "state" => $"State changed to {entry.Detail}",
            "assigned" => entry.Detail == "none" ? "Unassigned" : "Assigned to an agent",
            "group" => $"Moved to the group {entry.Detail}",
            "priority" => $"Priority set to P{entry.Detail}",
            "major" => "Declared a major incident",
            "update" => $"Major-incident update ({entry.Source.Label}): {entry.Detail}",
            "reply" => $"Public reply by {entry.Source.Label}: {entry.Detail}",
            "note" => $"Internal note: {entry.Detail}",
            "chat" => "A chat about it",
            "alert" => $"Monitoring alert fired: {entry.Detail}",
            "alertCleared" => $"Monitoring alert cleared: {entry.Detail}",
            "alertGroup" => $"Alert group opened: {entry.Detail}",
            "changeStarted" => $"Change {entry.Source.Label} started: {entry.Detail}",
            "changeImplemented" => $"Change {entry.Source.Label} implemented: {entry.Detail}",
            "child" => $"Child incident {entry.Detail} raised",
            "childResolved" => $"Child incident {entry.Detail} resolved",
            _ => entry.Kind,
        };
        return entry.Note is { } note && (note.En ?? note.Ar) is { Length: > 0 } extra ? $"{what} (note: {extra})" : what;
    }

    private static string? New(JsonObject changes, string key) =>
        changes[key] is JsonObject change && change["new"] is JsonValue value ? value.ToString() : null;

    private static string? Excerpt(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var flat = string.Join(' ', text.Split((char[])['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return flat.Length <= 280 ? flat : string.Concat(flat.AsSpan(0, 279), "…");
    }
}
