using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Data;
using Zelvo.Data.Forms;
using Zelvo.Data.Improvement;
using Zelvo.Data.Localization;
using Zelvo.Data.Tickets;
using Zelvo.Tickets.Forms;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task P3: experience surveys in each sample organisation. A published survey form (a 0–10 score,
/// a 1–5 effort and a comment) used by a named resolution survey of half the resolved tickets that
/// raises a complaint at a score of 4 or less; six months of answers about the sample requester's
/// resolved tickets (the score improving over the months); and two experience targets: a survey
/// score of at least 8 and happiness of at least 75 %. Fictional.
/// </summary>
internal sealed class DemoSurveysSeeder : IDemoSeeder
{
    public string Key => "p3-surveys";

    // After F2's six months of history and P2.
    public int Order => 330;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        var g = context.Organisation.Kind == DemoOrganisationKind.Government;
        var adminEmail = context.Organisation.User("admin") is { } a ? context.Organisation.UsernameOf(a) : null;
        var admin = adminEmail is null ? null : await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == adminEmail, cancellationToken).ConfigureAwait(false);
        var tickets = await db.Tickets.AsNoTracking()
            .Where(t => t.ResolvedAt != null && (t.Type == TicketType.Incident || t.Type == TicketType.ServiceRequest) && t.RequesterId != Guid.Empty)
            .OrderBy(t => t.ResolvedAt).Select(t => new { t.Id, t.Type, t.GroupId, t.RequesterId, ResolvedAt = t.ResolvedAt!.Value })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (admin is null || tickets.Count == 0)
        {
            return;
        }

        static LocalizedText T(string en, string ar) => new(en, ar);
        static FormElement Field(string key, FieldType type, LocalizedText label, bool required = false) =>
            new() { Type = FormElementType.Field, Field = new FormField { Key = key, Type = type, Label = label, Required = required } };
        var schema = FormJson.Write(new FormSchema
        {
            Elements =
            [
                Field("score", FieldType.Score, T("How likely are you to recommend our service to others?", "ما مدى احتمال أن توصوا بخدمتنا للآخرين؟"), required: true),
                Field("effort", FieldType.Effort, T("How easy was it to get your request handled?", "ما مدى سهولة إنجاز طلبكم؟")),
                Field("comment", FieldType.Text, T("Is there anything we could do better?", "هل هناك ما يمكننا تحسينه؟")),
            ],
        });
        var form = new Form
        {
            Key = "resolution-survey", Kind = FormKind.Survey, Name = T("Resolution survey", "استبيان ما بعد الحل"),
            Description = T("Asked after a ticket is resolved.", "يُطرح بعد حل التذكرة."), DraftSchema = schema, HasUnpublishedChanges = false, CreatedById = admin.Id,
        };
        var version = new FormVersion { FormId = form.Id, Number = 1, Schema = schema };
        db.Forms.Add(form);
        db.FormVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        form.PublishedVersionId = version.Id;
        form.State = FormState.Published;

        var now = DateTimeOffset.UtcNow;
        var survey = new Survey
        {
            Name = T("How did we do?", "كيف كانت خدمتنا؟"),
            Intro = T("Two short questions about the ticket we just resolved for you.", "سؤالان قصيران عن التذكرة التي أنجزناها لكم مؤخرًا."),
            FormId = form.Id, Trigger = SurveyTrigger.AfterResolution, Active = true, SamplePercent = 50, ScoreField = "score", EffortField = "effort",
            FollowUpBelow = 4, ExpiryDays = 14, CheckedUntil = now, CreatedById = admin.Id, CreatedAt = now.AddDays(-185), UpdatedAt = now.AddDays(-185),
        };
        db.Surveys.Add(survey);

        // Six months of answers to the resolved sample tickets (one in two), better month by month.
        var comments = g
            ? new[] { "كان الموظف متعاونًا جدًا.", "استغرق الأمر وقتًا أطول من المتوقع.", "خدمة ممتازة وسريعة.", null }
            : new[] { "The agent was very helpful.", "It took longer than I expected.", "Quick and excellent service.", null };
        var chosen = tickets.Where(t => t.ResolvedAt > now.AddDays(-182) && t.ResolvedAt < now.AddDays(-1)).Where((_, i) => i % 2 == 0).Take(120).ToList();
        for (var i = 0; i < chosen.Count; i++)
        {
            var ticket = chosen[i];
            var age = (now - ticket.ResolvedAt).TotalDays;
            var score = Math.Clamp((int)Math.Round(9.5 - (age / 40) + ((i % 5) - 2) * 0.8), 2, 10);
            var effort = Math.Clamp(6 - (score / 2), 1, 5);
            var invitation = new SurveyInvitation
            {
                SurveyId = survey.Id, UserId = ticket.RequesterId, TicketId = ticket.Id, Occurrence = ticket.Id.ToString(),
                SentAt = ticket.ResolvedAt.AddMinutes(10), ExpiresAt = ticket.ResolvedAt.AddDays(14), AnsweredAt = ticket.ResolvedAt.AddHours(3),
            };
            db.SurveyInvitations.Add(invitation);
            var answers = new JsonObject { ["score"] = score, ["effort"] = effort };
            if (comments[i % comments.Length] is { } comment)
            {
                answers["comment"] = comment;
            }

            db.SurveyResponses.Add(new SurveyResponse
            {
                SurveyId = survey.Id, FormVersionId = version.Id, InvitationId = invitation.Id, UserId = ticket.RequesterId, TicketId = ticket.Id,
                RecordType = ticket.Type, GroupId = ticket.GroupId, Answers = answers.ToJsonString(), Score = score, Effort = effort,
                SubmittedAt = ticket.ResolvedAt.AddHours(3),
            });
        }

        // Task M4: the sample requester has one invitation still to answer, about their latest resolved ticket.
        var requesterEmail = context.Organisation.User("requester") is { } r ? context.Organisation.UsernameOf(r) : null;
        var requesterId = requesterEmail is null ? null
            : await db.Users.AsNoTracking().Where(u => u.Email == requesterEmail).Select(u => (Guid?)u.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var answered = chosen.Select(c => c.Id).ToHashSet();
        if (tickets.LastOrDefault(t => t.RequesterId == requesterId && !answered.Contains(t.Id)) is { } open)
        {
            db.SurveyInvitations.Add(new SurveyInvitation
            {
                SurveyId = survey.Id, UserId = open.RequesterId, TicketId = open.Id, Occurrence = open.Id.ToString(),
                SentAt = now.AddHours(-1), ExpiresAt = now.AddDays(13),
            });
        }

        db.ExperienceTargets.Add(new ExperienceTarget
        {
            Name = T("Survey score of 8 or more", "درجة استبيان 8 فأكثر"), Metric = ExperienceMetric.SurveyScore, SurveyId = survey.Id, Target = 8m,
            Period = ExperiencePeriod.Month, CreatedAt = now.AddDays(-180), UpdatedAt = now.AddDays(-180),
        });
        db.ExperienceTargets.Add(new ExperienceTarget
        {
            Name = T("Happiness of 75 % or more", "سعادة 75 % فأكثر"), Metric = ExperienceMetric.Happiness, Target = 75m,
            Period = ExperiencePeriod.Month, CreatedAt = now.AddDays(-180).AddMinutes(1), UpdatedAt = now.AddDays(-180),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
