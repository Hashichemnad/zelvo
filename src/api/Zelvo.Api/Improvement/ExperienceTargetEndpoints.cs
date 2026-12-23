using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Improvement;
using Zelvo.Data.Tickets;
using Zelvo.Tickets.Reports;

namespace Zelvo.Api.Improvement;

/// <summary>
/// Experience targets, XLAs (module 25, task P3; decision 19), in Settings → Experience targets: a
/// target on happiness, a survey's score or effort, or the reopen or first-contact rate, for one
/// service or record type or all, judged per month or quarter. Their results are in F2's SLA
/// compliance dashboard beside the SLAs and in the experience dashboard (<c>/reports/experience</c>).
/// </summary>
internal static class ExperienceTargetEndpoints
{
    /// <summary>Most targets of a tenant.</summary>
    public const int MaxTargets = 50;

    public static RouteGroupBuilder MapExperienceTargetEndpoints(this RouteGroupBuilder group)
    {
        var targets = group.MapGroup("/experience-targets").WithTags("Surveys").RequireTenant();
        targets.MapGet("/", ListAsync).WithName("ListExperienceTargets")
            .WithSummary("Experience targets (XLAs) with what they measure and their target. Their results are in /reports/sla and /reports/experience. Every signed-in staff member who sees reports, and xla.manage.")
            .RequireAuthorization().Produces<IReadOnlyList<ExperienceTargetResponse>>();
        targets.MapPost("/", CreateAsync).WithName("CreateExperienceTarget")
            .WithSummary("Add an experience target: metric Happiness (%), SurveyScore (average 0–10), Effort (average 1–5, lower is better), ReopenRate (%, lower is better) or FirstContactRate (%); a survey for score and effort; optionally one record type or service; judged per Month or Quarter. Needs xla.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.XlaManage).Produces<ExperienceTargetResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        targets.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateExperienceTarget")
            .WithSummary("Change an experience target (only what is sent; the metric stays). Send If-Match. Needs xla.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.XlaManage).Produces<ExperienceTargetResponse>().ProducesValidationProblem();
        targets.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteExperienceTarget")
            .WithSummary("Remove an experience target. Needs xla.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.XlaManage).Produces(StatusCodes.Status204NoContent);
        return group;
    }

    internal static async Task<IResult> ListAsync(ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!user.Has(Permissions.XlaManage) && await Reports.ReportEndpoints.CallerScopeAsync(db, user, Zelvo.Tickets.Reports.ReportKind.Experience, cancellationToken) is null)
        {
            return ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "Experience targets need xla.manage or access to reports.");
        }

        var rows = await db.ExperienceTargets.AsNoTracking().OrderBy(t => t.CreatedAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(await ResponsesAsync(db, rows, cancellationToken));
    }

    internal static async Task<IResult> CreateAsync(SaveExperienceTargetRequest request, HttpContext http, ZelvoDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (request.Metric is not { } metric)
        {
            return UserEndpoints.Validation("metric", "Choose what the target measures.");
        }

        if (await db.ExperienceTargets.CountAsync(cancellationToken) >= MaxTargets)
        {
            return UserEndpoints.Validation("metric", $"A tenant has at most {MaxTargets} experience targets.");
        }

        var target = new ExperienceTarget { Metric = metric };
        if (await ApplyAsync(db, target, request, creating: true, cancellationToken) is { } problem)
        {
            return problem;
        }

        db.ExperienceTargets.Add(target);
        audit.Add(AuditCategory.Admin, "xla.created", "experience_target", target.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["metric"] = metric.ToString(), ["target"] = target.Target });
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.ExperienceTargets.AsNoTracking().SingleAsync(t => t.Id == target.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/experience-targets/{saved.Id}", (await ResponsesAsync(db, [saved], cancellationToken)).Single());
    }

    internal static async Task<IResult> UpdateAsync(Guid id, SaveExperienceTargetRequest request, HttpContext http, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var target = await db.ExperienceTargets.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (target is null)
        {
            return FormsCommon.NotFound("experience-target");
        }

        if (http.Request.Headers.IfMatch.Count > 0 && !FormsCommon.Matches(http, target.Version))
        {
            return FormsCommon.VersionMismatch();
        }

        if (request.Metric is { } metric && metric != target.Metric)
        {
            return UserEndpoints.Validation("metric", "A target's metric does not change; add a new target instead.");
        }

        if (await ApplyAsync(db, target, request, creating: false, cancellationToken) is { } problem)
        {
            return problem;
        }

        target.UpdatedAt = DateTimeOffset.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FormsCommon.VersionMismatch();
        }

        var saved = await db.ExperienceTargets.AsNoTracking().SingleAsync(t => t.Id == id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok((await ResponsesAsync(db, [saved], cancellationToken)).Single());
    }

    internal static async Task<IResult> DeleteAsync(Guid id, ZelvoDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        var target = await db.ExperienceTargets.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (target is null)
        {
            return FormsCommon.NotFound("experience-target");
        }

        db.ExperienceTargets.Remove(target);
        audit.Add(AuditCategory.Admin, "xla.deleted", "experience_target", id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal) { ["metric"] = target.Metric.ToString() });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<IResult?> ApplyAsync(ZelvoDbContext db, ExperienceTarget target, SaveExperienceTargetRequest request, bool creating, CancellationToken cancellationToken)
    {
        if (request.Name is not null || creating)
        {
            var name = ImprovementText.Clean(request.Name, Survey.NameMaxLength);
            if (name is not { HasAnyValue: true })
            {
                return UserEndpoints.Validation("name", $"Give a name in English or Arabic, up to {Survey.NameMaxLength} characters.");
            }

            target.Name = name;
        }

        var surveyMetric = target.Metric is ExperienceMetric.SurveyScore or ExperienceMetric.Effort;
        if (request.SurveyId is { } surveyId || creating)
        {
            if (!surveyMetric)
            {
                target.SurveyId = null;
            }
            else
            {
                var survey = request.SurveyId is { } chosen ? await db.Surveys.AsNoTracking().SingleOrDefaultAsync(s => s.Id == chosen, cancellationToken) : null;
                if (survey is null || (target.Metric == ExperienceMetric.SurveyScore ? survey.ScoreField : survey.EffortField) is null)
                {
                    return UserEndpoints.Validation("surveyId", target.Metric == ExperienceMetric.SurveyScore
                        ? "Choose a survey with a 0–10 score question." : "Choose a survey with a 1–5 effort question.");
                }

                target.SurveyId = survey.Id;
            }
        }

        if (request.ClearRecordType)
        {
            target.RecordType = null;
        }
        else if (request.RecordType is { } type)
        {
            if (type is TicketType.Problem or TicketType.Change)
            {
                return UserEndpoints.Validation("recordType", "Choose a record type people raise.");
            }

            target.RecordType = type;
        }

        if (request.ClearService)
        {
            target.ServiceId = null;
        }
        else if (request.ServiceId is { } service)
        {
            if (!await db.CatalogServices.AnyAsync(s => s.Id == service, cancellationToken))
            {
                return UserEndpoints.Validation("serviceId", "Choose a service of the catalog.");
            }

            target.ServiceId = service;
        }

        if (request.Target is { } value)
        {
            target.Target = value;
        }
        else if (creating)
        {
            return UserEndpoints.Validation("target", "Give the target value.");
        }

        var max = target.Metric switch { ExperienceMetric.SurveyScore => 10m, ExperienceMetric.Effort => 5m, _ => 100m };
        var min = target.Metric == ExperienceMetric.Effort ? 1m : 0m;
        if (target.Target < min || target.Target > max || decimal.Round(target.Target, 2) != target.Target)
        {
            return UserEndpoints.Validation("target", $"The target is between {min} and {max}, with at most two decimals.");
        }

        target.Period = request.Period ?? target.Period;
        target.Active = request.Active ?? target.Active;
        return null;
    }

    private static async Task<List<ExperienceTargetResponse>> ResponsesAsync(ZelvoDbContext db, IReadOnlyList<ExperienceTarget> rows, CancellationToken cancellationToken)
    {
        var surveyIds = rows.Select(r => r.SurveyId).OfType<Guid>().ToList();
        var surveys = await db.Surveys.AsNoTracking().Where(s => surveyIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var serviceIds = rows.Select(r => r.ServiceId).OfType<Guid>().ToList();
        var services = await db.CatalogServices.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        return [.. rows.Select(t => new ExperienceTargetResponse(
            t.Id, LocalizedTextDto.From(t.Name), t.Metric, ReportBuilder.HigherIsBetter(t.Metric), t.SurveyId,
            t.SurveyId is { } s && surveys.TryGetValue(s, out var sn) ? LocalizedTextDto.From(sn) : null, t.RecordType, t.ServiceId,
            t.ServiceId is { } v && services.TryGetValue(v, out var vn) ? LocalizedTextDto.From(vn) : null, t.Target, t.Period, t.Active, $"\"{t.Version}\""))];
    }
}

/// <summary>An experience target.</summary>
internal sealed record ExperienceTargetResponse(
    Guid Id, LocalizedTextDto Name, ExperienceMetric Metric, bool HigherIsBetter, Guid? SurveyId, LocalizedTextDto? SurveyName, TicketType? RecordType,
    Guid? ServiceId, LocalizedTextDto? ServiceName, decimal Target, ExperiencePeriod Period, bool Active, string Etag);

/// <summary>A new experience target or changes to one.</summary>
public sealed class SaveExperienceTargetRequest
{
    /// <summary>Name.</summary>
    public LocalizedTextInput? Name { get; init; }

    /// <summary>What it measures (set when made).</summary>
    public ExperienceMetric? Metric { get; init; }

    /// <summary>The survey of a score or effort target.</summary>
    public Guid? SurveyId { get; init; }

    /// <summary>Only this record type.</summary>
    public TicketType? RecordType { get; init; }

    /// <summary>All record types again.</summary>
    public bool ClearRecordType { get; init; }

    /// <summary>Only this catalog service.</summary>
    public Guid? ServiceId { get; init; }

    /// <summary>All services again.</summary>
    public bool ClearService { get; init; }

    /// <summary>The target.</summary>
    [Range(0, 100)]
    public decimal? Target { get; init; }

    /// <summary>Month or Quarter.</summary>
    public ExperiencePeriod? Period { get; init; }

    /// <summary>Shown in the dashboards.</summary>
    public bool? Active { get; init; }
}
