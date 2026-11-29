using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Cmdb;
using Zelvo.Data;
using Zelvo.Data.Changes;
using Zelvo.Data.Cmdb;
using Zelvo.Data.Events;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;

namespace Zelvo.Api.Events;

/// <summary>A maintenance window in force or planned: a manual one, or one a change opens.</summary>
/// <param name="WindowId">The manual window.</param>
/// <param name="ChangeId">The change.</param>
/// <param name="ChangeNumber">Its number.</param>
/// <param name="Title">Title (the change's, in both languages the same).</param>
/// <param name="StartsAt">Start.</param>
/// <param name="EndsAt">End; for a change being implemented, null until it is implemented.</param>
/// <param name="Items">The configuration items named (the change's items; the window's items and business services).</param>
/// <param name="Classes">Classes named (manual windows), each with the classes below it.</param>
internal sealed record ActiveWindow(
    Guid? WindowId, Guid? ChangeId, string? ChangeNumber, LocalizedText Title, DateTimeOffset StartsAt, DateTimeOffset? EndsAt, IReadOnlyList<Guid> Items, IReadOnlyList<Guid> Classes);

/// <summary>
/// Maintenance windows (module 22, task N2; decision 12 of the Phase 3 plan). An H3 change opens a
/// window on its configuration items and what runs on them (G1's impact traversal, three steps, as
/// for blackouts) while it is Scheduled and the planned window has started, until its planned end;
/// while it is being implemented the window lasts until it is implemented (the actual end), and an
/// implemented change keeps it until the planned end unless its review says Failed or Backed out,
/// which lifts it at once. Manual windows name items (a business service covers what it runs on),
/// classes (with the classes below) and a period. An alert on a covered item is kept as Suppressed.
/// </summary>
internal sealed class MaintenanceCoverage
{
    /// <summary>Steps of "what depends on an item" a window covers (as blackouts, task H3).</summary>
    public const int Depth = 3;

    private readonly ZelvoDbContext _db;
    private readonly List<ActiveWindow> _windows;
    private readonly Dictionary<int, HashSet<Guid>> _reach = [];
    private CiClassIndex? _classes;
    private Dictionary<Guid, CiFamily>? _families;

    private MaintenanceCoverage(ZelvoDbContext db, List<ActiveWindow> windows)
    {
        _db = db;
        _windows = windows;
    }

    /// <summary>A coverage of <paramref name="windows"/> (in force or not).</summary>
    public static MaintenanceCoverage Of(ZelvoDbContext db, IEnumerable<ActiveWindow> windows) => new(db, [.. windows]);

    /// <summary>The windows in force.</summary>
    public IReadOnlyList<ActiveWindow> Windows => _windows;

    /// <summary>The windows in force at <paramref name="now"/>.</summary>
    public static async Task<MaintenanceCoverage> AtAsync(ZelvoDbContext db, DateTimeOffset now, CancellationToken cancellationToken) =>
        new(db, [.. (await WindowsAsync(db, now, now, cancellationToken).ConfigureAwait(false)).Where(w => w.StartsAt <= now && (w.EndsAt is null || w.EndsAt > now))]);

    /// <summary>
    /// The windows overlapping <paramref name="from"/>–<paramref name="to"/>: manual windows and the
    /// windows of open (or successfully reviewed) changes with a planned window.
    /// </summary>
    public static async Task<List<ActiveWindow>> WindowsAsync(ZelvoDbContext db, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var result = new List<ActiveWindow>();
        foreach (var w in await db.MaintenanceWindows.AsNoTracking().Where(w => w.StartsAt <= to && w.EndsAt > from).OrderBy(w => w.StartsAt).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new(w.Id, null, null, w.Title, w.StartsAt, w.EndsAt, Ids(w.ConfigurationItemIds), Ids(w.ClassIds)));
        }

        var changes = await db.Tickets.AsNoTracking().Include(t => t.Change)
            .Where(t => t.Type == TicketType.Change && t.Change!.PlannedStart != null && t.Change.PlannedEnd != null && t.Change.PlannedStart <= to
                && ((t.State != TicketState.Closed && (t.Change.Phase == ChangePhase.Scheduled || t.Change.Phase == ChangePhase.Implementation || t.State == TicketState.Resolved))
                    || (t.State == TicketState.Closed && t.Change.Closure == ChangeClosure.Completed
                        && (t.Change.Outcome == ChangeOutcome.Successful || t.Change.Outcome == ChangeOutcome.SuccessfulWithProblems))))
            .OrderBy(t => t.Change!.PlannedStart).Take(500).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = changes.Select(c => c.Id).ToList();
        var links = await db.TicketConfigurationItems.AsNoTracking().Where(l => ids.Contains(l.TicketId)).Select(l => new { l.TicketId, l.ConfigurationItemId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var t in changes)
        {
            var c = t.Change!;
            DateTimeOffset? end = t.State switch
            {
                // Being implemented: until it is implemented, however long that takes.
                not (TicketState.Resolved or TicketState.Closed) when c.Phase == ChangePhase.Implementation => null,
                TicketState.Resolved or TicketState.Closed => c.ActualEnd is { } actual && actual > c.PlannedEnd!.Value ? actual : c.PlannedEnd,
                _ => c.PlannedEnd,
            };
            if (end is { } e && e <= from)
            {
                continue;
            }

            var start = c.ActualStart is { } s && s < c.PlannedStart!.Value ? s : c.PlannedStart!.Value;
            result.Add(new(null, t.Id, t.Number, new LocalizedText(t.Title, t.Title), start, end,
                [.. links.Where(l => l.TicketId == t.Id).Select(l => l.ConfigurationItemId)], []));
        }

        return result;
    }

    /// <summary>The first window in force that covers <paramref name="item"/>, or null.</summary>
    public async Task<ActiveWindow?> CoveringAsync(Guid? item, CancellationToken cancellationToken)
    {
        if (item is not { } id || _windows.Count == 0)
        {
            return null;
        }

        // What the item's fault reaches: a window on a business service covers what it runs on.
        HashSet<Guid>? reachedFromItem = null;
        for (var i = 0; i < _windows.Count; i++)
        {
            var window = _windows[i];
            if (window.Items.Contains(id) || (await ReachAsync(i, cancellationToken).ConfigureAwait(false)).Contains(id))
            {
                return window;
            }

            if (window.Classes.Count > 0)
            {
                _classes ??= await CiClassIndex.LoadAsync(_db, cancellationToken).ConfigureAwait(false);
                var classId = await _db.ConfigurationItems.AsNoTracking().Where(c => c.Id == id).Select(c => c.ClassId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
                if (_classes.Lineage(classId).Any(c => window.Classes.Contains(c.Id)))
                {
                    return window;
                }
            }

            if (window.WindowId is not null && window.Items.Count > 0)
            {
                _families ??= await FamiliesAsync(cancellationToken).ConfigureAwait(false);
                if (window.Items.Any(w => _families.GetValueOrDefault(w) == CiFamily.BusinessService))
                {
                    if (reachedFromItem is null)
                    {
                        await CmdbRelationshipDefaults.EnsureAsync(_db, cancellationToken).ConfigureAwait(false);
                        reachedFromItem = [.. (await CmdbGraph.ImpactAsync(_db, [id], EventSettings.ServiceDepth, cancellationToken).ConfigureAwait(false)).Items.Select(x => x.Id)];
                    }

                    if (window.Items.Any(reachedFromItem.Contains))
                    {
                        return window;
                    }
                }
            }
        }

        return null;
    }

    private async Task<HashSet<Guid>> ReachAsync(int index, CancellationToken cancellationToken)
    {
        if (_reach.TryGetValue(index, out var reach))
        {
            return reach;
        }

        var items = _windows[index].Items;
        reach = [];
        if (items.Count > 0)
        {
            await CmdbRelationshipDefaults.EnsureAsync(_db, cancellationToken).ConfigureAwait(false);
            reach.UnionWith((await CmdbGraph.ImpactAsync(_db, items.ToList(), Depth, cancellationToken).ConfigureAwait(false)).Items.Select(i => i.Id));
        }

        _reach[index] = reach;
        return reach;
    }

    private async Task<Dictionary<Guid, CiFamily>> FamiliesAsync(CancellationToken cancellationToken)
    {
        var ids = _windows.SelectMany(w => w.Items).Distinct().ToList();
        return await _db.ConfigurationItems.AsNoTracking().Where(i => ids.Contains(i.Id))
            .Join(_db.CiClasses.AsNoTracking(), i => i.ClassId, c => c.Id, (i, c) => new { i.Id, c.Family })
            .ToDictionaryAsync(x => x.Id, x => x.Family, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ids of a stored JSON list.</summary>
    public static List<Guid> Ids(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<Guid>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
