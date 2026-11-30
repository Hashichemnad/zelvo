using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Identity;
using Zelvo.Data;
using Zelvo.Data.Localization;
using Zelvo.Data.Reviews;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Reviews;

/// <summary>Writes a review as the PDF's sheet (task P1): every text in the export's language, dates in the asker's calendar and digits.</summary>
internal static class ReviewSheets
{
    public static async Task<ReviewSheet> BuildAsync(ZelvoDbContext db, CurrentUser user, IncidentReview review, string language, TimeProvider time, CancellationToken cancellationToken)
    {
        var response = await ReviewEndpoints.ResponseAsync(db, user, review, cancellationToken);
        var format = await new ReportRenderer(db, time).FormatAsync(user.Account?.Id ?? Guid.Empty, language, cancellationToken);
        string T(string key, params (string, string)[] values) => ReportTexts.Get(language, "reviewDocument." + key, values);
        string Text(LocalizedText text) => text.GetOrFallback(language) ?? string.Empty;
        string Pick(Conventions.LocalizedTextDto text) => (language == LocalizedText.Arabic ? text.Ar ?? text.En : text.En ?? text.Ar) ?? string.Empty;
        var none = T("none");
        var facts = new List<ReviewFact> { new(T("incident"), $"{response.Review.Incident.Number} {response.Review.Incident.Title}") };
        if (response.ImpactFacts is { } impact)
        {
            facts.Add(new(T("priority"), $"P{impact.Priority.ToString(CultureInfo.InvariantCulture)}"));
            facts.Add(new(T("major"), impact.Major ? T("yes") : T("no")));
            facts.Add(new(T("started"), format.Moment(impact.StartedAt)));
            if (impact.MajorDeclaredAt is { } declared)
            {
                facts.Add(new(T("declared"), format.Moment(declared)));
            }

            facts.Add(new(T("resolved"), impact.ResolvedAt is { } resolved ? format.Moment(resolved) : none));
            if (impact.DurationMinutes is { } minutes)
            {
                facts.Add(new(T("duration"), T("minutes", ("count", format.Number(minutes)))));
            }

            facts.Add(new(T("children"), format.Number(impact.ChildIncidents)));
            facts.Add(new(T("requesters"), format.Number(impact.Requesters)));
            facts.Add(new(T("services"), impact.Services.Count == 0 ? none : string.Join(language == LocalizedText.Arabic ? "، " : ", ", impact.Services.Select(s => s.Name))));
            facts.Add(new(T("people"), format.Number(impact.PeopleAffected)));
            facts.Add(new(T("alerts"), format.Number(impact.Alerts)));
            foreach (var sla in impact.Sla)
            {
                facts.Add(new(T("sla"), T(sla.Breached ? "slaBreached" : "slaMet", ("metric", T($"metrics.{sla.Metric}")))));
            }
        }

        if (response.ApprovedBy is { } approver && review.ApprovedAt is { } approvedAt)
        {
            facts.Add(new(T("statuses.Approved"), T("approvedBy", ("name", approver.DisplayName ?? string.Empty), ("date", format.Moment(approvedAt)))));
        }

        var sources = response.Sources;
        string Refs(string key) => sources.TryGetValue(key, out var list) ? string.Join(", ", list) : string.Empty;
        var sections = new List<ReviewSection>
        {
            new(T("summary"), Text(review.Summary), Refs("summary")),
            new(T("impact"), Text(review.Impact), Refs("impact")),
            new(T("rootCause"), Text(review.RootCause), Refs("rootCause")),
            new(T("lessons"), Text(review.Lessons), Refs("lessons")),
        };
        var timeline = response.Timeline.Where(e => !e.Hidden).Select(e =>
        {
            var key = e.Kind == "assigned" && e.Detail == "none" ? "unassigned" : e.Kind;
            var detail = e.Kind == "state" && e.Detail is { } state ? ReportTexts.Get(language, $"states.{state}") is var s && s != $"states.{state}" ? s : state : e.Detail ?? string.Empty;
            var what = T($"entries.{key}", ("detail", detail));
            if (e.Note is { } note && (language == LocalizedText.Arabic ? note.Ar ?? note.En : note.En ?? note.Ar) is { Length: > 0 } extra)
            {
                what += $" — {extra}";
            }

            return new ReviewTimelineRow(e.Ref, format.Moment(e.At), what, T($"sourceTypes.{e.Source.Type}") + (e.Source.Label is { } label && e.Source.Type is "change" or "child" ? $" {label}" : string.Empty));
        }).ToList();
        var actions = response.Actions.Where(a => a.State != ReviewActionState.Dismissed).Select(a => new ReviewActionRow(
            Pick(a.Title), T($"kinds.{a.Kind}"),
            a.Owner?.DisplayName ?? (a.OwnerGroup is { } g ? Pick(g.Name) : none),
            a.DueDate is { } due ? format.Day(due) : none,
            T($"actionStates.{a.State}") + ((a.Ticket?.Number ?? a.ImprovementItem?.Number) is { } number ? $" ({number})" : string.Empty))).ToList();
        return new ReviewSheet(review.Number, Text(review.Title), $"{response.Review.Incident.Number}", T($"statuses.{review.Status}"),
            format.Day(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), format.TimeZone).DateTime)), facts, sections, timeline, actions);
    }
}
