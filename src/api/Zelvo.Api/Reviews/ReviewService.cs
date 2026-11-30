using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Zelvo.Ai;
using Zelvo.Ai.Features;
using Zelvo.Api.Identity;
using Zelvo.Api.Settings;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Localization;
using Zelvo.Data.Reviews;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Tickets;

namespace Zelvo.Api.Reviews;

/// <summary>Whether a tenant requires post-incident reviews or only offers them (decision 16).</summary>
public enum ReviewMode
{
    /// <summary>A review is offered when a major incident is resolved; the incident manager starts it.</summary>
    Offered,

    /// <summary>Zelvo starts a review for every major incident when it is resolved.</summary>
    Required,
}

/// <summary>Settings → Post-incident reviews (task P1; decision 16).</summary>
/// <param name="Mode">Offered (default) or Required.</param>
/// <param name="SelfApproval">The incident manager who wrote or sent a review may approve it too (off by default: a second holder of incidents.major approves).</param>
/// <param name="NumberPrefix">Prefix of review numbers (<c>PIR-000123</c>).</param>
public sealed record ReviewSettingsValue(ReviewMode Mode, bool SelfApproval, string NumberPrefix)
{
    /// <summary>Decision 16: offered, approval by a second incident manager, PIR.</summary>
    public static ReviewSettingsValue Default { get; } = new(ReviewMode.Offered, false, "PIR");

    /// <summary>A valid value.</summary>
    public bool IsValid() => Enum.IsDefined(Mode) && Knowledge.KnowledgeSettings.IsPrefix(NumberPrefix);
}

/// <summary>Settings of post-incident reviews.</summary>
internal static class ReviewSettings
{
    public static SettingDefinition<ReviewSettingsValue> Value { get; } =
        new("reviews.settings", ReviewSettingsValue.Default, Permissions.SettingsManage, v => v.IsValid());
}

/// <summary>
/// The shared steps of post-incident reviews (module 24, task P1): which incidents may be reviewed,
/// starting a review (its number, timeline and impact), building them again, and the AI draft.
/// Used by the endpoints, the job for tenants that require reviews and the demo seeder.
/// </summary>
internal sealed class ReviewService(
    ZelvoDbContext db, TenantSettingsStore settings, ITenantContext tenant, IAuditLog audit, IAiGateway gateway, IncidentReviewDrafter drafter)
{
    /// <summary>Why <paramref name="incident"/> cannot be reviewed, or null: it is resolved or closed, and a major incident or a P1.</summary>
    public static string? NotReviewable(Ticket incident) =>
        incident.Type != TicketType.Incident ? "not-an-incident"
        : incident.Incident is not { } i || (!i.IsMajor && i.Priority != 1) ? "not-major"
        : incident.State is not (TicketState.Resolved or TicketState.Closed) ? "not-resolved"
        : null;

    /// <summary>The incident's language: its requester's, else the tenant's default.</summary>
    public async Task<string> LanguageOfAsync(Ticket incident, CancellationToken cancellationToken)
    {
        var preferred = await db.Users.AsNoTracking().Where(u => u.Id == incident.RequesterId).Select(u => u.PreferredLanguage).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (preferred is LocalizedText.Arabic or LocalizedText.English)
        {
            return preferred;
        }

        return await settings.GetAsync(LocalizationSettings.DefaultLanguage, cancellationToken).ConfigureAwait(false) is LocalizedText.Arabic ? LocalizedText.Arabic : LocalizedText.English;
    }

    /// <summary>Stages a new review of <paramref name="incident"/> with its number, timeline and impact (inside the caller's transaction).</summary>
    public async Task<IncidentReview> CreateAsync(Ticket incident, Guid? createdById, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var prefix = (await settings.GetAsync(ReviewSettings.Value, cancellationToken).ConfigureAwait(false)).NumberPrefix;
        var sequence = (await db.Database.SqlQuery<long>($"""
            INSERT INTO review_number_sequences (tenant_id, last_value) VALUES ({tenant.TenantId!.Value}, 1)
            ON CONFLICT (tenant_id) DO UPDATE SET last_value = review_number_sequences.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(cancellationToken).ConfigureAwait(false)).Single();
        var language = await LanguageOfAsync(incident, cancellationToken).ConfigureAwait(false);
        var title = incident.Title.Length > IncidentReview.TitleMaxLength ? incident.Title[..IncidentReview.TitleMaxLength] : incident.Title;
        var review = new IncidentReview
        {
            Number = TicketNumbers.Format(prefix, sequence),
            Sequence = sequence,
            IncidentId = incident.Id,
            Language = language,
            Title = language == LocalizedText.Arabic ? new LocalizedText(null, title) : new LocalizedText(title, null),
            CreatedById = createdById,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await RefreshAsync(review, incident, cancellationToken).ConfigureAwait(false);
        db.IncidentReviews.Add(review);
        audit.Add(AuditCategory.Change, "reviews.created", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number, ["incidentId"] = incident.Id, ["incident"] = incident.Number, ["by"] = createdById is null ? "zelvo" : "person" });
        return review;
    }

    /// <summary>Builds the timeline and impact again from the incident's records, keeping the notes and hidden marks.</summary>
    public async Task RefreshAsync(IncidentReview review, Ticket incident, CancellationToken cancellationToken)
    {
        var timeline = await ReviewBuilder.TimelineAsync(db, incident, ReviewBuilder.ReadTimeline(review.Timeline), cancellationToken).ConfigureAwait(false);
        review.Timeline = ReviewBuilder.WriteTimeline(timeline);
        review.ImpactFacts = JsonSerializer.Serialize(await ReviewBuilder.ImpactAsync(db, incident, cancellationToken).ConfigureAwait(false), ReviewBuilder.Json);
    }

    /// <summary>Whether the AI feature can draft reviews now, and why not.</summary>
    public async Task<AiFeatureAvailability> AvailabilityAsync(CancellationToken cancellationToken) =>
        (await gateway.AvailabilityAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(a => a.Feature == AiFeatures.IncidentReview)
        ?? new AiFeatureAvailability(AiFeatures.IncidentReview, false, "ai-off");

    /// <summary>
    /// Drafts <paramref name="review"/> in <paramref name="language"/> with the AI: that language's
    /// title, summary, impact, root cause and lessons are replaced with the draft and their sources
    /// recorded; the first draft adds the AI's action items, a later one in the other language fills
    /// in their other language. Returns the AI's error code, or null.
    /// </summary>
    public async Task<string?> DraftAsync(IncidentReview review, Ticket incident, string language, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var timeline = ReviewBuilder.ReadTimeline(review.Timeline).Where(e => !e.Hidden).ToList();
        var facts = ReviewBuilder.ReadImpact(review.ImpactFacts);
        var children = await db.Tickets.AsNoTracking().Where(t => t.ParentId == incident.Id).Select(t => t.RequesterId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var people = children.Append(incident.RequesterId).Distinct().ToList();
        var commenters = await db.TicketComments.AsNoTracking().Where(c => c.TicketId == incident.Id).Select(c => c.AuthorId).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        people.AddRange(commenters);
        var personal = (await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).Select(u => new { u.DisplayName, u.Email }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .SelectMany(u => new[] { u.DisplayName, u.Email }).OfType<string>().Where(v => v.Length > 2).Distinct(StringComparer.Ordinal).ToList();
        var analysis = await ReviewBuilder.AnalysisAsync(db, incident.Id, cancellationToken).ConfigureAwait(false);
        var draft = await drafter.DraftAsync(review.Id.ToString(), language, $"{incident.Number}: {incident.Title}\n{incident.Description}\nResolution notes: {incident.ResolutionNotes}",
            [.. timeline.Select(e => new ReviewTimelineInput(e.Ref, e.At, e.Kind, ReviewBuilder.Describe(e)))],
            facts is null ? "No figures." : ReviewBuilder.ImpactText(facts), analysis, personal, cancellationToken).ConfigureAwait(false);
        if (!draft.Succeeded)
        {
            return draft.Call.ErrorCode ?? "ai-failed";
        }

        LocalizedText Set(LocalizedText current, string? text, int max)
        {
            var value = text is null ? null : text.Length > max ? text[..max] : text;
            return language == LocalizedText.Arabic ? new LocalizedText(current.En, value ?? current.Ar) : new LocalizedText(value ?? current.En, current.Ar);
        }

        review.Title = Set(review.Title, draft.Title, IncidentReview.TitleMaxLength);
        review.Summary = Set(review.Summary, draft.Summary.Text, IncidentReview.TextMaxLength);
        review.Impact = Set(review.Impact, draft.Impact.Text, IncidentReview.TextMaxLength);
        review.RootCause = Set(review.RootCause, draft.RootCause.Text, IncidentReview.TextMaxLength);
        review.Lessons = Set(review.Lessons, draft.Lessons.Text, IncidentReview.TextMaxLength);
        var sources = ReviewBuilder.ReadSources(review.Sources);
        void Merge(string key, DraftedSection section)
        {
            if (section.Text is not null)
            {
                sources[key] = [.. (sources.GetValueOrDefault(key) ?? []).Union(section.Sources, StringComparer.Ordinal)];
            }
        }

        Merge("summary", draft.Summary);
        Merge("impact", draft.Impact);
        Merge("rootCause", draft.RootCause);
        Merge("lessons", draft.Lessons);
        review.Sources = JsonSerializer.Serialize(sources, ReviewBuilder.Json);

        var existing = await db.ReviewActions.Where(a => a.ReviewId == review.Id && a.ProposedByAi).OrderBy(a => a.Position).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (existing.Count == 0)
        {
            var position = await db.ReviewActions.Where(a => a.ReviewId == review.Id).Select(a => (int?)a.Position).MaxAsync(cancellationToken).ConfigureAwait(false) ?? 0;
            foreach (var action in draft.Actions.Take(ReviewAction.MaxPerReview))
            {
                var kind = Enum.TryParse<ReviewActionKind>(action.Kind, out var k) ? k : ReviewActionKind.Task;
                db.ReviewActions.Add(new ReviewAction
                {
                    ReviewId = review.Id,
                    Position = ++position,
                    Title = language == LocalizedText.Arabic ? new LocalizedText(null, action.Title) : new LocalizedText(action.Title, null),
                    Description = language == LocalizedText.Arabic ? new LocalizedText(null, action.Description) : new LocalizedText(action.Description, null),
                    Kind = kind,
                    Sources = JsonSerializer.Serialize(action.Sources),
                    ProposedByAi = true,
                    CreatedAt = now,
                });
            }
        }
        else
        {
            // The other language of the same action items, in order.
            foreach (var (action, drafted) in existing.Zip(draft.Actions))
            {
                action.Title = Set(action.Title, drafted.Title, ReviewAction.TitleMaxLength);
                action.Description = Set(action.Description, drafted.Description, ReviewAction.DescriptionMaxLength);
            }
        }

        var languages = (review.DraftedLanguages ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Append(language).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        review.DraftedLanguages = string.Join(',', languages);
        review.AiCallId = draft.Call.CallId;
        review.DraftedAt = now;
        review.UpdatedAt = now;
        audit.Add(AuditCategory.Change, "reviews.drafted", "incident_review", review.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["number"] = review.Number, ["language"] = language, ["aiCallId"] = draft.Call.CallId, ["actions"] = draft.Actions.Count });
        return null;
    }
}
