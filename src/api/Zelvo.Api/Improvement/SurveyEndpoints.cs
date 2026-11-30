using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Integrations;
using Zelvo.Api.ServiceDesk;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Api.Voice;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Forms;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Search;
using Zelvo.Tickets;
using Zelvo.Tickets.Forms;

namespace Zelvo.Api.Improvement;

/// <summary>Survey settings of a tenant (task P3).</summary>
/// <param name="FrequencyDays">At most one survey per person in this many days (decision 19: 30).</param>
public sealed record SurveySettingsValue(int FrequencyDays)
{
    /// <summary>Decision 19: one survey per person per 30 days.</summary>
    public static SurveySettingsValue Default { get; } = new(30);

    /// <summary>1–365 days.</summary>
    public bool IsValid() => FrequencyDays is >= 1 and <= 365;
}

/// <summary>Which tickets an after-resolution survey is about; empty lists match all.</summary>
public sealed record SurveyFilters(IReadOnlyList<TicketType> RecordTypes, IReadOnlyList<Guid> ServiceIds, IReadOnlyList<Guid> GroupIds)
{
    /// <summary>Every ticket.</summary>
    public static SurveyFilters None { get; } = new([], [], []);
}

/// <summary>Who an audience survey goes to; a person in any of them is asked.</summary>
public sealed record SurveyAudience(IReadOnlyList<Guid> GroupIds, IReadOnlyList<string> RoleKeys, IReadOnlyList<Guid> DepartmentIds, IReadOnlyList<Guid> CustomerGroupIds)
{
    /// <summary>Nobody.</summary>
    public static SurveyAudience None { get; } = new([], [], [], []);

    /// <summary>Whether it names anyone.</summary>
    public bool IsEmpty => GroupIds.Count + RoleKeys.Count + DepartmentIds.Count + CustomerGroupIds.Count == 0;
}

/// <summary>
/// Experience surveys (module 25, task P3; product owner decision 19): surveys built with C1's form
/// builder (forms of kind Survey with 0–10 and 1–5 scales), sent after resolution as a sample or to
/// an audience, answered by the person asked (anonymous answers never linked to them), results per
/// question, service, group and month; a low score can raise a complaint for the ticket's group.
/// </summary>
internal static class SurveyEndpoints
{
    /// <summary>Field types a survey form may have.</summary>
    public static IReadOnlySet<FieldType> SurveyFieldTypes { get; } = new HashSet<FieldType>
    {
        FieldType.Text, FieldType.Number, FieldType.Date, FieldType.Dropdown, FieldType.Checkbox, FieldType.Radio, FieldType.RichText, FieldType.Score, FieldType.Effort,
    };

    public static SettingDefinition<SurveySettingsValue> Settings { get; } =
        new("surveys.settings", SurveySettingsValue.Default, Permissions.SurveysManage, v => v.IsValid());

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static RouteGroupBuilder MapSurveyEndpoints(this RouteGroupBuilder group)
    {
        var surveys = group.MapGroup("/surveys").WithTags("Surveys").RequireTenant();
        surveys.MapGet("/", ListAsync).WithName("ListSurveys")
            .WithSummary("Experience surveys with their trigger, whether they are being sent, and how many were sent and answered. Needs surveys.manage or reports.all.")
            .RequireAuthorization().Produces<IReadOnlyList<SurveyResponseDto>>();
        surveys.MapGet("/{id:guid}", GetAsync).WithName("GetSurvey")
            .WithSummary("One survey. Returns an ETag. Needs surveys.manage or reports.all.")
            .RequireAuthorization().Produces<SurveyResponseDto>();
        surveys.MapPost("/", CreateAsync).WithName("CreateSurvey")
            .WithSummary("Add a survey on a published survey form: after resolution (a share of resolved tickets of chosen record types, services or groups) or to an audience (groups, roles, departments, customer groups) once or every N days, weeks or months. Starts inactive. Needs surveys.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.SurveysManage).Produces<SurveyResponseDto>(StatusCodes.Status201Created).ProducesValidationProblem();
        surveys.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateSurvey")
            .WithSummary("Change a survey (only what is sent), including active to start or stop sending it. Send If-Match. Needs surveys.manage; audited.")
            .RequirePerson().RequirePermission(Permissions.SurveysManage).Produces<SurveyResponseDto>().ProducesValidationProblem();
        surveys.MapGet("/{id:guid}/results", ResultsAsync).WithName("GetSurveyResults")
            .WithSummary("A survey's answers in a period (from, to: dates; the last 6 months by default, at most 2 years): count, average score, net score (promoters 9–10 minus detractors 0–6), average effort, answers per question, and per service, group and month. Text answers are listed without who wrote them. Needs surveys.manage or reports.all; audited.")
            .RequireAuthorization().Produces<SurveyResults>().ProducesValidationProblem();

        var settings = group.MapGroup("/settings/surveys").WithTags("Settings").RequireTenant();
        settings.MapGet("/", async (TenantSettingsStore store, CancellationToken ct) => TypedResults.Ok(await store.GetAsync(Settings, ct)))
            .WithName("GetSurveySettings").WithSummary("At most one survey per person in this many days (30 by default). Needs surveys.manage.")
            .RequirePermission(Permissions.SurveysManage).Produces<SurveySettingsValue>();
        settings.MapPut("/", UpdateSettingsAsync).WithName("UpdateSurveySettings")
            .WithSummary("Change the survey settings (1–365 days). Needs surveys.manage; audited.")
            .RequirePermission(Permissions.SurveysManage).Produces<SurveySettingsValue>().ProducesValidationProblem();

        var mine = group.MapGroup("/me/surveys").WithTags("Surveys").RequireTenant().RequirePerson();
        mine.MapGet("/", MineAsync).WithName("ListMySurveys")
            .WithSummary("The surveys the caller was asked to answer and has not answered yet, newest first.")
            .RequireAuthorization().Produces<IReadOnlyList<MySurveyResponse>>();
        mine.MapGet("/{invitationId:guid}", InvitationAsync).WithName("GetMySurvey")
            .WithSummary("A survey the caller was asked to answer: its name, introduction, whether answers are anonymous, the ticket it is about and the form's questions. 404 for other people's; 410 when answered or expired.")
            .RequireAuthorization().Produces<MySurveyForm>();
        mine.MapPost("/{invitationId:guid}", AnswerAsync).WithName("AnswerMySurvey")
            .WithSummary("Send the answers, checked by the form engine on the server. Anonymous surveys keep the answers without the person or the ticket. A score at or below the survey's follow-up value raises a complaint for the ticket's group (named answers only). Answered once; 410 when answered or expired.")
            .RequireAuthorization().Produces<MySurveyAnswered>().ProducesValidationProblem();
        return group;
    }

    private static bool MayRead(CurrentUser user) => user.Has(Permissions.SurveysManage) || user.Has(Permissions.ReportsAll);

    private static ProblemHttpResult NoAccess() =>
        (ProblemHttpResult)ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "Surveys need surveys.manage or reports.all.");

    internal static async Task<IResult> ListAsync(ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!MayRead(user))
        {
            return NoAccess();
        }

        var rows = await db.Surveys.AsNoTracking().OrderByDescending(s => s.CreatedAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(await ResponsesAsync(db, rows, cancellationToken));
    }

    internal static async Task<IResult> GetAsync(Guid id, HttpContext http, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        if (!MayRead(user))
        {
            return NoAccess();
        }

        var survey = await db.Surveys.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (survey is null)
        {
            return FormsCommon.NotFound("survey");
        }

        FormsCommon.SetETag(http, survey.Version);
        return TypedResults.Ok((await ResponsesAsync(db, [survey], cancellationToken)).Single());
    }

    internal static async Task<IResult> CreateAsync(SaveSurveyRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var survey = new Survey { CreatedById = user.Account!.Id, Trigger = request.Trigger ?? SurveyTrigger.AfterResolution };
        if (await ApplyAsync(db, survey, request, creating: true, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (survey.Active)
        {
            // Made active: resolved tickets count from now; an audience survey goes out at its next run.
            survey.CheckedUntil = DateTimeOffset.UtcNow;
            survey.NextRunAt ??= survey.Trigger == SurveyTrigger.Audience ? DateTimeOffset.UtcNow : null;
        }

        db.Surveys.Add(survey);
        audit.Add(AuditCategory.Admin, "surveys.created", "survey", survey.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["trigger"] = survey.Trigger.ToString(), ["anonymous"] = survey.Anonymous, ["formId"] = survey.FormId });
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.Surveys.AsNoTracking().SingleAsync(s => s.Id == survey.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/surveys/{saved.Id}", (await ResponsesAsync(db, [saved], cancellationToken)).Single());
    }

    internal static async Task<IResult> UpdateAsync(Guid id, SaveSurveyRequest request, HttpContext http, ZelvoDbContext db, IAuditLog audit, TimeProvider time, CancellationToken cancellationToken)
    {
        var survey = await db.Surveys.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (survey is null)
        {
            return FormsCommon.NotFound("survey");
        }

        if (http.Request.Headers.IfMatch.Count > 0)
        {
            if (!FormsCommon.Matches(http, survey.Version))
            {
                return FormsCommon.VersionMismatch();
            }

            db.Entry(survey).Property(s => s.Version).OriginalValue = survey.Version;
        }

        if (request.Trigger is { } trigger && trigger != survey.Trigger)
        {
            return UserEndpoints.Validation("trigger", "A survey's trigger does not change; make a new survey instead.");
        }

        var wasActive = survey.Active;
        if (await ApplyAsync(db, survey, request, creating: false, cancellationToken) is { } problem)
        {
            return problem;
        }

        var now = time.GetUtcNow();
        if (survey.Active && !wasActive)
        {
            // Started: resolved tickets are looked at from now on; an audience survey goes out at its next run.
            survey.CheckedUntil ??= now;
            if (survey.Trigger == SurveyTrigger.Audience && survey.NextRunAt is null)
            {
                survey.NextRunAt = now;
            }
        }

        survey.UpdatedAt = now;
        audit.Add(AuditCategory.Admin, survey.Active == wasActive ? "surveys.changed" : survey.Active ? "surveys.started" : "surveys.stopped", "survey", survey.Id.ToString());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FormsCommon.VersionMismatch();
        }

        var saved = await db.Surveys.AsNoTracking().SingleAsync(s => s.Id == survey.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok((await ResponsesAsync(db, [saved], cancellationToken)).Single());
    }

    /// <summary>Applies and checks the request; returns the problem, or null.</summary>
    private static async Task<IResult?> ApplyAsync(ZelvoDbContext db, Survey survey, SaveSurveyRequest request, bool creating, CancellationToken cancellationToken)
    {
        if (request.Name is not null || creating)
        {
            var name = ImprovementText.Clean(request.Name, Survey.NameMaxLength);
            if (name is not { HasAnyValue: true })
            {
                return UserEndpoints.Validation("name", $"Give a name in English or Arabic, up to {Survey.NameMaxLength} characters.");
            }

            survey.Name = name;
        }

        if (request.Intro is not null)
        {
            survey.Intro = ImprovementText.Clean(request.Intro, Survey.IntroMaxLength) ?? survey.Intro;
        }

        if (request.FormId is { } formId)
        {
            survey.FormId = formId;
        }

        var form = survey.FormId == Guid.Empty ? null : await FormResolver.PublishedAsync(db, survey.FormId, cancellationToken);
        if (form is null || form.Form.Kind != FormKind.Survey)
        {
            return UserEndpoints.Validation("formId", "Choose a published survey form.");
        }

        if (form.PlainFields.FirstOrDefault(f => !SurveyFieldTypes.Contains(f.Type)) is { } unfit)
        {
            return UserEndpoints.Validation("formId", $"A survey form has no files, signatures, people, places, tables or configuration items; '{unfit.Key}' is one.");
        }

        survey.Anonymous = request.Anonymous ?? survey.Anonymous;
        survey.SamplePercent = request.SamplePercent ?? survey.SamplePercent;
        survey.ExpiryDays = request.ExpiryDays ?? survey.ExpiryDays;
        survey.Frequency = request.Frequency ?? survey.Frequency;
        survey.Interval = request.Interval ?? survey.Interval;
        survey.Active = request.Active ?? survey.Active;
        if (request.ClearFollowUp)
        {
            survey.FollowUpBelow = null;
        }
        else if (request.FollowUpBelow is { } below)
        {
            survey.FollowUpBelow = below;
        }

        survey.ScoreField = request.ScoreField is null ? survey.ScoreField : request.ScoreField.Trim() is { Length: > 0 } score ? score : null;
        survey.EffortField = request.EffortField is null ? survey.EffortField : request.EffortField.Trim() is { Length: > 0 } effort ? effort : null;
        if (survey.SamplePercent is < 1 or > 100 || survey.ExpiryDays is < 1 or > 60 || survey.Interval is < 1 or > 12 || survey.FollowUpBelow is < 0 or > 10)
        {
            return UserEndpoints.Validation("samplePercent", "Sample 1–100 %, answer within 1–60 days, repeat every 1–12, follow up at a score of 0–10.");
        }

        if (survey.ScoreField is { } scoreKey && !form.PlainFields.Any(f => f.Key == scoreKey && f.Type == FieldType.Score))
        {
            return UserEndpoints.Validation("scoreField", "Choose a 0–10 scale question of the form as the score.");
        }

        if (survey.EffortField is { } effortKey && !form.PlainFields.Any(f => f.Key == effortKey && f.Type == FieldType.Effort))
        {
            return UserEndpoints.Validation("effortField", "Choose a 1–5 effort question of the form as the effort.");
        }

        if (survey.FollowUpBelow is not null && (survey.ScoreField is null || survey.Anonymous || survey.Trigger != SurveyTrigger.AfterResolution))
        {
            return UserEndpoints.Validation("followUpBelow", "A complaint follow-up needs a score question and a named survey sent after resolution.");
        }

        if (request.Filters is { } filters)
        {
            var clean = new SurveyFilters([.. (filters.RecordTypes ?? []).Distinct()], [.. (filters.ServiceIds ?? []).Distinct()], [.. (filters.GroupIds ?? []).Distinct()]);
            if (clean.RecordTypes.Any(t => t is TicketType.Problem or TicketType.Change)
                || await db.CatalogServices.CountAsync(s => clean.ServiceIds.Contains(s.Id), cancellationToken) != clean.ServiceIds.Count
                || await db.SupportGroups.CountAsync(g => clean.GroupIds.Contains(g.Id), cancellationToken) != clean.GroupIds.Count)
            {
                return UserEndpoints.Validation("filters", "Choose record types people raise, and services and groups that exist.");
            }

            survey.Filters = JsonSerializer.Serialize(clean, Json);
        }

        if (request.Audience is { } audience)
        {
            var clean = new SurveyAudience([.. (audience.GroupIds ?? []).Distinct()], [.. (audience.RoleKeys ?? []).Distinct()],
                [.. (audience.DepartmentIds ?? []).Distinct()], [.. (audience.CustomerGroupIds ?? []).Distinct()]);
            if (await db.SupportGroups.CountAsync(g => clean.GroupIds.Contains(g.Id), cancellationToken) != clean.GroupIds.Count
                || await db.Roles.CountAsync(r => clean.RoleKeys.Contains(r.Key), cancellationToken) != clean.RoleKeys.Count
                || await db.Departments.CountAsync(d => clean.DepartmentIds.Contains(d.Id), cancellationToken) != clean.DepartmentIds.Count
                || await db.CustomerGroups.CountAsync(c => clean.CustomerGroupIds.Contains(c.Id), cancellationToken) != clean.CustomerGroupIds.Count)
            {
                return UserEndpoints.Validation("audience", "Choose groups, roles, departments and customer groups that exist.");
            }

            survey.Audience = JsonSerializer.Serialize(clean, Json);
        }

        if (request.StartsAt is { } start && survey.Trigger == SurveyTrigger.Audience)
        {
            survey.NextRunAt = start;
        }

        if (survey.Trigger == SurveyTrigger.Audience && survey.Active && AudienceOf(survey).IsEmpty)
        {
            return UserEndpoints.Validation("audience", "An audience survey names at least one group, role, department or customer group.");
        }

        return null;
    }

    internal static SurveyFilters FiltersOf(Survey survey)
    {
        // Stored "{}" (or lists left out) read as empty lists.
        var read = Read(survey.Filters, SurveyFilters.None);
        return new SurveyFilters(read.RecordTypes ?? [], read.ServiceIds ?? [], read.GroupIds ?? []);
    }

    internal static SurveyAudience AudienceOf(Survey survey)
    {
        var read = Read(survey.Audience, SurveyAudience.None);
        return new SurveyAudience(read.GroupIds ?? [], read.RoleKeys ?? [], read.DepartmentIds ?? [], read.CustomerGroupIds ?? []);
    }

    private static T Read<T>(string json, T fallback)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    internal static async Task<IResult> UpdateSettingsAsync(UpdateSurveySettingsRequest request, TenantSettingsStore store, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var value = new SurveySettingsValue(request.FrequencyDays ?? (await store.GetAsync(Settings, cancellationToken)).FrequencyDays);
        if (!value.IsValid())
        {
            return UserEndpoints.Validation("frequencyDays", "Ask each person at most once in 1–365 days.");
        }

        await store.SetAsync(Settings, value, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(value);
    }

    internal static async Task<IResult> ResultsAsync(Guid id, DateOnly? from, DateOnly? to, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (!MayRead(user))
        {
            return NoAccess();
        }

        var survey = await db.Surveys.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (survey is null)
        {
            return FormsCommon.NotFound("survey");
        }

        var end = (to ?? DateOnly.FromDateTime(DateTime.UtcNow)).AddDays(1);
        var start = from ?? end.AddMonths(-6);
        if (start >= end || end.DayNumber - start.DayNumber > 731)
        {
            return UserEndpoints.Validation("from", "Give a period of at most 731 days with from before to.");
        }

        var results = await SurveyResultsBuilder.BuildAsync(db, survey, Instant(start), Instant(end), cancellationToken);
        await audit.RecordAsync(AuditCategory.View, "surveys.results.viewed", "survey", survey.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["from"] = start.ToString("O", CultureInfo.InvariantCulture), ["to"] = end.ToString("O", CultureInfo.InvariantCulture) }, cancellationToken);
        return TypedResults.Ok(results);
    }

    private static DateTimeOffset Instant(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    internal static async Task<IResult> MineAsync(ZelvoDbContext db, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var me = user.Account!.Id;
        var now = time.GetUtcNow();
        var rows = await db.SurveyInvitations.AsNoTracking()
            .Where(i => i.UserId == me && i.AnsweredAt == null && i.ExpiresAt > now)
            .Join(db.Surveys.AsNoTracking().Where(s => s.Active), i => i.SurveyId, s => s.Id, (i, s) => new { i, s.Name, s.Anonymous })
            .OrderByDescending(x => x.i.SentAt).Take(50).ToListAsync(cancellationToken);
        var ticketIds = rows.Select(r => r.i.TicketId).OfType<Guid>().ToList();
        var tickets = await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Number, cancellationToken);
        return TypedResults.Ok(rows.Select(r => new MySurveyResponse(r.i.Id, LocalizedTextDto.From(r.Name), r.Anonymous,
            r.i.TicketId is { } t ? tickets.GetValueOrDefault(t) : null, r.i.SentAt, r.i.ExpiresAt)).ToList());
    }

    private static async Task<(SurveyInvitation? Invitation, Survey? Survey, IResult? Problem)> LoadInvitationAsync(
        ZelvoDbContext db, CurrentUser user, Guid invitationId, DateTimeOffset now, bool tracking, CancellationToken cancellationToken)
    {
        var me = user.Account!.Id;
        var query = tracking ? db.SurveyInvitations : db.SurveyInvitations.AsNoTracking();
        var invitation = await query.SingleOrDefaultAsync(i => i.Id == invitationId && i.UserId == me, cancellationToken);
        var survey = invitation is null ? null : await db.Surveys.AsNoTracking().SingleOrDefaultAsync(s => s.Id == invitation.SurveyId, cancellationToken);
        if (invitation is null || survey is null)
        {
            return (null, null, FormsCommon.NotFound("survey-invitation"));
        }

        if (invitation.AnsweredAt is not null || invitation.ExpiresAt <= now || !survey.Active)
        {
            return (null, null, ApiProblem.Create(StatusCodes.Status410Gone, invitation.AnsweredAt is null ? "survey-closed" : "survey-answered",
                invitation.AnsweredAt is null ? "This survey can no longer be answered." : "You already answered this survey. Thank you."));
        }

        return (invitation, survey, null);
    }

    internal static async Task<IResult> InvitationAsync(Guid invitationId, ZelvoDbContext db, CurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var (invitation, survey, problem) = await LoadInvitationAsync(db, user, invitationId, time.GetUtcNow(), tracking: false, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var form = await FormResolver.PublishedAsync(db, survey!.FormId, cancellationToken);
        if (form is null)
        {
            return ApiProblem.Create(StatusCodes.Status410Gone, "survey-closed", "This survey can no longer be answered.");
        }

        var ticket = invitation!.TicketId is { } ticketId ? await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId).Select(t => new { t.Number, t.Title }).SingleOrDefaultAsync(cancellationToken) : null;
        var resolved = await FormEndpoints.ResolvedResponseAsync(db, form, [], user.Account!.PreferredLanguage, cancellationToken);
        return TypedResults.Ok(new MySurveyForm(invitation.Id, LocalizedTextDto.From(survey.Name), LocalizedTextDto.From(survey.Intro), survey.Anonymous,
            ticket?.Number, ticket?.Title, invitation.ExpiresAt, resolved));
    }

    internal static async Task<IResult> AnswerAsync(
        Guid invitationId, AnswerSurveyRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ITenantContext tenant, TenantSettingsStore settings,
        ISearchIndexer indexer, IAuditLog audit, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // One answer: the invitation row is locked until the answer is saved.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM survey_invitations WHERE id = {invitationId} FOR UPDATE", cancellationToken);
        var (invitation, survey, problem) = await LoadInvitationAsync(db, user, invitationId, now, tracking: true, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var form = await FormResolver.PublishedAsync(db, survey!.FormId, cancellationToken);
        if (form is null)
        {
            return ApiProblem.Create(StatusCodes.Status410Gone, "survey-closed", "This survey can no longer be answered.");
        }

        if (request.FormVersionId is { } version && version != form.Version.Id)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "form-changed", "The survey was changed while it was being answered. Load it again.");
        }

        var result = FormAnswers.Check(form.PlainFields, request.Answers ?? [], []);
        if (result.Errors.Count > 0)
        {
            return FormsCommon.AnswerErrors(result.Errors);
        }

        var ticket = invitation!.TicketId is { } ticketId ? await db.Tickets.AsNoTracking().Include(t => t.Voice).SingleOrDefaultAsync(t => t.Id == ticketId, cancellationToken) : null;
        Guid? serviceId = ticket is null ? null
            : await db.Set<Data.Catalog.ServiceRequestDetails>().AsNoTracking().Where(r => r.TicketId == ticket.Id).Select(r => (Guid?)r.ServiceId).SingleOrDefaultAsync(cancellationToken)
              ?? ticket.Voice?.ServiceId;
        int? Scale(string? key) => key is not null && result.Answers[key] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;
        var score = Scale(survey.ScoreField);
        var response = new SurveyResponse
        {
            SurveyId = survey.Id,
            FormVersionId = form.Version.Id,
            InvitationId = survey.Anonymous ? null : invitation.Id,
            UserId = survey.Anonymous ? null : user.Account!.Id,
            TicketId = survey.Anonymous ? null : ticket?.Id,
            RecordType = ticket?.Type,
            ServiceId = serviceId,
            GroupId = ticket?.GroupId,
            Answers = result.Answers.ToJsonString(),
            Score = score,
            Effort = Scale(survey.EffortField),
            // Anonymous answers keep only their day, so the moment cannot point to the person.
            SubmittedAt = survey.Anonymous ? new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero) : now,
        };
        db.SurveyResponses.Add(response);
        invitation.AnsweredAt = now;
        await db.SaveChangesAsync(cancellationToken);

        string? followUp = null;
        if (!survey.Anonymous && survey.FollowUpBelow is { } below && score is { } given && given <= below && ticket is not null)
        {
            followUp = await FollowUpAsync(http, db, settings, tenant, indexer, survey, ticket, response, result.Answers, form.PlainFields, given, cancellationToken);
        }

        audit.Add(AuditCategory.Change, "surveys.answered", "survey", survey.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["anonymous"] = survey.Anonymous, ["followUp"] = followUp });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(new MySurveyAnswered(true, followUp));
    }

    /// <summary>A low score about a ticket raises a complaint for the ticket's group (decision 19, a setting per survey).</summary>
    private static async Task<string> FollowUpAsync(
        HttpContext http, ZelvoDbContext db, TenantSettingsStore settings, ITenantContext tenant, ISearchIndexer indexer, Survey survey, Ticket ticket,
        SurveyResponse response, JsonObject answers, IReadOnlyList<FormField> fields, int score, CancellationToken cancellationToken)
    {
        var requester = await db.Users.AsNoTracking().SingleAsync(u => u.Id == response.UserId, cancellationToken);
        var language = requester.PreferredLanguage is LocalizedText.Arabic or LocalizedText.English ? requester.PreferredLanguage!
            : await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken);
        var name = survey.Name.GetOrFallback(language) ?? string.Empty;
        // The person's own words; no fixed wording of Zelvo's in the record.
        var words = string.Join("\n\n", fields.Where(f => f.Type is FieldType.Text or FieldType.RichText)
            .Select(f => answers[f.Key] is JsonValue v && v.TryGetValue<string>(out var text) && text.Trim().Length > 0 ? text.Trim() : null).OfType<string>());
        var title = $"{name} {score.ToString(CultureInfo.InvariantCulture)}/10 · {ticket.Number}";
        var complaint = await VoiceCore.CreateAsync(http, db, settings, tenant, indexer,
            new VoiceDraft(TicketType.Complaint, title, words.Length == 0 ? null : words, requester.Id, requester.Id, TicketChannel.Portal,
                ticket.CategoryId, ticket.LocationId, response.ServiceId, 2, false, null), cancellationToken);
        if (ticket.GroupId is { } group)
        {
            complaint.GroupId = group;
            complaint.AssigneeId = null;
            complaint.RoutingRuleId = null;
        }

        response.FollowUpTicketId = complaint.Id;
        return complaint.Number;
    }

    private static async Task<List<SurveyResponseDto>> ResponsesAsync(ZelvoDbContext db, IReadOnlyList<Survey> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var sent = await db.SurveyInvitations.AsNoTracking().Where(i => ids.Contains(i.SurveyId)).GroupBy(i => i.SurveyId)
            .Select(g => new { g.Key, Sent = g.Count(), Answered = g.Count(i => i.AnsweredAt != null) }).ToDictionaryAsync(g => g.Key, cancellationToken);
        var answers = await db.SurveyResponses.AsNoTracking().Where(r => ids.Contains(r.SurveyId)).GroupBy(r => r.SurveyId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var formIds = rows.Select(r => r.FormId).ToList();
        var forms = await db.Forms.AsNoTracking().Where(f => formIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, cancellationToken);
        return [.. rows.Select(s => new SurveyResponseDto(
            s.Id, LocalizedTextDto.From(s.Name), LocalizedTextDto.From(s.Intro), s.FormId, forms.TryGetValue(s.FormId, out var f) ? f.Key : "",
            forms.TryGetValue(s.FormId, out var named) ? LocalizedTextDto.From(named.Name) : null, s.Trigger, s.Active, s.Anonymous, s.SamplePercent,
            FiltersOf(s), AudienceOf(s), s.Frequency, s.Interval, s.NextRunAt, s.ExpiryDays, s.ScoreField, s.EffortField, s.FollowUpBelow,
            sent.TryGetValue(s.Id, out var counts) ? counts.Sent : 0, answers.GetValueOrDefault(s.Id), $"\"{s.Version}\"", s.CreatedAt, s.UpdatedAt))];
    }
}

/// <summary>A survey (task P3).</summary>
internal sealed record SurveyResponseDto(
    Guid Id, LocalizedTextDto Name, LocalizedTextDto Intro, Guid FormId, string FormKey, LocalizedTextDto? FormName, SurveyTrigger Trigger, bool Active, bool Anonymous,
    int SamplePercent, SurveyFilters Filters, SurveyAudience Audience, SurveyFrequency Frequency, int Interval, DateTimeOffset? NextRunAt, int ExpiryDays,
    string? ScoreField, string? EffortField, int? FollowUpBelow, int Sent, int Answers, string Etag, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>A survey the caller was asked to answer.</summary>
internal sealed record MySurveyResponse(Guid InvitationId, LocalizedTextDto Name, bool Anonymous, string? TicketNumber, DateTimeOffset SentAt, DateTimeOffset ExpiresAt);

/// <summary>A survey to answer, with its form.</summary>
internal sealed record MySurveyForm(
    Guid InvitationId, LocalizedTextDto Name, LocalizedTextDto Intro, bool Anonymous, string? TicketNumber, string? TicketTitle, DateTimeOffset ExpiresAt, ResolvedFormResponse Form);

/// <summary>An answered survey: and the complaint a low score raised.</summary>
internal sealed record MySurveyAnswered(bool Answered, string? FollowUpNumber);

/// <summary>Which tickets (requests).</summary>
public sealed class SurveyFiltersInput
{
    /// <summary>Record types.</summary>
    public IReadOnlyList<TicketType>? RecordTypes { get; init; }

    /// <summary>Catalog services.</summary>
    public IReadOnlyList<Guid>? ServiceIds { get; init; }

    /// <summary>Groups.</summary>
    public IReadOnlyList<Guid>? GroupIds { get; init; }
}

/// <summary>Who (requests).</summary>
public sealed class SurveyAudienceInput
{
    /// <summary>Support groups.</summary>
    public IReadOnlyList<Guid>? GroupIds { get; init; }

    /// <summary>Role keys.</summary>
    public IReadOnlyList<string>? RoleKeys { get; init; }

    /// <summary>Departments.</summary>
    public IReadOnlyList<Guid>? DepartmentIds { get; init; }

    /// <summary>Customer groups.</summary>
    public IReadOnlyList<Guid>? CustomerGroupIds { get; init; }
}

/// <summary>A new survey or changes to one (only what is sent changes).</summary>
public sealed class SaveSurveyRequest
{
    /// <summary>Name.</summary>
    public LocalizedTextInput? Name { get; init; }

    /// <summary>Introduction shown above the questions.</summary>
    public LocalizedTextInput? Intro { get; init; }

    /// <summary>A published form of kind Survey.</summary>
    public Guid? FormId { get; init; }

    /// <summary>After resolution or to an audience (set when made).</summary>
    public SurveyTrigger? Trigger { get; init; }

    /// <summary>Being sent.</summary>
    public bool? Active { get; init; }

    /// <summary>Answers are not linked to people.</summary>
    public bool? Anonymous { get; init; }

    /// <summary>After resolution: share of resolved tickets, 1–100.</summary>
    public int? SamplePercent { get; init; }

    /// <summary>After resolution: which tickets.</summary>
    public SurveyFiltersInput? Filters { get; init; }

    /// <summary>Audience: who.</summary>
    public SurveyAudienceInput? Audience { get; init; }

    /// <summary>Audience: how often.</summary>
    public SurveyFrequency? Frequency { get; init; }

    /// <summary>Audience: every how many (1–12).</summary>
    public int? Interval { get; init; }

    /// <summary>Audience: when it is sent first.</summary>
    public DateTimeOffset? StartsAt { get; init; }

    /// <summary>Days to answer, 1–60.</summary>
    public int? ExpiryDays { get; init; }

    /// <summary>The 0–10 question that is the score (empty to clear).</summary>
    [StringLength(60)]
    public string? ScoreField { get; init; }

    /// <summary>The 1–5 question that is the effort (empty to clear).</summary>
    [StringLength(60)]
    public string? EffortField { get; init; }

    /// <summary>Raise a complaint for a score at or below this, 0–10.</summary>
    public int? FollowUpBelow { get; init; }

    /// <summary>Stop raising complaints for low scores.</summary>
    public bool ClearFollowUp { get; init; }
}

/// <summary>Answers to a survey.</summary>
public sealed class AnswerSurveyRequest
{
    /// <summary>The form version answered (409 when it changed).</summary>
    public Guid? FormVersionId { get; init; }

    /// <summary>Answers by field key.</summary>
    public JsonObject? Answers { get; init; }
}

/// <summary>Changes to the survey settings.</summary>
public sealed class UpdateSurveySettingsRequest
{
    /// <summary>At most one survey per person in this many days, 1–365.</summary>
    public int? FrequencyDays { get; init; }
}
