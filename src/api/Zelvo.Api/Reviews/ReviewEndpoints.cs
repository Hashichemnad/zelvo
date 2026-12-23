using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Changes;
using Zelvo.Api.Conventions;
using Zelvo.Api.Forms;
using Zelvo.Api.Identity;
using Zelvo.Api.Improvement;
using Zelvo.Api.Incidents;
using Zelvo.Api.Integrations;
using Zelvo.Api.Problems;
using Zelvo.Api.ServiceDesk;
using Zelvo.Api.Settings;
using Zelvo.Api.Tenancy;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Branding;
using Zelvo.Data.Catalog;
using Zelvo.Data.Changes;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Reviews;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Notifications;
using Zelvo.Search;
using Zelvo.Tickets;

namespace Zelvo.Api.Reviews;

/// <summary>
/// Post-incident reviews (module 24, task P1; product owner decision 16): for major incidents and,
/// on request, any P1 once resolved. Staff read them with <c>reviews.read</c>; incident managers
/// (holders of <c>incidents.major</c>) start, edit and draft them with the AI, send them for
/// approval and approve them (a second holder unless the tenant allows the author), and raise their
/// action items as tracked tasks, problems, changes or improvement items. Every step is audited.
/// </summary>
internal static class ReviewEndpoints
{
    public static RouteGroupBuilder MapReviewEndpoints(this RouteGroupBuilder group)
    {
        var reviews = group.MapGroup("/incident-reviews").WithTags("Post-incident reviews").RequireTenant();
        reviews.MapGet("/", ListAsync).WithName("ListIncidentReviews")
            .WithSummary("Post-incident reviews, newest first: filter by status or words of the number, title or incident number (q). Needs reviews.read.")
            .RequirePermission(Permissions.ReviewsRead).Produces<PageResult<ReviewSummaryResponse>>();
        reviews.MapPost("/", CreateAsync).WithName("CreateIncidentReview")
            .WithSummary("Start the review of a resolved or closed major incident or P1 (one per incident): its number, the timeline built from the incident's records and the impact figures. Needs incidents.major and a person; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).RequirePermission(Permissions.ReviewsRead)
            .Produces<ReviewResponse>(StatusCodes.Status201Created).ProducesValidationProblem();
        reviews.MapGet("/{id:guid}", GetAsync).WithName("GetIncidentReview")
            .WithSummary("One review with its timeline (each entry with its source), impact figures, the sources of each section, action items and links to its incident, problems and changes. Returns an ETag. Needs reviews.read.")
            .RequirePermission(Permissions.ReviewsRead).Produces<ReviewResponse>();
        reviews.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateIncidentReview")
            .WithSummary("Change a draft's texts in English and Arabic (title, summary, impact, rootCause, lessons; only what is sent) and hide timeline entries or add notes to them. Send If-Match. Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>().ProducesValidationProblem();
        reviews.MapPost("/{id:guid}/timeline", RefreshAsync).WithName("RefreshIncidentReviewTimeline")
            .WithSummary("Build a draft's timeline and impact again from the incident's records; notes and hidden marks are kept. Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>();
        reviews.MapPost("/{id:guid}/draft", DraftAsync).WithName("DraftIncidentReview")
            .WithSummary("Have the AI (feature incidentReview) draft the summary, impact, root cause, lessons and action items of a draft in en or ar (language; the incident's by default), each pointing to its timeline entries. 409 ai-unavailable while the feature is off. Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>();
        reviews.MapPost("/{id:guid}/submit", SubmitAsync).WithName("SubmitIncidentReview")
            .WithSummary("Send a draft for approval; the other incident managers are told (review.requested). Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>();
        reviews.MapPost("/{id:guid}/approve", ApproveAsync).WithName("ApproveIncidentReview")
            .WithSummary("Approve a review sent for approval. Its author and the person who sent it may not, unless Settings → Post-incident reviews allows it (409 four-eyes). Its writers are told (review.approved). Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>();
        reviews.MapPost("/{id:guid}/return", ReturnAsync).WithName("ReturnIncidentReview")
            .WithSummary("Send a review back to draft with a reason. Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>().ProducesValidationProblem();
        reviews.MapPost("/{id:guid}/exports", ExportAsync).WithName("ExportIncidentReviewPdf")
            .WithSummary("Ask for the review as a branded PDF in en or ar (language; the caller's by default), made by the worker; poll GET /exports/{id}. Needs reviews.read and a person; audited.")
            .RequirePerson().RequirePermission(Permissions.ReviewsRead).Produces(StatusCodes.Status202Accepted);
        reviews.MapPost("/{id:guid}/actions", AddActionAsync).WithName("AddIncidentReviewAction")
            .WithSummary("Add an action item (what to do in English and/or Arabic, what it becomes, owner group or person, due date). Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>().ProducesValidationProblem();
        reviews.MapPatch("/{id:guid}/actions/{actionId:guid}", UpdateActionAsync).WithName("UpdateIncidentReviewAction")
            .WithSummary("Change a proposed action item (only what is sent), or dismiss it (dismiss=true). Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>().ProducesValidationProblem();
        reviews.MapPost("/{id:guid}/actions/{actionId:guid}/raise", RaiseActionAsync).WithName("RaiseIncidentReviewAction")
            .WithSummary("Raise a proposed action item as what it is: a task of the review for its owner group or person with its due date (shown in My tasks), a problem linked to the incident (problems.edit), a change (changes.edit) or an improvement item (improvement.manage). Needs incidents.major; audited.")
            .RequirePerson().RequirePermission(Permissions.IncidentsMajor).Produces<ReviewResponse>().ProducesValidationProblem();
        group.MapGet("/incidents/{id:guid}/review", ForIncidentAsync).WithName("GetIncidentReviewOfIncident").WithTags("Post-incident reviews").RequireTenant()
            .WithSummary("The incident's review, if any, and whether one can be started now (a resolved or closed major incident or P1) or is required. Needs reviews.read.")
            .RequirePermission(Permissions.ReviewsRead).Produces<IncidentReviewState>();
        var settings = group.MapGroup("/settings/reviews").WithTags("Settings").RequireTenant();
        settings.MapGet("/", async (TenantSettingsStore store, CancellationToken ct) => TypedResults.Ok(await store.GetAsync(ReviewSettings.Value, ct)))
            .WithName("GetReviewSettings").WithSummary("Whether reviews are offered or required for major incidents, whether authors may approve their own reviews, and the number prefix. Needs reviews.read.")
            .RequirePermission(Permissions.ReviewsRead).Produces<ReviewSettingsValue>();
        settings.MapPut("/", UpdateSettingsAsync).WithName("UpdateReviewSettings")
            .WithSummary("Change the review settings (mode Offered or Required, selfApproval, numberPrefix of 2–10 capital letters). Needs settings.manage; audited.")
            .RequirePermission(Permissions.SettingsManage).Produces<ReviewSettingsValue>().ProducesValidationProblem();
        return group;
    }

    internal static async Task<IResult> ListAsync([AsParameters] PageQuery page, ReviewStatus? status, string? q, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var query = db.IncidentReviews.AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(r => r.Status == s);
        }

        if (q?.Trim() is { Length: > 0 } text)
        {
            var pattern = $"%{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
            query = query.Where(r => EF.Functions.ILike(r.Number, pattern) || EF.Functions.ILike(r.Title.En ?? "", pattern) || EF.Functions.ILike(r.Title.Ar ?? "", pattern)
                || db.Tickets.Any(t => t.Id == r.IncidentId && EF.Functions.ILike(t.Number, pattern)));
        }

        var ordered = query.OrderByDescending(r => r.Sequence);
        var total = await ordered.LongCountAsync(cancellationToken);
        var rows = await ordered.Skip(page.Skip).Take(page.Size).ToListAsync(cancellationToken);
        return TypedResults.Ok(new PageResult<ReviewSummaryResponse>(await SummariesAsync(db, rows, cancellationToken), page.Number, page.Size, total));
    }

    internal static async Task<IResult> ForIncidentAsync(Guid id, ZelvoDbContext db, TenantSettingsStore settings, CurrentUser user, CancellationToken cancellationToken)
    {
        var incident = await db.Tickets.AsNoTracking().Include(t => t.Incident).SingleOrDefaultAsync(t => t.Id == id && t.Type == TicketType.Incident, cancellationToken);
        if (incident is null)
        {
            return FormsCommon.NotFound("incident");
        }

        var review = await db.IncidentReviews.AsNoTracking().SingleOrDefaultAsync(r => r.IncidentId == id, cancellationToken);
        var mode = (await settings.GetAsync(ReviewSettings.Value, cancellationToken)).Mode;
        var reason = ReviewService.NotReviewable(incident);
        return TypedResults.Ok(new IncidentReviewState(
            review is null ? null : (await SummariesAsync(db, [review], cancellationToken)).Single(),
            review is null && reason is null && user.Has(Permissions.IncidentsMajor),
            mode == ReviewMode.Required && incident.Incident?.IsMajor == true, reason));
    }

    internal static async Task<IResult> CreateAsync(
        CreateReviewRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, ReviewService reviews, CancellationToken cancellationToken)
    {
        var incident = await db.Tickets.Include(t => t.Incident).SingleOrDefaultAsync(t => t.Id == request.IncidentId && t.Type == TicketType.Incident, cancellationToken);
        if (incident is null)
        {
            return UserEndpoints.Validation("incidentId", "Choose an incident that exists.");
        }

        if (ReviewService.NotReviewable(incident) is { } reason)
        {
            return ApiProblem.Create(StatusCodes.Status422UnprocessableEntity, "not-reviewable", reason == "not-resolved"
                ? "Only resolved or closed incidents are reviewed." : "Only major incidents and P1 incidents are reviewed.");
        }

        if (await db.IncidentReviews.AnyAsync(r => r.IncidentId == incident.Id, cancellationToken))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "review-exists", "The incident already has a review.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var review = await reviews.CreateAsync(incident, user.Account!.Id, DateTimeOffset.UtcNow, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var saved = await db.IncidentReviews.AsNoTracking().SingleAsync(r => r.Id == review.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Created($"/api/v1/incident-reviews/{saved.Id}", await ResponseAsync(db, user, saved, cancellationToken));
    }

    internal static async Task<IResult> GetAsync(Guid id, HttpContext http, ZelvoDbContext db, CurrentUser user, CancellationToken cancellationToken)
    {
        var review = await db.IncidentReviews.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (review is null)
        {
            return NotFound();
        }

        FormsCommon.SetETag(http, review.Version);
        return TypedResults.Ok(await ResponseAsync(db, user, review, cancellationToken));
    }

    internal static async Task<IResult> UpdateAsync(
        Guid id, UpdateReviewRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (review, problem) = await LoadAsync(http, db, id, ReviewStatus.Draft, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var changed = new List<string>();
        foreach (var (name, input, max, set) in new (string, ReviewTextInput?, int, Action<LocalizedText>)[]
        {
            ("title", request.Title, IncidentReview.TitleMaxLength, v => review!.Title = v),
            ("summary", request.Summary, IncidentReview.TextMaxLength, v => review!.Summary = v),
            ("impact", request.Impact, IncidentReview.TextMaxLength, v => review!.Impact = v),
            ("rootCause", request.RootCause, IncidentReview.TextMaxLength, v => review!.RootCause = v),
            ("lessons", request.Lessons, IncidentReview.TextMaxLength, v => review!.Lessons = v),
        })
        {
            if (input is null)
            {
                continue;
            }

            if (Clean(input, max) is not { } value)
            {
                return UserEndpoints.Validation(name, $"Each language is at most {max} characters.");
            }

            if (name == "title" && !value.HasAnyValue)
            {
                return UserEndpoints.Validation("title", "Give a title in English or Arabic.");
            }

            set(value);
            changed.Add(name);
        }

        if (request.Timeline is { } marks)
        {
            var timeline = ReviewBuilder.ReadTimeline(review!.Timeline);
            foreach (var mark in marks)
            {
                var index = timeline.FindIndex(e => e.Ref == mark.Ref);
                if (index < 0)
                {
                    return UserEndpoints.Validation("timeline", $"The timeline has no entry {mark.Ref}.");
                }

                var note = mark.Note is null ? timeline[index].Note : Clean(mark.Note, 1000) is { } n
                    ? (n.HasAnyValue ? new ReviewText(n.En, n.Ar) : null)
                    : null;
                if (mark.Note is not null && Clean(mark.Note, 1000) is null)
                {
                    return UserEndpoints.Validation("timeline", "A note is at most 1000 characters in each language.");
                }

                timeline[index] = timeline[index] with { Hidden = mark.Hidden ?? timeline[index].Hidden, Note = note };
            }

            review.Timeline = ReviewBuilder.WriteTimeline(timeline);
            changed.Add("timeline");
        }

        review!.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Change, "reviews.edited", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number, ["fields"] = changed });
        return await SaveAsync(http, db, user, review, cancellationToken);
    }

    internal static async Task<IResult> RefreshAsync(Guid id, HttpContext http, ZelvoDbContext db, CurrentUser user, ReviewService reviews, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (review, problem) = await LoadAsync(http, db, id, ReviewStatus.Draft, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var incident = await db.Tickets.AsNoTracking().Include(t => t.Incident).SingleAsync(t => t.Id == review!.IncidentId, cancellationToken);
        await reviews.RefreshAsync(review!, incident, cancellationToken);
        review!.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Change, "reviews.timeline-built", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number });
        return await SaveAsync(http, db, user, review, cancellationToken);
    }

    internal static async Task<IResult> DraftAsync(
        Guid id, DraftReviewRequest? request, HttpContext http, ZelvoDbContext db, CurrentUser user, ReviewService reviews, CancellationToken cancellationToken)
    {
        var (review, problem) = await LoadAsync(http, db, id, ReviewStatus.Draft, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var language = request?.Language is LocalizedText.Arabic or LocalizedText.English ? request.Language : review!.Language;
        var availability = await reviews.AvailabilityAsync(cancellationToken);
        if (!availability.Available)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "ai-unavailable", availability.Reason == "limit-reached"
                ? "The monthly AI limit is reached." : "Drafting reviews with AI is not set up (Settings → AI → Features).");
        }

        var incident = await db.Tickets.AsNoTracking().Include(t => t.Incident).SingleAsync(t => t.Id == review!.IncidentId, cancellationToken);
        if (await reviews.DraftAsync(review!, incident, language, DateTimeOffset.UtcNow, cancellationToken) is { } error)
        {
            return ApiProblem.Create(StatusCodes.Status502BadGateway, "ai-failed", $"The AI could not draft the review ({error}).");
        }

        return await SaveAsync(http, db, user, review!, cancellationToken);
    }

    internal static async Task<IResult> SubmitAsync(
        Guid id, HttpContext http, ZelvoDbContext db, CurrentUser user, PendingNotifications notifications, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (review, problem) = await LoadAsync(http, db, id, ReviewStatus.Draft, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!review!.Summary.HasAnyValue)
        {
            return UserEndpoints.Validation("summary", "Write the summary before sending the review for approval.");
        }

        var me = user.Account!.Id;
        var now = DateTimeOffset.UtcNow;
        review.Status = ReviewStatus.InApproval;
        review.SubmittedById = me;
        review.SubmittedAt = now;
        review.ReturnReason = null;
        review.UpdatedAt = now;
        var managers = await ManagersAsync(db, cancellationToken);
        notifications.Add(new NotificationRequest(NotificationEvents.ReviewRequested, [.. managers.Where(m => m != me)], await ValuesAsync(db, review, cancellationToken),
            $"/reviews/{review.Id}", TicketId: review.IncidentId));
        audit.Add(AuditCategory.Change, "reviews.submitted", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number });
        return await SaveAsync(http, db, user, review, cancellationToken);
    }

    internal static async Task<IResult> ApproveAsync(
        Guid id, HttpContext http, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, PendingNotifications notifications, IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var (review, problem) = await LoadAsync(http, db, id, ReviewStatus.InApproval, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var me = user.Account!.Id;
        var self = (await settings.GetAsync(ReviewSettings.Value, cancellationToken)).SelfApproval;
        if (!self && (review!.SubmittedById == me || review.CreatedById == me))
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "four-eyes", "Another incident manager approves a review written or sent by you.");
        }

        var now = DateTimeOffset.UtcNow;
        review!.Status = ReviewStatus.Approved;
        review.ApprovedById = me;
        review.ApprovedAt = now;
        review.UpdatedAt = now;
        var writers = new[] { review.CreatedById, review.SubmittedById }.OfType<Guid>().Where(w => w != me).Distinct().ToList();
        if (writers.Count > 0)
        {
            notifications.Add(new NotificationRequest(NotificationEvents.ReviewApproved, writers, await ValuesAsync(db, review, cancellationToken),
                $"/reviews/{review.Id}", TicketId: review.IncidentId));
        }

        audit.Add(AuditCategory.Change, "reviews.approved", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number, ["selfApproval"] = review.SubmittedById == me || review.CreatedById == me });
        return await SaveAsync(http, db, user, review, cancellationToken);
    }

    internal static async Task<IResult> ReturnAsync(
        Guid id, ReturnReviewRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var (review, problem) = await LoadAsync(http, db, id, ReviewStatus.InApproval, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > IncidentReview.ReasonMaxLength)
        {
            return UserEndpoints.Validation("reason", $"Give the reason, up to {IncidentReview.ReasonMaxLength} characters.");
        }

        review!.Status = ReviewStatus.Draft;
        review.ReturnReason = reason;
        review.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Change, "reviews.returned", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number });
        return await SaveAsync(http, db, user, review, cancellationToken);
    }

    internal static async Task<IResult> AddActionAsync(
        Guid id, ReviewActionRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var review = await db.IncidentReviews.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (review is null)
        {
            return NotFound();
        }

        if (await db.ReviewActions.CountAsync(a => a.ReviewId == id, cancellationToken) >= ReviewAction.MaxPerReview)
        {
            return UserEndpoints.Validation("title", $"A review has at most {ReviewAction.MaxPerReview} action items.");
        }

        var title = ImprovementText.Clean(request.Title, ReviewAction.TitleMaxLength);
        if (title is not { HasAnyValue: true })
        {
            return UserEndpoints.Validation("title", $"Say what to do in English or Arabic, up to {ReviewAction.TitleMaxLength} characters.");
        }

        if (await CheckOwnerAsync(db, request.OwnerGroupId, request.OwnerId, cancellationToken) is { } ownerProblem)
        {
            return ownerProblem;
        }

        var position = await db.ReviewActions.Where(a => a.ReviewId == id).Select(a => (int?)a.Position).MaxAsync(cancellationToken) ?? 0;
        var action = new ReviewAction
        {
            ReviewId = id,
            Position = position + 1,
            Title = title,
            Description = ImprovementText.Clean(request.Description, ReviewAction.DescriptionMaxLength) ?? new LocalizedText(null, null),
            Kind = request.Kind ?? ReviewActionKind.Task,
            OwnerGroupId = request.OwnerGroupId,
            OwnerId = request.OwnerId,
            DueDate = request.DueDate,
        };
        db.ReviewActions.Add(action);
        review.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Change, "reviews.action.added", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number, ["actionId"] = action.Id, ["kind"] = action.Kind.ToString() });
        return await SaveAsync(http, db, user, review, cancellationToken);
    }

    internal static async Task<IResult> UpdateActionAsync(
        Guid id, Guid actionId, UpdateReviewActionRequest request, HttpContext http, ZelvoDbContext db, CurrentUser user, IAuditLog audit, CancellationToken cancellationToken)
    {
        var review = await db.IncidentReviews.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        var action = await db.ReviewActions.SingleOrDefaultAsync(a => a.Id == actionId && a.ReviewId == id, cancellationToken);
        if (review is null || action is null)
        {
            return FormsCommon.NotFound("review-action");
        }

        if (action.State != ReviewActionState.Proposed)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "action-decided", "The action item was already raised or dismissed.");
        }

        if (request.Title is not null)
        {
            if (ImprovementText.Clean(request.Title, ReviewAction.TitleMaxLength) is not { HasAnyValue: true } title)
            {
                return UserEndpoints.Validation("title", $"Say what to do in English or Arabic, up to {ReviewAction.TitleMaxLength} characters.");
            }

            action.Title = title;
        }

        if (request.Description is not null)
        {
            action.Description = ImprovementText.Clean(request.Description, ReviewAction.DescriptionMaxLength) ?? action.Description;
        }

        var groupId = request.ClearOwnerGroup ? null : request.OwnerGroupId ?? action.OwnerGroupId;
        var ownerId = request.ClearOwner ? null : request.OwnerId ?? action.OwnerId;
        if (await CheckOwnerAsync(db, groupId, ownerId, cancellationToken) is { } ownerProblem)
        {
            return ownerProblem;
        }

        action.OwnerGroupId = groupId;
        action.OwnerId = ownerId;
        action.Kind = request.Kind ?? action.Kind;
        action.DueDate = request.ClearDueDate ? null : request.DueDate ?? action.DueDate;
        if (request.Dismiss == true)
        {
            action.State = ReviewActionState.Dismissed;
            action.DecidedById = user.Account!.Id;
            action.DecidedAt = DateTimeOffset.UtcNow;
        }

        review.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(AuditCategory.Change, request.Dismiss == true ? "reviews.action.dismissed" : "reviews.action.changed", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number, ["actionId"] = action.Id });
        return await SaveAsync(http, db, user, review, cancellationToken);
    }

    internal static async Task<IResult> RaiseActionAsync(
        Guid id, Guid actionId, HttpContext http, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, ITenantContext tenant, ISearchIndexer indexer,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM incident_reviews WHERE id = {id} FOR UPDATE", cancellationToken);
        var review = await db.IncidentReviews.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        var action = await db.ReviewActions.SingleOrDefaultAsync(a => a.Id == actionId && a.ReviewId == id, cancellationToken);
        if (review is null || action is null)
        {
            return FormsCommon.NotFound("review-action");
        }

        if (action.State != ReviewActionState.Proposed)
        {
            return ApiProblem.Create(StatusCodes.Status409Conflict, "action-decided", "The action item was already raised or dismissed.");
        }

        var me = user.Account!.Id;
        var now = DateTimeOffset.UtcNow;
        var language = review.Language;
        var title = action.Title.GetOrFallback(language) ?? review.Number;
        var description = action.Description.GetOrFallback(language);
        var incident = await db.Tickets.Include(t => t.Incident).SingleAsync(t => t.Id == review.IncidentId, cancellationToken);
        string raised;
        switch (action.Kind)
        {
            case ReviewActionKind.Task:
                if (action.OwnerGroupId is not { } group)
                {
                    return UserEndpoints.Validation("ownerGroupId", "Choose the group that owns the task before raising it.");
                }

                var task = new RequestTask
                {
                    TicketId = incident.Id,
                    ReviewId = review.Id,
                    Key = $"pir-{action.Id:N}",
                    Name = Cut(action.Title, 150),
                    Description = Cut(action.Description, 1000),
                    Position = action.Position,
                    Stage = 0,
                    GroupId = group,
                    AssigneeId = action.OwnerId,
                    State = RequestTaskState.Open,
                    OpenedAt = now,
                    DueAt = action.DueDate is { } due ? await EndOfDayAsync(db, due, cancellationToken) : null,
                    CreatedAt = now,
                };
                db.RequestTasks.Add(task);
                action.TaskId = task.Id;
                raised = task.Key;
                break;
            case ReviewActionKind.Problem:
                if (!user.Has(Permissions.ProblemsEdit))
                {
                    return ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "Raising a problem needs problems.edit.");
                }

                tenant.NewRecordsClient = incident.ClientId;
                var problem = await ProblemCore.CreateAsync(http, db, settings, tenant, indexer,
                    new ProblemDraft(title, description, me, incident.CategoryId, Math.Clamp(incident.Incident?.Priority ?? 2, 1, 5), [incident.Id]), cancellationToken);
                audit.Add(AuditCategory.Change, "problems.incident.linked", "ticket", incident.Id.ToString(),
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["problemId"] = problem.Id, ["problem"] = problem.Number, ["incident"] = incident.Number });
                action.TicketId = problem.Id;
                raised = problem.Number;
                break;
            case ReviewActionKind.Change:
                if (!user.Has(Permissions.ChangesEdit))
                {
                    return ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "Raising a change needs changes.edit.");
                }

                tenant.NewRecordsClient = incident.ClientId;
                var change = await ChangeCore.CreateAsync(db, settings, tenant, indexer,
                    new ChangeDraft(title, description, ChangeKind.Normal, me, incident.CategoryId, null, null, null, null, null, null), cancellationToken);
                // The change fixes the problems the incident is linked to.
                foreach (var problemId in await db.ProblemIncidents.AsNoTracking().Where(l => l.IncidentId == incident.Id).Select(l => l.ProblemId).Take(5).ToListAsync(cancellationToken))
                {
                    db.ChangeLinks.Add(new ChangeLink { ChangeId = change.Id, TicketId = problemId, Kind = ChangeLinkKind.Fixes, LinkedById = me, LinkedAt = now });
                }

                action.TicketId = change.Id;
                raised = change.Number;
                break;
            default:
                if (!user.Has(Permissions.ImprovementManage))
                {
                    return ApiProblem.Create(StatusCodes.Status403Forbidden, "forbidden", "Adding to the improvement register needs improvement.manage.");
                }

                var prefix = (await settings.GetAsync(ImprovementSettings.Register, cancellationToken)).NumberPrefix;
                var sequence = (await db.Database.SqlQuery<long>($"""
                    INSERT INTO improvement_number_sequences (tenant_id, last_value) VALUES ({tenant.TenantId!.Value}, 1)
                    ON CONFLICT (tenant_id) DO UPDATE SET last_value = improvement_number_sequences.last_value + 1
                    RETURNING last_value AS "Value"
                    """).ToListAsync(cancellationToken)).Single();
                var item = new ImprovementItem
                {
                    ClientId = incident.ClientId,
                    Number = TicketNumbers.Format(prefix, sequence),
                    Sequence = sequence,
                    Title = Cut(action.Title, ImprovementItem.TitleMaxLength),
                    Description = Cut(action.Description, ImprovementItem.DescriptionMaxLength),
                    Source = ImprovementSource.Review,
                    OwnerId = action.OwnerId,
                    OwnerGroupId = action.OwnerGroupId,
                    TargetDate = action.DueDate,
                    CreatedById = me,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.ImprovementItems.Add(item);
                db.ImprovementItemTickets.Add(new ImprovementItemTicket { ItemId = item.Id, TicketId = incident.Id, LinkedById = me, LinkedAt = now });
                audit.Add(AuditCategory.Change, "improvement.item.created", "improvement_item", item.Id.ToString(),
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = item.Number, ["source"] = nameof(ImprovementSource.Review), ["reviewId"] = review.Id });
                action.ImprovementItemId = item.Id;
                raised = item.Number;
                break;
        }

        action.State = ReviewActionState.Raised;
        action.DecidedById = me;
        action.DecidedAt = now;
        review.UpdatedAt = now;
        audit.Add(AuditCategory.Change, "reviews.action.raised", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number, ["actionId"] = action.Id, ["kind"] = action.Kind.ToString(), ["raised"] = raised });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var saved = await db.IncidentReviews.AsNoTracking().SingleAsync(r => r.Id == id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok(await ResponseAsync(db, user, saved, cancellationToken));
    }

    internal static async Task<IResult> ExportAsync(
        Guid id, ExportReviewRequest? body, ZelvoDbContext db, CurrentUser user, TenantSettingsStore settings, IAuditLog audit, TimeProvider time, CancellationToken cancellationToken)
    {
        var review = await db.IncidentReviews.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (review is null)
        {
            return NotFound();
        }

        var me = user.Account!;
        if (await db.DocumentExports.CountAsync(e => e.RequestedById == me.Id && e.Status == ExportStatus.Pending, cancellationToken) >= 5)
        {
            return ApiProblem.Create(StatusCodes.Status429TooManyRequests, "too-many-exports", "Wait for your other exports to finish.");
        }

        var language = body?.Language is LocalizedText.Arabic or LocalizedText.English ? body.Language
            : me.PreferredLanguage is LocalizedText.Arabic or LocalizedText.English ? me.PreferredLanguage!
            : await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken) is LocalizedText.Arabic ? LocalizedText.Arabic : LocalizedText.English;
        var sheet = await ReviewSheets.BuildAsync(db, user, review, language, time, cancellationToken);
        var export = new DocumentExport { Kind = ExportKind.IncidentReview, Parameters = sheet.Write(), Language = language, StaffView = true, RequestedById = me.Id };
        db.DocumentExports.Add(export);
        audit.Add(AuditCategory.View, "reviews.exported", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number, ["exportId"] = export.Id.ToString(), ["language"] = language });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Accepted($"/api/v1/exports/{export.Id}", new Assets.ExportStarted(export.Id, export.Status));
    }

    internal static async Task<Results<Ok<ReviewSettingsValue>, ValidationProblem>> UpdateSettingsAsync(
        UpdateReviewSettingsRequest request, TenantSettingsStore store, ZelvoDbContext db, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(ReviewSettings.Value, cancellationToken);
        var value = new ReviewSettingsValue(request.Mode ?? current.Mode, request.SelfApproval ?? current.SelfApproval, request.NumberPrefix?.Trim() ?? current.NumberPrefix);
        if (!value.IsValid())
        {
            return UserEndpoints.Validation("numberPrefix", "Use 2–10 capital letters A–Z for the prefix.");
        }

        await store.SetAsync(ReviewSettings.Value, value, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(value);
    }

    // ---- helpers ----

    /// <summary>Active people who hold incidents.major (the incident managers, decision 16), at most 50.</summary>
    internal static Task<List<Guid>> ManagersAsync(ZelvoDbContext db, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking()
            .Where(u => u.Status == Data.Identity.UserStatus.Active && u.ErasedAt == null && u.Roles.Any(r => r.Role!.Permissions.Any(p => p.Permission == Permissions.IncidentsMajor)))
            .Select(u => u.Id).Take(50).ToListAsync(cancellationToken);

    internal static async Task<Dictionary<string, PlaceholderValue>> ValuesAsync(ZelvoDbContext db, IncidentReview review, CancellationToken cancellationToken)
    {
        var incident = await db.Tickets.AsNoTracking().Where(t => t.Id == review.IncidentId).Select(t => new { t.Number, t.Title }).SingleAsync(cancellationToken);
        return new Dictionary<string, PlaceholderValue>(StringComparer.Ordinal)
        {
            [Placeholders.ReviewNumber] = PlaceholderValue.OfText(review.Number),
            [Placeholders.ReviewTitle] = PlaceholderValue.OfText(review.Title),
            [Placeholders.TicketNumber] = PlaceholderValue.OfText(incident.Number),
            [Placeholders.TicketTitle] = PlaceholderValue.OfText(incident.Title),
        };
    }

    private static async Task<DateTimeOffset> EndOfDayAsync(ZelvoDbContext db, DateOnly day, CancellationToken cancellationToken)
    {
        var zoneId = await db.BusinessCalendars.AsNoTracking().Where(c => c.IsDefault).Select(c => c.TimeZone).FirstOrDefaultAsync(cancellationToken)
            ?? Data.Sla.BusinessCalendar.DefaultTimeZone;
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            zone = TimeZoneInfo.Utc;
        }

        var local = day.ToDateTime(new TimeOnly(23, 59));
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static LocalizedText Cut(LocalizedText text, int max)
    {
        string? Part(string? value) => value is null ? null : value.Length <= max ? value : value[..max];
        return new LocalizedText(Part(text.En), Part(text.Ar));
    }

    private static LocalizedText? Clean(ReviewTextInput input, int max)
    {
        var en = string.IsNullOrWhiteSpace(input.En) ? null : input.En.Trim();
        var ar = string.IsNullOrWhiteSpace(input.Ar) ? null : input.Ar.Trim();
        return en?.Length > max || ar?.Length > max ? null : new LocalizedText(en, ar);
    }

    private static async Task<IResult?> CheckOwnerAsync(ZelvoDbContext db, Guid? groupId, Guid? ownerId, CancellationToken cancellationToken)
    {
        if (groupId is { } group && !await db.SupportGroups.AnyAsync(g => g.Id == group && g.Active, cancellationToken))
        {
            return UserEndpoints.Validation("ownerGroupId", "Choose an active group.");
        }

        if (ownerId is { } owner)
        {
            if (!await db.Users.AnyAsync(u => u.Id == owner && u.Status == Data.Identity.UserStatus.Active, cancellationToken))
            {
                return UserEndpoints.Validation("ownerId", "Choose an active person.");
            }

            if (groupId is { } g && !await db.SupportGroupMembers.AnyAsync(m => m.GroupId == g && m.UserId == owner, cancellationToken))
            {
                return UserEndpoints.Validation("ownerId", "The owner is not a member of the owner group.");
            }
        }

        return null;
    }

    private static async Task<(IncidentReview? Review, IResult? Problem)> LoadAsync(HttpContext http, ZelvoDbContext db, Guid id, ReviewStatus needed, CancellationToken cancellationToken)
    {
        var review = await db.IncidentReviews.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (review is null)
        {
            return (null, NotFound());
        }

        var ifMatch = http.Request.Headers.IfMatch.ToString();
        if (ifMatch.Length > 0)
        {
            if (!uint.TryParse(ifMatch.Trim().Replace("W/", "", StringComparison.Ordinal).Trim('"'), out var version) || version != review.Version)
            {
                return (null, FormsCommon.VersionMismatch());
            }

            db.Entry(review).Property(r => r.Version).OriginalValue = version;
        }

        if (review.Status != needed)
        {
            return (null, ApiProblem.Create(StatusCodes.Status409Conflict, "review-status", needed switch
            {
                ReviewStatus.Draft => "Only drafts are changed; send the review back to draft first.",
                ReviewStatus.InApproval => "Only reviews sent for approval are approved or sent back.",
                _ => "The review is not in the right status.",
            }));
        }

        return (review, null);
    }

    private static async Task<IResult> SaveAsync(HttpContext http, ZelvoDbContext db, CurrentUser user, IncidentReview review, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FormsCommon.VersionMismatch();
        }

        var saved = await db.IncidentReviews.AsNoTracking().SingleAsync(r => r.Id == review.Id, cancellationToken);
        FormsCommon.SetETag(http, saved.Version);
        return TypedResults.Ok(await ResponseAsync(db, user, saved, cancellationToken));
    }

    private static ProblemHttpResult NotFound() => FormsCommon.NotFound("incident-review");

    internal static async Task<List<ReviewSummaryResponse>> SummariesAsync(ZelvoDbContext db, IReadOnlyList<IncidentReview> rows, CancellationToken cancellationToken)
    {
        var incidentIds = rows.Select(r => r.IncidentId).ToList();
        var incidents = await db.Tickets.AsNoTracking().Where(t => incidentIds.Contains(t.Id)).Select(t => new { t.Id, t.Number, t.Title, t.State, Major = t.Incident!.IsMajor, t.Incident.Priority })
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        var ids = rows.Select(r => r.Id).ToList();
        var open = await db.ReviewActions.AsNoTracking().Where(a => ids.Contains(a.ReviewId) && a.State == ReviewActionState.Proposed).GroupBy(a => a.ReviewId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var tasks = await db.RequestTasks.AsNoTracking().Where(t => t.ReviewId != null && ids.Contains(t.ReviewId.Value) && (t.State == RequestTaskState.Open || t.State == RequestTaskState.InProgress))
            .GroupBy(t => t.ReviewId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return [.. rows.Select(r =>
        {
            var incident = incidents.GetValueOrDefault(r.IncidentId);
            return new ReviewSummaryResponse(r.Id, r.Number, LocalizedTextDto.From(r.Title), r.Status, r.Language,
                new ReviewIncidentRef(r.IncidentId, incident?.Number ?? string.Empty, incident?.Title ?? string.Empty, incident?.State ?? TicketState.Closed, incident?.Major ?? false, incident?.Priority ?? 0),
                open.GetValueOrDefault(r.Id), tasks.GetValueOrDefault(r.Id), r.CreatedAt, r.UpdatedAt, r.ApprovedAt);
        })];
    }

    internal static async Task<ReviewResponse> ResponseAsync(ZelvoDbContext db, CurrentUser user, IncidentReview review, CancellationToken cancellationToken)
    {
        var summary = (await SummariesAsync(db, [review], cancellationToken)).Single();
        var actions = await db.ReviewActions.AsNoTracking().Where(a => a.ReviewId == review.Id).OrderBy(a => a.Position).ToListAsync(cancellationToken);
        var taskIds = actions.Select(a => a.TaskId).OfType<Guid>().ToList();
        var tasks = await db.RequestTasks.AsNoTracking().Where(t => taskIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, cancellationToken);
        var ticketIds = actions.Select(a => a.TicketId).OfType<Guid>().ToList();
        var problems = await db.ProblemIncidents.AsNoTracking().Where(l => l.IncidentId == review.IncidentId).Select(l => l.ProblemId).ToListAsync(cancellationToken);
        var changeIds = await db.ChangeLinks.AsNoTracking().Where(l => l.TicketId == review.IncidentId || problems.Contains(l.TicketId)).Select(l => l.ChangeId).ToListAsync(cancellationToken);
        var linkIds = ticketIds.Concat(problems).Concat(changeIds).Distinct().ToList();
        var linked = await db.Tickets.AsNoTracking().Where(t => linkIds.Contains(t.Id)).Select(t => new ReviewLinkResponse(t.Id, t.Number, t.Type, t.Title, t.State))
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        var itemIds = actions.Select(a => a.ImprovementItemId).OfType<Guid>().ToList();
        var items = await db.ImprovementItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => new ReviewItemRef(i.Id, i.Number, i.Status), cancellationToken);
        var refs = await DirectoryRefs.LoadAsync(db, cancellationToken);
        var names = await IncidentEndpoints.Names(db, actions.Select(a => a.OwnerId ?? Guid.Empty)
            .Concat([review.CreatedById ?? Guid.Empty, review.SubmittedById ?? Guid.Empty, review.ApprovedById ?? Guid.Empty]), cancellationToken);
        var sources = ReviewBuilder.ReadSources(review.Sources);
        var me = user.Account?.Id;
        var manager = user.Has(Permissions.IncidentsMajor);
        var self = false;
        if (manager && review.Status == ReviewStatus.InApproval)
        {
            self = (await db.TenantSettings.AsNoTracking().Where(s => s.Key == ReviewSettings.Value.Key).Select(s => s.Value).SingleOrDefaultAsync(cancellationToken)) is { } raw
                && JsonDocument.Parse(raw).RootElement.TryGetProperty("selfApproval", out var flag) && flag.ValueKind == JsonValueKind.True;
        }

        var now = DateTimeOffset.UtcNow;
        PersonResponse? Person(Guid? id) => id is { } p ? new PersonResponse(p, names.GetValueOrDefault(p)) : null;
        return new ReviewResponse(
            summary, LocalizedTextDto.From(review.Summary), LocalizedTextDto.From(review.Impact), LocalizedTextDto.From(review.RootCause), LocalizedTextDto.From(review.Lessons),
            ReviewBuilder.ReadTimeline(review.Timeline), ReviewBuilder.ReadImpact(review.ImpactFacts), sources,
            [.. actions.Select(a =>
            {
                var task = a.TaskId is { } t ? tasks.GetValueOrDefault(t) : null;
                return new ReviewActionResponse(a.Id, a.Position, LocalizedTextDto.From(a.Title), LocalizedTextDto.From(a.Description), a.Kind, a.State, refs.Group(a.OwnerGroupId), Person(a.OwnerId),
                    a.DueDate, JsonSerializer.Deserialize<List<string>>(a.Sources) ?? [], a.ProposedByAi,
                    task is null ? null : new ReviewTaskRef(task.Id, task.State, task.DueAt, task.DueAt is { } due && due < now && task.State is RequestTaskState.Open or RequestTaskState.InProgress),
                    a.TicketId is { } tk ? linked.GetValueOrDefault(tk) : null, a.ImprovementItemId is { } ii ? items.GetValueOrDefault(ii) : null);
            })],
            [.. problems.Select(p => linked.GetValueOrDefault(p)).OfType<ReviewLinkResponse>()],
            [.. changeIds.Distinct().Select(c => linked.GetValueOrDefault(c)).OfType<ReviewLinkResponse>()],
            review.DraftedAt, review.DraftedLanguages?.Split(',') ?? [], Person(review.CreatedById), Person(review.SubmittedById), review.SubmittedAt, review.ReturnReason,
            Person(review.ApprovedById),
            manager && review.Status == ReviewStatus.Draft,
            manager && review.Status == ReviewStatus.InApproval && (self || (review.SubmittedById != me && review.CreatedById != me)),
            manager, $"\"{review.Version}\"");
    }
}

/// <summary>The incident of a review.</summary>
internal sealed record ReviewIncidentRef(Guid Id, string Number, string Title, TicketState State, bool Major, int Priority);

/// <summary>A review in a list.</summary>
internal sealed record ReviewSummaryResponse(
    Guid Id, string Number, LocalizedTextDto Title, ReviewStatus Status, string Language, ReviewIncidentRef Incident, int ProposedActions, int OpenTasks,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? ApprovedAt);

/// <summary>A problem or change linked to a review.</summary>
internal sealed record ReviewLinkResponse(Guid Id, string Number, TicketType Type, string Title, TicketState State);

/// <summary>The improvement item an action became.</summary>
internal sealed record ReviewItemRef(Guid Id, string Number, ImprovementStatus Status);

/// <summary>The task an action became.</summary>
internal sealed record ReviewTaskRef(Guid Id, RequestTaskState State, DateTimeOffset? DueAt, bool Overdue);

/// <summary>An action item of a review.</summary>
internal sealed record ReviewActionResponse(
    Guid Id, int Position, LocalizedTextDto Title, LocalizedTextDto Description, ReviewActionKind Kind, ReviewActionState State, NamedRef? OwnerGroup, PersonResponse? Owner,
    DateOnly? DueDate, IReadOnlyList<string> Sources, bool ProposedByAi, ReviewTaskRef? Task, ReviewLinkResponse? Ticket, ReviewItemRef? ImprovementItem);

/// <summary>A post-incident review.</summary>
/// <param name="Review">Number, title, status, incident and counts.</param>
/// <param name="Summary">What happened.</param>
/// <param name="Impact">The impact in words.</param>
/// <param name="RootCause">The root cause.</param>
/// <param name="Lessons">What went well and what to do better.</param>
/// <param name="Timeline">The timeline, oldest first, each entry with its source.</param>
/// <param name="ImpactFacts">The impact figures.</param>
/// <param name="Sources">The timeline references each section rests on.</param>
/// <param name="Actions">Action items in order.</param>
/// <param name="Problems">Problems linked to the incident.</param>
/// <param name="Changes">Changes linked to the incident or its problems.</param>
/// <param name="DraftedAt">When the AI last drafted it.</param>
/// <param name="DraftedLanguages">Languages the AI drafted.</param>
/// <param name="CreatedBy">Who started it (none: Zelvo, for required reviews).</param>
/// <param name="SubmittedBy">Who sent it for approval.</param>
/// <param name="SubmittedAt">When.</param>
/// <param name="ReturnReason">Why it was sent back.</param>
/// <param name="ApprovedBy">Who approved it.</param>
/// <param name="MayEdit">The caller may edit it now.</param>
/// <param name="MayApprove">The caller may approve or send it back now.</param>
/// <param name="MayRaise">The caller may add and raise action items.</param>
/// <param name="Etag">Send as If-Match.</param>
internal sealed record ReviewResponse(
    ReviewSummaryResponse Review, LocalizedTextDto Summary, LocalizedTextDto Impact, LocalizedTextDto RootCause, LocalizedTextDto Lessons,
    IReadOnlyList<TimelineEntry> Timeline, ImpactFacts? ImpactFacts, IReadOnlyDictionary<string, List<string>> Sources, IReadOnlyList<ReviewActionResponse> Actions,
    IReadOnlyList<ReviewLinkResponse> Problems, IReadOnlyList<ReviewLinkResponse> Changes, DateTimeOffset? DraftedAt, IReadOnlyList<string> DraftedLanguages,
    PersonResponse? CreatedBy, PersonResponse? SubmittedBy, DateTimeOffset? SubmittedAt, string? ReturnReason, PersonResponse? ApprovedBy,
    bool MayEdit, bool MayApprove, bool MayRaise, string Etag);

/// <summary>An incident's review and whether one can be started.</summary>
/// <param name="Review">Its review, if any.</param>
/// <param name="CanStart">The caller may start one now.</param>
/// <param name="Required">The tenant requires reviews of major incidents (Zelvo starts it when the incident is resolved).</param>
/// <param name="NotReviewable">Why it cannot be reviewed: not-major or not-resolved.</param>
internal sealed record IncidentReviewState(ReviewSummaryResponse? Review, bool CanStart, bool Required, string? NotReviewable);

/// <summary>A bilingual review text, up to 10,000 characters a language.</summary>
public sealed class ReviewTextInput
{
    /// <summary>English.</summary>
    [StringLength(IncidentReview.TextMaxLength)]
    public string? En { get; init; }

    /// <summary>Arabic.</summary>
    [StringLength(IncidentReview.TextMaxLength)]
    public string? Ar { get; init; }
}

/// <summary>Starting a review.</summary>
public sealed class CreateReviewRequest
{
    /// <summary>The resolved or closed major incident or P1.</summary>
    [Required]
    public Guid IncidentId { get; init; }
}

/// <summary>Hiding a timeline entry or noting it.</summary>
public sealed class TimelineMarkRequest
{
    /// <summary>The entry's reference, for example e3.</summary>
    [Required, StringLength(10)]
    public string Ref { get; init; } = string.Empty;

    /// <summary>Hide it (true) or show it again (false).</summary>
    public bool? Hidden { get; init; }

    /// <summary>A note in English and/or Arabic; empty removes it.</summary>
    public ReviewTextInput? Note { get; init; }
}

/// <summary>Changes to a draft; only what is sent changes.</summary>
public sealed class UpdateReviewRequest
{
    /// <summary>Title.</summary>
    public ReviewTextInput? Title { get; init; }

    /// <summary>Summary.</summary>
    public ReviewTextInput? Summary { get; init; }

    /// <summary>Impact.</summary>
    public ReviewTextInput? Impact { get; init; }

    /// <summary>Root cause.</summary>
    public ReviewTextInput? RootCause { get; init; }

    /// <summary>Lessons.</summary>
    public ReviewTextInput? Lessons { get; init; }

    /// <summary>Timeline entries to hide, show or note.</summary>
    [MaxLength(300)]
    public IReadOnlyList<TimelineMarkRequest>? Timeline { get; init; }
}

/// <summary>Asking the AI for a draft.</summary>
public sealed class DraftReviewRequest
{
    /// <summary><c>en</c> or <c>ar</c>; the incident's language by default.</summary>
    public string? Language { get; init; }
}

/// <summary>Sending a review back to draft.</summary>
public sealed class ReturnReviewRequest
{
    /// <summary>Why.</summary>
    public string? Reason { get; init; }
}

/// <summary>Asking for a review as a PDF.</summary>
public sealed class ExportReviewRequest
{
    /// <summary><c>en</c> or <c>ar</c>; the caller's language by default.</summary>
    public string? Language { get; init; }
}

/// <summary>A new action item.</summary>
public sealed class ReviewActionRequest
{
    /// <summary>What to do.</summary>
    [Required]
    public LocalizedTextInput? Title { get; init; }

    /// <summary>More detail.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>Task (default), Problem, Change or Improvement.</summary>
    public ReviewActionKind? Kind { get; init; }

    /// <summary>The group that owns it (needed to raise a task).</summary>
    public Guid? OwnerGroupId { get; init; }

    /// <summary>The person who owns it (a member of the group).</summary>
    public Guid? OwnerId { get; init; }

    /// <summary>When it is due.</summary>
    public DateOnly? DueDate { get; init; }
}

/// <summary>Changes to an action item; only what is sent changes.</summary>
public sealed class UpdateReviewActionRequest
{
    /// <summary>What to do.</summary>
    public LocalizedTextInput? Title { get; init; }

    /// <summary>More detail.</summary>
    public LocalizedTextInput? Description { get; init; }

    /// <summary>What it becomes.</summary>
    public ReviewActionKind? Kind { get; init; }

    /// <summary>Owner group.</summary>
    public Guid? OwnerGroupId { get; init; }

    /// <summary>Remove the owner group.</summary>
    public bool ClearOwnerGroup { get; init; }

    /// <summary>Owner.</summary>
    public Guid? OwnerId { get; init; }

    /// <summary>Remove the owner.</summary>
    public bool ClearOwner { get; init; }

    /// <summary>Due date.</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>Remove the due date.</summary>
    public bool ClearDueDate { get; init; }

    /// <summary>Leave it out of the follow-up.</summary>
    public bool? Dismiss { get; init; }
}

/// <summary>Changes to the review settings.</summary>
public sealed class UpdateReviewSettingsRequest
{
    /// <summary>Offered or Required.</summary>
    public ReviewMode? Mode { get; init; }

    /// <summary>Authors may approve their own reviews.</summary>
    public bool? SelfApproval { get; init; }

    /// <summary>Prefix of review numbers.</summary>
    public string? NumberPrefix { get; init; }
}
