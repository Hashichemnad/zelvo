using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using Zelvo.Data.Improvement;
using Zelvo.Data.Tickets;

namespace Zelvo.Tickets.Reports;

/// <summary>An experience target's result for one period (task P3).</summary>
/// <param name="Id">The target.</param>
/// <param name="Name">Its name.</param>
/// <param name="Metric">What it measures.</param>
/// <param name="SurveyId">The survey of a score or effort target.</param>
/// <param name="RecordType">Only this record type, or all.</param>
/// <param name="ServiceId">Only this service, or all.</param>
/// <param name="Target">The target value.</param>
/// <param name="HigherIsBetter">Met when the value is at least the target (else at most).</param>
/// <param name="Value">The value in the period; null without data.</param>
/// <param name="Count">Ratings, answers or resolved tickets counted.</param>
/// <param name="Met">Whether the target was met; null without data.</param>
public sealed record XlaResult(
    Guid Id, ReportName Name, ExperienceMetric Metric, Guid? SurveyId, TicketType? RecordType, Guid? ServiceId, double Target, bool HigherIsBetter,
    double? Value, int Count, bool? Met);

/// <summary>A target's value in one of its periods (a month or a quarter).</summary>
public sealed record XlaPoint(DateOnly Period, double? Value, int Count, bool? Met);

/// <summary>A target over the dashboard's period and per month or quarter.</summary>
public sealed record XlaSeries(XlaResult Total, ExperiencePeriod Period, IReadOnlyList<XlaPoint> Periods);

/// <summary>A survey's answers in the period (task P3).</summary>
/// <param name="Id">The survey.</param>
/// <param name="Name">Its name.</param>
/// <param name="Responses">Answers sent.</param>
/// <param name="AverageScore">Average of the 0–10 score.</param>
/// <param name="NetScore">Promoters (9–10) minus detractors (0–6), in percentage points.</param>
/// <param name="AverageEffort">Average of the 1–5 effort.</param>
public sealed record SurveySummary(Guid Id, ReportName Name, int Responses, double? AverageScore, double? NetScore, double? AverageEffort);

/// <summary>
/// The experience dashboard (module 25, task P3; decision 19): every active experience target
/// (XLA) over the period with its months or quarters, met or missed, and the surveys' answers.
/// </summary>
public sealed record ExperienceReport(DateOnly From, DateOnly To, int Met, int Missed, IReadOnlyList<XlaSeries> Targets, IReadOnlyList<SurveySummary> Surveys);

/// <summary>Task P3: experience targets (XLAs) and surveys in the dashboards.</summary>
public sealed partial class ReportBuilder
{
    /// <summary>Most periods of one target's series.</summary>
    public const int MaxPeriods = 24;

    /// <summary>Whether a higher value of <paramref name="metric"/> is better.</summary>
    public static bool HigherIsBetter(ExperienceMetric metric) => metric is not (ExperienceMetric.Effort or ExperienceMetric.ReopenRate);

    /// <summary>Every active target's result over the filter's period (shown beside SLAs).</summary>
    public async Task<IReadOnlyList<XlaResult>> ExperienceTargetsAsync(ReportFilter filter, ReportScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var targets = await db.ExperienceTargets.AsNoTracking().Where(t => t.Active).OrderBy(t => t.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (targets.Count == 0)
        {
            return [];
        }

        var q = await QueryAsync(filter, scope, cancellationToken).ConfigureAwait(false);
        var results = new List<XlaResult>();
        foreach (var target in targets)
        {
            results.Add(await ResultAsync(q, scope, target, q.Instant(filter.From), q.Instant(filter.To.AddDays(1)), cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    /// <summary>The experience dashboard.</summary>
    public async Task<ExperienceReport> ExperienceAsync(ReportFilter filter, ReportScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(scope);
        var targets = await db.ExperienceTargets.AsNoTracking().Where(t => t.Active).OrderBy(t => t.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        var q = await QueryAsync(filter, scope, cancellationToken).ConfigureAwait(false);
        var series = new List<XlaSeries>();
        foreach (var target in targets)
        {
            var total = await ResultAsync(q, scope, target, q.Instant(filter.From), q.Instant(filter.To.AddDays(1)), cancellationToken).ConfigureAwait(false);
            var points = new List<XlaPoint>();
            foreach (var start in PeriodStarts(filter, target.Period))
            {
                var end = target.Period == ExperiencePeriod.Quarter ? start.AddMonths(3) : start.AddMonths(1);
                var from = start < filter.From ? filter.From : start;
                var to = end > filter.To.AddDays(1) ? filter.To.AddDays(1) : end;
                var result = await ResultAsync(q, scope, target, q.Instant(from), q.Instant(to), cancellationToken).ConfigureAwait(false);
                points.Add(new XlaPoint(start, result.Value, result.Count, result.Met));
            }

            series.Add(new XlaSeries(total, target.Period, points));
        }

        var surveys = scope.OwnFiguresOnly ? [] : await SurveySummariesAsync(q, scope, cancellationToken).ConfigureAwait(false);
        return new ExperienceReport(filter.From, filter.To, series.Count(s => s.Total.Met == true), series.Count(s => s.Total.Met == false), series, surveys);
    }

    /// <summary>The first day of each month or quarter that overlaps the filter's period.</summary>
    public static IReadOnlyList<DateOnly> PeriodStarts(ReportFilter filter, ExperiencePeriod period)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var start = new DateOnly(filter.From.Year, period == ExperiencePeriod.Quarter ? ((filter.From.Month - 1) / 3 * 3) + 1 : filter.From.Month, 1);
        var starts = new List<DateOnly>();
        for (var day = start; day <= filter.To && starts.Count < MaxPeriods; day = day.AddMonths(period == ExperiencePeriod.Quarter ? 3 : 1))
        {
            starts.Add(day);
        }

        return starts;
    }

    private static async Task<XlaResult> ResultAsync(Query q, ReportScope scope, ExperienceTarget target, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var (value, count) = await MeasureAsync(q, scope, target, from, to, cancellationToken).ConfigureAwait(false);
        var higher = HigherIsBetter(target.Metric);
        var goal = (double)target.Target;
        bool? met = value is { } v ? (higher ? v >= goal : v <= goal) : null;
        return new XlaResult(target.Id, ReportName.From(target.Name), target.Metric, target.SurveyId, target.RecordType, target.ServiceId, goal, higher,
            value is { } rounded ? Math.Round(rounded, target.Metric is ExperienceMetric.SurveyScore or ExperienceMetric.Effort ? 2 : 1) : null, count, met);
    }

    // The ticket's catalog service: a service request's, or a customer voice record's.
    private const string ServiceOf = "COALESCE((SELECT s.service_id FROM service_requests s WHERE s.ticket_id = t.id), (SELECT cv.service_id FROM customer_voice_records cv WHERE cv.ticket_id = t.id))";

    private static async Task<(double? Value, int Count)> MeasureAsync(Query q, ReportScope scope, ExperienceTarget target, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var f = q.Add(from);
        var e = q.Add(to);
        var ticketFilter = new List<string>();
        if (target.RecordType is { } type)
        {
            ticketFilter.Add($"t.type = {q.Add(type.ToString())}");
        }

        if (target.ServiceId is { } service)
        {
            ticketFilter.Add($"{ServiceOf} = {q.Add(service)}");
        }

        var extra = ticketFilter.Count == 0 ? string.Empty : " AND " + string.Join(" AND ", ticketFilter);
        switch (target.Metric)
        {
            case ExperienceMetric.Happiness:
            {
                var portal = scope.PortalRatings && ticketFilter.Count == 0 ? " OR h.ticket_id IS NULL" : string.Empty;
                var rows = await q.RowsAsync($"""
                    SELECT count(*), avg((h.score - 1) * 100.0 / (h.points - 1))
                    FROM happiness_ratings h LEFT JOIN tickets t ON t.id = h.ticket_id
                    WHERE h.created_at >= {f} AND h.created_at < {e} AND ((h.ticket_id IS NOT NULL AND {q.Where("t")}{extra}){portal})
                    """, r => (I(r, 0), r.IsDBNull(1) ? (double?)null : D(r, 1)), cancellationToken).ConfigureAwait(false);
                var (n, v) = rows.Single();
                return (v, n);
            }

            case ExperienceMetric.SurveyScore or ExperienceMetric.Effort:
            {
                if (target.SurveyId is not { } survey || scope.OwnFiguresOnly)
                {
                    return (null, 0);
                }

                var column = target.Metric == ExperienceMetric.Effort ? "r.effort" : "r.score";
                var rows = await q.RowsAsync($"""
                    SELECT count({column}), avg({column}) FROM survey_responses r
                    WHERE r.survey_id = {q.Add(survey)} AND r.submitted_at >= {f} AND r.submitted_at < {e} AND {SurveyScope(q, scope, target)}
                    """, r => (I(r, 0), r.IsDBNull(1) ? (double?)null : D(r, 1)), cancellationToken).ConfigureAwait(false);
                var (n, v) = rows.Single();
                return (n == 0 ? null : v, n);
            }

            default:
            {
                var success = target.Metric == ExperienceMetric.ReopenRate
                    ? "t.reopen_count > 0"
                    : "t.reopen_count = 0 AND (SELECT count(*) FROM ticket_comments c WHERE c.ticket_id = t.id AND c.by_staff AND c.visibility = 'Public') <= 1";
                var rows = await q.RowsAsync($"""
                    SELECT count(*), count(*) FILTER (WHERE {success}) FROM tickets t
                    WHERE {q.Where("t")}{extra} AND t.resolved_at >= {f} AND t.resolved_at < {e}
                    """, r => (I(r, 0), I(r, 1)), cancellationToken).ConfigureAwait(false);
                var (n, hits) = rows.Single();
                return (n == 0 ? null : hits * 100.0 / n, n);
            }
        }
    }

    // Survey answers the reader may see: of record types they read (answers without one are general),
    // of the groups they see, and of the target's record type and service.
    private static string SurveyScope(Query q, ReportScope scope, ExperienceTarget? target)
    {
        var parts = new List<string>
        {
            $"(r.record_type IS NULL OR r.record_type = ANY({q.Add(scope.Types.Select(t => t.ToString()).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text)}))",
        };
        if (scope.Groups is { } groups)
        {
            parts.Add($"r.group_id = ANY({q.Add(groups.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid)})");
        }

        if (target?.RecordType is { } type)
        {
            parts.Add($"r.record_type = {q.Add(type.ToString())}");
        }

        if (target?.ServiceId is { } service)
        {
            parts.Add($"r.service_id = {q.Add(service)}");
        }

        return string.Join(" AND ", parts);
    }

    private async Task<IReadOnlyList<SurveySummary>> SurveySummariesAsync(Query q, ReportScope scope, CancellationToken cancellationToken)
    {
        var names = await db.Surveys.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken).ConfigureAwait(false);
        var rows = await q.RowsAsync($"""
            SELECT r.survey_id, count(*), avg(r.score), count(r.score),
                   count(*) FILTER (WHERE r.score >= 9), count(*) FILTER (WHERE r.score <= 6), avg(r.effort)
            FROM survey_responses r
            WHERE r.submitted_at >= @from AND r.submitted_at < @to AND {SurveyScope(q, scope, null)}
            GROUP BY r.survey_id ORDER BY count(*) DESC LIMIT 20
            """, r => (Id: r.GetGuid(0), Count: I(r, 1), Score: r.IsDBNull(2) ? (double?)null : D(r, 2), Scored: I(r, 3), Promoters: I(r, 4), Detractors: I(r, 5),
                Effort: r.IsDBNull(6) ? (double?)null : D(r, 6)), cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new SurveySummary(
            r.Id, names.TryGetValue(r.Id, out var name) ? ReportName.From(name) : new ReportName(null, null), r.Count,
            r.Score is { } s ? Math.Round(s, 2) : null,
            r.Scored == 0 ? null : Math.Round((r.Promoters - r.Detractors) * 100.0 / r.Scored, 1),
            r.Effort is { } e ? Math.Round(e, 2) : null))];
    }

    /// <summary>A target value as text for tables (invariant).</summary>
    public static string? Figure(double? value) => value?.ToString("0.##", CultureInfo.InvariantCulture);
}
