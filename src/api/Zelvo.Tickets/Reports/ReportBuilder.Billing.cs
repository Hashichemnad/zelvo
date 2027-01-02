using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Zelvo.Tickets.Reports;

/// <summary>A client's month (module 30, task T3; decision 8): tickets, time, SLA results and contracted hours. Never prices.</summary>
/// <param name="From">First day of the month.</param>
/// <param name="To">Last day of the month.</param>
/// <param name="ClientId">The client.</param>
/// <param name="ClientName">Its name.</param>
/// <param name="Created">Tickets created in the month.</param>
/// <param name="Resolved">Tickets resolved in the month.</param>
/// <param name="ByType">Created tickets per record type.</param>
/// <param name="ByPriority">Created tickets per priority.</param>
/// <param name="ByChannel">Created tickets per channel.</param>
/// <param name="Time">All time logged for days of the month.</param>
/// <param name="TimeByWorkType">Per kind of work.</param>
/// <param name="TimeByGroup">Per group of the ticket.</param>
/// <param name="TimeByPerson">Per person; null for the client's own people, who see teams and never agents (decision of 2026-11-24).</param>
/// <param name="Response">First-response targets of tickets created in the month.</param>
/// <param name="Resolution">Resolution targets of tickets created in the month.</param>
/// <param name="SlaByPriority">Both, per priority.</param>
/// <param name="Contract">The contracted hours and how many were used; null without a contract.</param>
public sealed record BillingReport(
    DateOnly From, DateOnly To, Guid ClientId, ReportName ClientName, int Created, int Resolved, IReadOnlyList<KeyCount> ByType, IReadOnlyList<KeyCount> ByPriority,
    IReadOnlyList<KeyCount> ByChannel, TimeFigures Time, IReadOnlyList<TimeRow> TimeByWorkType, IReadOnlyList<TimeRow> TimeByGroup, IReadOnlyList<TimeRow>? TimeByPerson,
    SlaFigures Response, SlaFigures Resolution, IReadOnlyList<SlaRow> SlaByPriority, ContractFigures? Contract);

/// <summary>Minutes of time.</summary>
public sealed record TimeFigures(int BillableMinutes, int NonBillableMinutes)
{
    /// <summary>All of it.</summary>
    public int Minutes => BillableMinutes + NonBillableMinutes;
}

/// <summary>Time of one kind of work, group or person.</summary>
public sealed record TimeRow(string Key, ReportName? Name, TimeFigures Time);

/// <summary>Contracted hours of the month against the billable time.</summary>
/// <param name="HoursPerMonth">Hours the contract covers.</param>
/// <param name="UsedMinutes">Billable minutes of the month.</param>
/// <param name="UsedPercent">Share used; null when it covers none.</param>
/// <param name="OverMinutes">Billable minutes beyond the contract.</param>
/// <param name="OverageNote">What applies to them.</param>
public sealed record ContractFigures(decimal HoursPerMonth, int UsedMinutes, double? UsedPercent, int OverMinutes, ReportName OverageNote);

public sealed partial class ReportBuilder
{
    /// <summary>The report of one client and month; null when the reader does not serve the client. The filter names the client and covers a month.</summary>
    public async Task<BillingReport?> BillingAsync(ReportFilter filter, ReportScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(scope);
        if (!Guid.TryParse(filter.Client, out var clientId))
        {
            return null;
        }

        var name = await db.Clients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.Name).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (name is null)
        {
            return null;
        }

        // Everything on the report is of the same tickets, whoever reads it.
        var q = await QueryAsync(ReportFilter.Month(filter.From, clientId), ReportScope.Everything, cancellationToken).ConfigureAwait(false);
        var client = q.Add(clientId);
        q.Narrow($"{{0}}.client_id = {client}");
        const string inPeriod = "t.created_at >= @from AND t.created_at < @to";
        var counts = (await q.RowsAsync($"""
            SELECT count(*) FILTER (WHERE {inPeriod}), count(*) FILTER (WHERE t.resolved_at >= @from AND t.resolved_at < @to)
            FROM tickets t WHERE {q.Where("t")}
            """, r => (Created: I(r, 0), Resolved: I(r, 1)), cancellationToken).ConfigureAwait(false)).Single();
        var (response, resolution) = await SlaTotalsAsync(q, cancellationToken).ConfigureAwait(false);

        var settings = await TicketSettingKeys.ReadAsync(db, TimeSettingsValue.Key, TimeSettingsValue.Default, v => v.IsValid(), cancellationToken).ConfigureAwait(false);
        var byWorkType = await TimeByAsync(q, "e.work_type", cancellationToken).ConfigureAwait(false);
        var byGroup = await TimeByAsync(q, "t.group_id::text", cancellationToken).ConfigureAwait(false);
        var groups = await Groups([.. byGroup.Select(r => Guid.TryParse(r.Key, out var id) ? id : Guid.Empty)], cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TimeRow>? people = null;
        if (!scope.Client)
        {
            var byPerson = await TimeByAsync(q, "e.person_id::text", cancellationToken).ConfigureAwait(false);
            var ids = byPerson.Select(r => Guid.Parse(r.Key)).ToList();
            var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email ?? string.Empty, cancellationToken).ConfigureAwait(false);
            people = [.. byPerson.Select(r => r with { Name = names.GetValueOrDefault(Guid.Parse(r.Key)) is { } n ? new ReportName(n, n) : null })
                .OrderBy(r => r.Name?.En, StringComparer.CurrentCulture)];
        }

        var time = new TimeFigures(byWorkType.Sum(r => r.Time.BillableMinutes), byWorkType.Sum(r => r.Time.NonBillableMinutes));
        return new BillingReport(filter.From, filter.To, clientId, ReportName.From(name), counts.Created, counts.Resolved,
            await q.KeysAsync("t.type", inPeriod, cancellationToken).ConfigureAwait(false),
            [.. (await q.KeysAsync(PriorityExpression, inPeriod, cancellationToken).ConfigureAwait(false)).OrderBy(k => k.Key, StringComparer.Ordinal)],
            await q.KeysAsync("t.channel", inPeriod, cancellationToken).ConfigureAwait(false),
            time,
            [.. byWorkType.Select(r => r with { Name = settings.WorkTypes.FirstOrDefault(w => w.Key == r.Key) is { } w ? new ReportName(w.Name.En, w.Name.Ar) : null })],
            [.. byGroup.Select(r => r with { Name = Guid.TryParse(r.Key, out var id) ? groups.GetValueOrDefault(id) : null })],
            people, response, resolution,
            [.. (await SlaByAsync(q, PriorityExpression, cancellationToken).ConfigureAwait(false)).OrderBy(r => r.Key, StringComparer.Ordinal)],
            await ContractAsync(clientId, filter.From, time.BillableMinutes, cancellationToken).ConfigureAwait(false));
    }

    private static Task<List<TimeRow>> TimeByAsync(Query q, string key, CancellationToken cancellationToken) =>
        q.RowsAsync($"""
            SELECT {key} AS k, COALESCE(sum(e.minutes) FILTER (WHERE e.billable), 0), COALESCE(sum(e.minutes) FILTER (WHERE NOT e.billable), 0)
            FROM time_entries e JOIN tickets t ON t.id = e.ticket_id
            WHERE {q.Where("t")} AND e.date >= @first AND e.date <= @last
            GROUP BY k ORDER BY sum(e.minutes) DESC, k
            """, r => new TimeRow(r.IsDBNull(0) ? "none" : r.GetString(0), null, new TimeFigures(I(r, 1), I(r, 2))), cancellationToken);

    // The contract's row for the month, else the latest before it.
    private async Task<ContractFigures?> ContractAsync(Guid clientId, DateOnly month, int billable, CancellationToken cancellationToken)
    {
        var contract = await db.ClientContracts.AsNoTracking().Where(c => c.ClientId == clientId && c.FromMonth <= month)
            .OrderByDescending(c => c.FromMonth).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (contract?.HoursPerMonth is not { } hours)
        {
            return null;
        }

        var minutes = (double)hours * 60;
        return new ContractFigures(hours, billable, minutes == 0 ? null : Math.Round(billable * 100.0 / minutes, 1), (int)Math.Max(0, Math.Round(billable - minutes)),
            ReportName.From(contract.OverageNote));
    }
}
