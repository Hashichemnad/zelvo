using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using Zelvo.Data.Auditing;

namespace Zelvo.Tickets.Reports;

/// <summary>Task Q2: the ISO/IEC 20000-1 evidence report.</summary>
public sealed partial class ReportBuilder
{
    /// <summary>Sample records per kind.</summary>
    public const int EvidenceSamples = 10;

    /// <summary>The audit action of "Verify the audit log".</summary>
    public const string VerifiedAction = "audit.chain.verified";

    /// <summary>What it is about, so the last one is found through the audit log's index.</summary>
    public const string VerifiedEntity = "audit_log";

    private const int NoteLength = 300;
    private const string TicketTitle = "t.number, t.title, t.title";

    /// <summary>
    /// The evidence of the period. Row-level security keeps it to the clients the reader serves, and
    /// to the filter's client; records of types, groups and categories are never left out.
    /// </summary>
    public async Task<EvidenceReport> EvidenceAsync(ReportFilter filter, ReportScope scope, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(scope);
        var reads = scope.EvidenceReads ?? throw new ArgumentException("The scope is not one of an evidence report.", nameof(scope));
        var everything = ReportScope.Everything;
        var period = new ReportFilter(filter.From, filter.To, [], [], [], ReportInterval.Month, filter.Client);

        // Before the report's own connection stays open: it works in a transaction of its own.
        var audit = scope.VerifyAudit ? await VerifyAsync(now, cancellationToken).ConfigureAwait(false) : await LastVerificationAsync(cancellationToken).ConfigureAwait(false);
        var q = await QueryAsync(period, everything, cancellationToken).ConfigureAwait(false);
        var evidence = new Evidence(q, reads, cancellationToken);
        var today = q.Add(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, await TimeZoneAsync(cancellationToken).ConfigureAwait(false)).DateTime));
        var (response, resolution) = await SlaTotalsAsync(q, cancellationToken).ConfigureAwait(false);
        var targets = await ExperienceTargetsAsync(period, everything, cancellationToken).ConfigureAwait(false);
        var (ratings, happiness) = await HappinessTotalsAsync(q, period, everything, cancellationToken).ConfigureAwait(false);

        return new EvidenceReport(filter.From, filter.To,
        [
            await CatalogueAsync(evidence).ConfigureAwait(false),
            await ConfigurationAsync(evidence, today).ConfigureAwait(false),
            await ServiceLevelAsync(evidence, response, resolution, targets).ConfigureAwait(false),
            await CustomerVoiceAsync(evidence, ratings, happiness).ConfigureAwait(false),
            await IncidentsAsync(evidence).ConfigureAwait(false),
            await RequestsAsync(evidence).ConfigureAwait(false),
            await ProblemsAsync(evidence).ConfigureAwait(false),
            await ChangesAsync(evidence, now).ConfigureAwait(false),
            await EventsAsync(evidence).ConfigureAwait(false),
            await ReviewsAsync(evidence).ConfigureAwait(false),
            await ImprovementEvidenceAsync(evidence, today).ConfigureAwait(false),
            await KnowledgeAsync(evidence).ConfigureAwait(false),
            await AdministrationAsync(evidence).ConfigureAwait(false),
            await RolesAsync(evidence).ConfigureAwait(false),
            new EvidenceSection("audit", ["7.5.3", "9.2"], await evidence.FiguresAsync($"""
                SELECT count(*), count(*) FILTER (WHERE category = 'View'), count(*) FILTER (WHERE category = 'Security')
                FROM audit_events WHERE {In("occurred_at")}
                """, ("auditEntries", EvidenceUnit.Count), ("viewEntries", EvidenceUnit.Count), ("securityEntries", EvidenceUnit.Count)).ConfigureAwait(false), []),
        ], audit);
    }

    private async Task<EvidenceAudit> VerifyAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var tenant = await db.Tenants.AsNoTracking().OrderBy(t => t.Id).Select(t => t.Id).FirstAsync(cancellationToken).ConfigureAwait(false);
        var result = await db.VerifyWholeAuditChainAsync(tenant, cancellationToken).ConfigureAwait(false);
        return new EvidenceAudit(result.IsValid, result.EventsChecked, result.FirstInvalidSequence, result.HeadHash is null ? null : Convert.ToHexStringLower(result.HeadHash), now, null);
    }

    private async Task<EvidenceAudit?> LastVerificationAsync(CancellationToken cancellationToken)
    {
        // The verification is the whole organisation's, also when the report is of one client.
        var last = await db.ForWholeTenantAsync(() => db.AuditEvents.AsNoTracking().Where(e => e.EntityType == VerifiedEntity && e.Action == VerifiedAction)
            .OrderByDescending(e => e.Sequence).Select(e => new { e.OccurredAt, e.ActorId, e.ActorName, e.Metadata }).FirstOrDefaultAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(last?.Metadata))
        {
            return null;
        }

        using var json = JsonDocument.Parse(last.Metadata);
        if (!json.RootElement.TryGetProperty("details", out var details))
        {
            return null;
        }

        // Erased people are not named (GOV-5).
        var erased = Guid.TryParse(last.ActorId, out var actor)
            && await db.Users.AsNoTracking().AnyAsync(u => u.Id == actor && u.ErasedAt != null, cancellationToken).ConfigureAwait(false);
        return new EvidenceAudit(
            details.TryGetProperty("valid", out var valid) && valid.ValueKind == JsonValueKind.True,
            details.TryGetProperty("eventsChecked", out var count) && count.TryGetInt64(out var c) ? c : 0,
            details.TryGetProperty("firstInvalidSequence", out var first) && first.ValueKind == JsonValueKind.Number ? first.GetInt64() : null,
            null, last.OccurredAt, erased ? null : last.ActorName);
    }

    private static string In(string column) => $"{column} >= @from AND {column} < @to";

    // The service catalogue: what is offered and who approved each version.
    private static async Task<EvidenceSection> CatalogueAsync(Evidence e) => new("catalogue", ["4.3", "8.2.2", "8.2.4", "8.5.2"],
        await e.FiguresAsync($"""
            SELECT (SELECT count(*) FROM catalog_services WHERE state = 'Active'),
                   count(*), count(*) FILTER (WHERE v.reviewed_by_id IS NOT NULL AND v.reviewed_by_id IS DISTINCT FROM v.last_edited_by_id),
                   (SELECT count(*) FROM catalog_services WHERE {In("retired_at")})
            FROM catalog_service_versions v JOIN catalog_services s ON s.id = v.service_id WHERE {In("v.published_at")}
            """, ("activeServices", EvidenceUnit.Count), ("versionsPublished", EvidenceUnit.Count), ("approvedByAnother", EvidenceUnit.Count), ("servicesRetired", EvidenceUnit.Count)).ConfigureAwait(false),
        await e.SamplesAsync(["catalog.manage", "catalog.publish", "requests.read"], "service", "catalog/", $"""
            SELECT v.id, s.code, s.name_en, s.name_ar, s.state, v.published_at, s.id
            FROM catalog_service_versions v JOIN catalog_services s ON s.id = v.service_id WHERE {In("v.published_at")}
            """, """
            SELECT v.id, 'Approved', v.reviewed_by_id, v.published_at, v.review_comment FROM catalog_service_versions v WHERE v.reviewed_by_id IS NOT NULL
            """).ConfigureAwait(false));

    // Configuration items, assets, contracts and licences.
    private static async Task<EvidenceSection> ConfigurationAsync(Evidence e, string today) => new("configuration", ["8.2.5", "8.2.6", "8.3.4"],
        await e.FiguresAsync($"""
            SELECT (SELECT count(*) FROM configuration_items WHERE status <> 'Retired'),
                   (SELECT count(*) FROM configuration_items WHERE {In("created_at")}),
                   (SELECT count(*) FROM ci_review_items WHERE {In("decided_at")}),
                   (SELECT count(*) FROM assets WHERE state NOT IN ('Retired', 'Disposed')),
                   (SELECT count(*) FROM asset_contracts WHERE ends_on >= {today}),
                   (SELECT count(*) FROM asset_contracts WHERE ends_on >= {today} AND ends_on < {today} + 90),
                   (SELECT count(*) FROM software_licenses WHERE ends_on IS NULL OR ends_on >= {today})
            """, ("activeItems", EvidenceUnit.Count), ("itemsAdded", EvidenceUnit.Count), ("duplicatesDecided", EvidenceUnit.Count), ("assetsInUse", EvidenceUnit.Count),
            ("activeContracts", EvidenceUnit.Count), ("contractsEnding", EvidenceUnit.Count), ("softwareLicences", EvidenceUnit.Count)).ConfigureAwait(false),
        Evidence.Join(
            await e.SamplesAsync(["cmdb.read"], "configurationItem", "cmdb/", $"""
                SELECT i.id, i.number, i.name, i.name, i.status, i.updated_at, i.id FROM configuration_items i WHERE {In("i.updated_at")}
                """, """
                SELECT r.configuration_item_id, 'DuplicateDecided', r.decided_by_id, r.decided_at, NULL FROM ci_review_items r WHERE r.decided_at IS NOT NULL
                """).ConfigureAwait(false),
            await e.SamplesAsync(["assets.read"], "contract", "assets/contracts", $"""
                SELECT c.id, c.reference, c.name, c.name, CASE WHEN c.ends_on >= {today} THEN 'Active' ELSE 'Ended' END, c.updated_at, NULL::uuid FROM asset_contracts c
                """).ConfigureAwait(false)));

    // Targets, what was reached, and the tickets that missed theirs.
    private static async Task<EvidenceSection> ServiceLevelAsync(Evidence e, SlaFigures response, SlaFigures resolution, IReadOnlyList<XlaResult> targets) => new("serviceLevel", ["6.2", "8.3.3"],
        [
            new("responseMet", response.Percent, EvidenceUnit.Percent), new("resolutionMet", resolution.Percent, EvidenceUnit.Percent),
            new("targetsBreached", response.Breached + resolution.Breached, EvidenceUnit.Count),
            .. await e.FiguresAsync("SELECT count(*) FROM sla_policies WHERE active", ("activePolicies", EvidenceUnit.Count)).ConfigureAwait(false),
            new("xlaMet", targets.Count(t => t.Met == true), EvidenceUnit.Count), new("xlaMissed", targets.Count(t => t.Met == false), EvidenceUnit.Count),
        ],
        Evidence.Join(
            [.. targets.Select(t => new EvidenceSample("xla", null, t.Name, t.Met switch { true => "Met", false => "Missed", _ => "NoData" }, null, "reports/experience", []))],
            await e.SamplesAsync(["incidents.read"], "incident", "incidents/", $"""
                SELECT t.id, {TicketTitle}, 'Breached', max(s.breached_at), t.id FROM tickets t JOIN ticket_slas s ON s.ticket_id = t.id
                WHERE t.type = 'Incident' AND {In("s.breached_at")} GROUP BY t.id, t.number, t.title
                """).ConfigureAwait(false),
            await e.SamplesAsync(["requests.read"], "request", "requests/", $"""
                SELECT t.id, {TicketTitle}, 'Breached', max(s.breached_at), t.id FROM tickets t JOIN ticket_slas s ON s.ticket_id = t.id
                WHERE t.type = 'ServiceRequest' AND {In("s.breached_at")} GROUP BY t.id, t.number, t.title
                """).ConfigureAwait(false)));

    // Complaints, inquiries, suggestions, the happiness meter and surveys (GOV-2, GOV-3).
    private static async Task<EvidenceSection> CustomerVoiceAsync(Evidence e, int ratings, double? happiness) => new("customerVoice", ["8.3.2", "9.1"],
        [
            .. await e.FiguresAsync($"""
                SELECT count(*) FILTER (WHERE t.type = 'Complaint' AND {In("t.created_at")}),
                       count(*) FILTER (WHERE v.confirmation = 'Confirmed' AND {In("v.confirmation_at")}), count(*) FILTER (WHERE v.confirmation = 'Rejected' AND {In("v.confirmation_at")}),
                       count(*) FILTER (WHERE t.type = 'Inquiry' AND {In("t.created_at")}), count(*) FILTER (WHERE t.type = 'Suggestion' AND {In("t.created_at")})
                FROM customer_voice_records v JOIN tickets t ON t.id = v.ticket_id
                """, ("complaints", EvidenceUnit.Count), ("complaintsConfirmed", EvidenceUnit.Count), ("complaintsNotAccepted", EvidenceUnit.Count), ("inquiries", EvidenceUnit.Count),
                ("suggestions", EvidenceUnit.Count)).ConfigureAwait(false),
            new("ratings", ratings, EvidenceUnit.Count), new("happiness", happiness, EvidenceUnit.Percent),
            .. await e.FiguresAsync($"SELECT count(*) FROM survey_responses WHERE {In("submitted_at")}", ("surveyAnswers", EvidenceUnit.Count)).ConfigureAwait(false),
        ],
        await e.SamplesAsync(["voice.read"], "customerVoice", "customer-voice/", $"""
            SELECT t.id, {TicketTitle}, t.state, t.created_at, t.id FROM tickets t WHERE t.type IN ('Complaint', 'Suggestion') AND {In("t.created_at")}
            """, """
            SELECT v.ticket_id, CASE v.confirmation WHEN 'Confirmed' THEN 'ConfirmedByCustomer' ELSE 'NotAcceptedByCustomer' END, NULL::uuid, v.confirmation_at, NULL
            FROM customer_voice_records v WHERE v.confirmation IN ('Confirmed', 'Rejected')
            """).ConfigureAwait(false));

    // Incidents, with major incidents and what people were told during them.
    private static async Task<EvidenceSection> IncidentsAsync(Evidence e) => new("incidents", ["7.4", "8.6.1"],
        await e.FiguresAsync($"""
            SELECT count(*) FILTER (WHERE {In("t.created_at")}), count(*) FILTER (WHERE {In("t.resolved_at")}), count(*) FILTER (WHERE {In("i.major_declared_at")}),
                   (SELECT count(*) FROM major_incident_updates u WHERE {In("u.posted_at")}),
                   percentile_cont(0.5) WITHIN GROUP (ORDER BY extract(epoch FROM t.responded_at - t.created_at) / 60) FILTER (WHERE {In("t.created_at")} AND t.responded_at IS NOT NULL),
                   percentile_cont(0.5) WITHIN GROUP (ORDER BY extract(epoch FROM t.resolved_at - t.created_at) / 3600) FILTER (WHERE {In("t.resolved_at")})
            FROM tickets t JOIN incidents i ON i.ticket_id = t.id
            """, ("created", EvidenceUnit.Count), ("resolved", EvidenceUnit.Count), ("majorIncidents", EvidenceUnit.Count), ("majorUpdates", EvidenceUnit.Count),
            ("medianResponse", EvidenceUnit.Minutes), ("medianResolution", EvidenceUnit.Hours)).ConfigureAwait(false),
        // Major incidents first.
        await e.SamplesAsync(["incidents.read"], "incident", "incidents/", $"""
            SELECT t.id, {TicketTitle}, t.state, t.created_at, t.id, i.is_major FROM tickets t JOIN incidents i ON i.ticket_id = t.id
            WHERE {In("t.created_at")} OR {In("i.major_declared_at")}
            """, """
            SELECT i.ticket_id, 'DeclaredMajor', i.major_declared_by_id, i.major_declared_at, NULL FROM incidents i WHERE i.major_declared_at IS NOT NULL
            """, "is_major DESC, 6 DESC NULLS LAST").ConfigureAwait(false));

    private const string Decisions = """
        SELECT d.ticket_id, d.state, d.approver_id, d.decided_at, d.comment FROM approval_decisions d WHERE d.state IN ('Approved', 'Rejected')
        """;

    // Service requests with their approvals and tasks.
    private static async Task<EvidenceSection> RequestsAsync(Evidence e) => new("requests", ["8.4.2", "8.6.2"],
        await e.FiguresAsync($"""
            SELECT count(*) FILTER (WHERE {In("t.created_at")}), count(*) FILTER (WHERE {In("t.resolved_at")}),
                   (SELECT count(*) FROM approval_decisions d JOIN tickets a ON a.id = d.ticket_id AND a.type = 'ServiceRequest' WHERE d.state = 'Approved' AND {In("d.decided_at")}),
                   (SELECT count(*) FROM approval_decisions d JOIN tickets a ON a.id = d.ticket_id AND a.type = 'ServiceRequest' WHERE d.state = 'Rejected' AND {In("d.decided_at")}),
                   (SELECT count(*) FROM request_tasks k JOIN tickets a ON a.id = k.ticket_id AND a.type = 'ServiceRequest' WHERE k.state = 'Done' AND {In("k.completed_at")})
            FROM tickets t WHERE t.type = 'ServiceRequest'
            """, ("created", EvidenceUnit.Count), ("completed", EvidenceUnit.Count), ("approvalsGiven", EvidenceUnit.Count), ("approvalsRefused", EvidenceUnit.Count),
            ("tasksDone", EvidenceUnit.Count)).ConfigureAwait(false),
        // Requests somebody decided on first.
        await e.SamplesAsync(["requests.read"], "request", "requests/", $"""
            SELECT t.id, {TicketTitle}, t.state, t.created_at, t.id,
                   EXISTS (SELECT 1 FROM approval_decisions d WHERE d.ticket_id = t.id AND d.decided_at IS NOT NULL) AS decided
            FROM tickets t WHERE t.type = 'ServiceRequest' AND {In("t.created_at")}
            """, Decisions, "decided DESC, 6 DESC NULLS LAST").ConfigureAwait(false));

    // Problems and known errors.
    private static async Task<EvidenceSection> ProblemsAsync(Evidence e) => new("problems", ["8.6.3", "10.1"],
        await e.FiguresAsync($"""
            SELECT count(*) FILTER (WHERE {In("t.created_at")}), count(*) FILTER (WHERE {In("t.resolved_at")}),
                   count(*) FILTER (WHERE {In("t.resolved_at")} AND length(btrim(p.root_cause)) > 0),
                   (SELECT count(*) FROM known_errors WHERE {In("created_at")}), (SELECT count(*) FROM known_errors WHERE status = 'Active')
            FROM tickets t JOIN problems p ON p.ticket_id = t.id
            """, ("created", EvidenceUnit.Count), ("resolved", EvidenceUnit.Count), ("rootCauses", EvidenceUnit.Count), ("knownErrorsRecorded", EvidenceUnit.Count),
            ("knownErrorsActive", EvidenceUnit.Count)).ConfigureAwait(false),
        Evidence.Join(
            await e.SamplesAsync(["problems.read"], "problem", "problems/", $"""
                SELECT t.id, {TicketTitle}, t.state, t.updated_at, t.id FROM tickets t WHERE t.type = 'Problem' AND ({In("t.created_at")} OR {In("t.resolved_at")})
                """).ConfigureAwait(false),
            await e.SamplesAsync(["problems.read"], "knownError", "problems/", $"""
                SELECT k.id, k.number, k.title_en, k.title_ar, k.status, k.created_at, k.problem_id FROM known_errors k WHERE {In("k.created_at")}
                """).ConfigureAwait(false)));

    // Changes: who authorised them, what the board decided and the review afterwards.
    private static async Task<EvidenceSection> ChangesAsync(Evidence e, DateTimeOffset now)
    {
        // Meetings about the changes in view, so a client's evidence counts only its own.
        const string held = "m.state = 'Held' AND EXISTS (SELECT 1 FROM cab_agenda_items a JOIN tickets t ON t.id = a.change_id WHERE a.meeting_id = m.id)";
        return new("changes", ["8.5.1", "8.5.3"],
            await e.FiguresAsync($"""
                SELECT count(*) FILTER (WHERE {In("t.created_at")}), count(*) FILTER (WHERE {In("c.approved_at")}), count(*) FILTER (WHERE {In("c.reviewed_at")}),
                       count(*) FILTER (WHERE {In("c.reviewed_at")} AND c.outcome IN ('Successful', 'SuccessfulWithProblems')),
                       count(*) FILTER (WHERE {In("c.reviewed_at")} AND c.outcome IN ('Failed', 'BackedOut')),
                       count(*) FILTER (WHERE {In("t.created_at")} AND c.kind = 'Emergency'),
                       (SELECT count(*) FROM cab_meetings m WHERE {In("m.starts_at")} AND {held})
                FROM tickets t JOIN changes c ON c.ticket_id = t.id
                """, ("created", EvidenceUnit.Count), ("changesApproved", EvidenceUnit.Count), ("changesReviewed", EvidenceUnit.Count), ("changesSuccessful", EvidenceUnit.Count),
                ("changesFailed", EvidenceUnit.Count), ("changesEmergency", EvidenceUnit.Count), ("boardMeetings", EvidenceUnit.Count)).ConfigureAwait(false),
            Evidence.Join(
                await e.SamplesAsync(["changes.read"], "change", "changes/", $"""
                    SELECT t.id, {TicketTitle}, COALESCE(c.outcome, c.closure, t.state), COALESCE(c.reviewed_at, c.approved_at, t.created_at), t.id
                    FROM tickets t JOIN changes c ON c.ticket_id = t.id WHERE {In("c.reviewed_at")} OR {In("c.approved_at")} OR {In("t.created_at")}
                    """, $"""
                    {Decisions}
                    UNION ALL SELECT a.change_id, 'Board' || a.decision, a.decided_by_id, a.decided_at, COALESCE(a.comment, a.minutes) FROM cab_agenda_items a WHERE a.decision IS NOT NULL
                    UNION ALL SELECT c.ticket_id, 'Reviewed', c.reviewed_by_id, c.reviewed_at, c.review_notes FROM changes c WHERE c.reviewed_at IS NOT NULL
                    """).ConfigureAwait(false),
                await e.SamplesAsync(["changes.read"], "boardMeeting", "changes/board/", $"""
                    SELECT m.id, NULL, m.title_en, m.title_ar, m.state, m.starts_at, m.id FROM cab_meetings m WHERE {In("m.starts_at")} AND m.starts_at < {e.Add(now)} AND {held}
                    """, """
                    SELECT m.id, 'Chaired', m.chair_id, m.starts_at, m.minutes FROM cab_meetings m
                    """).ConfigureAwait(false)));
    }

    // Alerts and what became of them.
    private static async Task<EvidenceSection> EventsAsync(Evidence e) => new("events", ["8.7.1", "9.1"],
        await e.FiguresAsync($"""
            SELECT count(*) FILTER (WHERE {In("g.opened_at")}), count(*) FILTER (WHERE {In("g.cleared_at")}), count(*) FILTER (WHERE {In("g.acknowledged_at")}),
                   count(DISTINCT g.ticket_id) FILTER (WHERE {In("g.opened_at")})
            FROM alert_groups g
            """, ("alertGroups", EvidenceUnit.Count), ("alertsCleared", EvidenceUnit.Count), ("alertsAcknowledged", EvidenceUnit.Count), ("alertIncidents", EvidenceUnit.Count)).ConfigureAwait(false),
        await e.SamplesAsync(["events.read"], "alertGroup", "events", $"""
            SELECT g.id, NULL, g.title, g.title, g.state, g.opened_at, NULL::uuid FROM alert_groups g WHERE {In("g.opened_at")}
            """, """
            SELECT g.id, 'Acknowledged', g.acknowledged_by_id, g.acknowledged_at, g.acknowledge_note FROM alert_groups g WHERE g.acknowledged_at IS NOT NULL
            """).ConfigureAwait(false));

    // Post-incident reviews and their actions.
    private static async Task<EvidenceSection> ReviewsAsync(Evidence e) => new("reviews", ["8.6.1", "10.1"],
        await e.FiguresAsync($"""
            SELECT count(*) FILTER (WHERE {In("r.created_at")}), count(*) FILTER (WHERE {In("r.approved_at")}),
                   (SELECT count(*) FROM review_actions a WHERE a.state = 'Raised' AND {In("a.decided_at")}),
                   (SELECT count(*) FROM request_tasks k WHERE k.review_id IS NOT NULL AND k.state = 'Done' AND {In("k.completed_at")})
            FROM incident_reviews r
            """, ("reviewsStarted", EvidenceUnit.Count), ("reviewsApproved", EvidenceUnit.Count), ("actionsRaised", EvidenceUnit.Count), ("tasksDone", EvidenceUnit.Count)).ConfigureAwait(false),
        await e.SamplesAsync(["reviews.read"], "review", "reviews/", $"""
            SELECT r.id, r.number, r.title_en, r.title_ar, r.status, COALESCE(r.approved_at, r.created_at), r.id FROM incident_reviews r WHERE {In("r.created_at")} OR {In("r.approved_at")}
            """, """
            SELECT r.id, 'Approved', r.approved_by_id, r.approved_at, NULL FROM incident_reviews r WHERE r.approved_at IS NOT NULL
            """).ConfigureAwait(false));

    // The continual improvement register.
    private static async Task<EvidenceSection> ImprovementEvidenceAsync(Evidence e, string today) => new("improvement", ["6.1", "10.2"],
        await e.FiguresAsync($"""
            SELECT count(*) FILTER (WHERE {In("i.created_at")}), count(*) FILTER (WHERE {In("i.completed_at")}), count(*) FILTER (WHERE i.status IN ('Proposed', 'Approved', 'InProgress')),
                   count(*) FILTER (WHERE i.status IN ('Proposed', 'Approved', 'InProgress') AND i.target_date < {today})
            FROM improvement_items i
            """, ("improvementsAdded", EvidenceUnit.Count), ("improvementsDone", EvidenceUnit.Count), ("improvementsOpen", EvidenceUnit.Count), ("improvementsOverdue", EvidenceUnit.Count)).ConfigureAwait(false),
        await e.SamplesAsync(["improvement.read"], "improvement", "improvement/", $"""
            SELECT i.id, i.number, i.title_en, i.title_ar, i.status, COALESCE(i.completed_at, i.updated_at), i.id FROM improvement_items i
            WHERE {In("i.created_at")} OR {In("i.updated_at")} OR {In("i.completed_at")}
            """).ConfigureAwait(false));

    // Documented information and knowledge: published articles and who approved them.
    private static async Task<EvidenceSection> KnowledgeAsync(Evidence e) => new("knowledge", ["7.5", "7.6"],
        await e.FiguresAsync($"""
            SELECT (SELECT count(*) FROM kb_articles WHERE state = 'Published'), count(*),
                   count(*) FILTER (WHERE v.reviewed_by_id IS NOT NULL AND v.reviewed_by_id IS DISTINCT FROM v.last_edited_by_id),
                   (SELECT count(*) FROM kb_articles WHERE {In("retired_at")})
            FROM kb_article_versions v JOIN kb_articles a ON a.id = v.article_id WHERE {In("v.published_at")}
            """, ("articlesPublished", EvidenceUnit.Count), ("versionsPublished", EvidenceUnit.Count), ("approvedByAnother", EvidenceUnit.Count), ("articlesRetired", EvidenceUnit.Count)).ConfigureAwait(false),
        await e.SamplesAsync(["knowledge.read"], "article", "knowledge/", $"""
            SELECT v.id, a.number, v.title_en, v.title_ar, a.state, v.published_at, a.id FROM kb_article_versions v JOIN kb_articles a ON a.id = v.article_id WHERE {In("v.published_at")}
            """, """
            SELECT v.id, 'Approved', v.reviewed_by_id, v.reviewed_at, v.review_comment FROM kb_article_versions v WHERE v.reviewed_by_id IS NOT NULL
            """).ConfigureAwait(false));

    // Changes to the service management system's own settings by people and integrations, from the
    // audit log: administrative actions, and changes of what an administrator sets up.
    private const string SettingsChanged = """
        a.occurred_at >= @from AND a.occurred_at < @to AND a.actor_type <> 'System' AND (a.category = 'Admin' OR (a.category IN ('Create', 'Change', 'Delete') AND a.entity_type IN (
          'tenant_setting', 'identity_settings', 'role', 'role_grant', 'role_field_rule', 'user_role', 'category', 'assignment_rule', 'business_calendar', 'sla_policy', 'sla_policy_target',
          'workflow_rule', 'event_rule', 'form_version', 'record_type', 'notification_template', 'mailbox', 'api_client', 'ai_feature_setting', 'tenant_branding', 'experience_target')))
        """;

    private static async Task<EvidenceSection> AdministrationAsync(Evidence e)
    {
        var figures = await e.FiguresAsync($"SELECT count(*), count(DISTINCT a.actor_id) FROM audit_events a WHERE {SettingsChanged}",
            ("adminActions", EvidenceUnit.Count), ("adminPeople", EvidenceUnit.Count)).ConfigureAwait(false);
        if (!e.Reads("audit.read"))
        {
            return new("administration", ["8.1"], figures, null);
        }

        var samples = await e.Query.RowsAsync($"""
            SELECT a.sequence, a.action, a.occurred_at, CASE WHEN u.erased_at IS NULL THEN a.actor_name END
            FROM audit_events a LEFT JOIN users u ON u.id::text = a.actor_id
            WHERE {SettingsChanged} ORDER BY a.sequence DESC LIMIT {EvidenceSamples}
            """, r =>
            {
                var at = r.GetFieldValue<DateTimeOffset>(2);
                return new EvidenceSample("auditEntry", r.GetInt64(0).ToString(System.Globalization.CultureInfo.InvariantCulture), new ReportName(r.GetString(1), r.GetString(1)), null, at, null,
                    [new EvidenceApproval("Changed", Text(r, 3), at, null)]);
            }, e.Cancellation).ConfigureAwait(false);
        return new("administration", ["8.1"], figures, samples);
    }

    // Roles and how many active people hold them.
    private static async Task<EvidenceSection> RolesAsync(Evidence e)
    {
        const string holders = "(SELECT count(*) FROM user_roles ur JOIN users u ON u.id = ur.user_id WHERE ur.role_id = r.id AND u.status = 'Active')";
        var figures = await e.FiguresAsync("""
            SELECT (SELECT count(*) FROM roles), (SELECT count(*) FROM roles WHERE requires_mfa),
                   (SELECT count(DISTINCT ur.user_id) FROM user_roles ur JOIN roles r ON r.id = ur.role_id JOIN users u ON u.id = ur.user_id WHERE u.status = 'Active' AND r.requires_mfa)
            """, ("roles", EvidenceUnit.Count), ("rolesWithMfa", EvidenceUnit.Count), ("peopleWithMfa", EvidenceUnit.Count)).ConfigureAwait(false);
        if (!e.Reads("directory.read"))
        {
            return new("roles", ["5.3", "7.2"], figures, null);
        }

        var samples = await e.Query.RowsAsync($"SELECT r.key, r.name_en, r.name_ar, {holders} FROM roles r ORDER BY r.is_system DESC, r.key LIMIT 50",
            r => new EvidenceSample("role", r.GetString(0), new ReportName(Text(r, 1), Text(r, 2)), null, null, "settings/roles/" + r.GetString(0), [], I(r, 3)), e.Cancellation).ConfigureAwait(false);
        return new("roles", ["5.3", "7.2"], figures, samples);
    }

    private static string? Text(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>The report's queries and what its reader may read.</summary>
    private sealed class Evidence(Query query, IReadOnlySet<string> reads, CancellationToken cancellationToken)
    {
        public Query Query => query;

        public CancellationToken Cancellation => cancellationToken;

        public bool Reads(string permission) => reads.Contains(permission);

        public string Add(object value) => query.Add(value);

        /// <summary>The one row of <paramref name="sql"/> as figures, in the order of <paramref name="keys"/>.</summary>
        public async Task<IReadOnlyList<EvidenceFigure>> FiguresAsync(string sql, params (string Key, EvidenceUnit Unit)[] keys)
        {
            var rows = await query.RowsAsync(sql, r => keys.Select((k, i) => new EvidenceFigure(k.Key, r.IsDBNull(i) ? null : Math.Round(D(r, i), 1), k.Unit)).ToList(), cancellationToken)
                .ConfigureAwait(false);
            return rows.Single();
        }

        /// <summary>
        /// The latest records of <paramref name="sql"/> (id, number, English and Arabic title, state,
        /// moment, id of its page), newest first, with the decisions of
        /// <paramref name="decisions"/> (record id, action, person, moment, note). Null when the
        /// reader holds none of <paramref name="permissions"/>.
        /// </summary>
        public async Task<IReadOnlyList<EvidenceSample>?> SamplesAsync(string[] permissions, string kind, string path, string sql, string? decisions = null, string order = "6 DESC NULLS LAST")
        {
            if (!permissions.Any(reads.Contains))
            {
                return null;
            }

            var rows = await query.RowsAsync($"SELECT * FROM ({sql}) x ORDER BY {order}, 1 LIMIT {EvidenceSamples}", r => (
                Id: r.GetGuid(0),
                Sample: new EvidenceSample(kind, Text(r, 1), new ReportName(Text(r, 2), Text(r, 3)), Text(r, 4), r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5),
                    r.IsDBNull(6) ? path : path + r.GetGuid(6).ToString("D"), [])), cancellationToken).ConfigureAwait(false);
            if (decisions is null || rows.Count == 0)
            {
                return [.. rows.Select(r => r.Sample)];
            }

            var ids = query.Add(rows.Select(r => r.Id).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid);
            var made = (await query.RowsAsync($"""
                SELECT d.record_id, d.action, COALESCE(u.display_name, u.email), d.at, left(d.note, {NoteLength})
                FROM ({decisions}) AS d(record_id, action, person_id, at, note) LEFT JOIN users u ON u.id = d.person_id
                WHERE d.record_id = ANY({ids}) ORDER BY d.at NULLS LAST, d.action
                """, r => (Id: r.GetGuid(0), Approval: new EvidenceApproval(r.GetString(1), Text(r, 2), r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3), Text(r, 4))), cancellationToken)
                .ConfigureAwait(false)).ToLookup(d => d.Id, d => d.Approval);
            return [.. rows.Select(r => r.Sample with { Approvals = [.. made[r.Id]] })];
        }

        /// <summary>The samples the reader may see; null when they may see none of the kinds.</summary>
        public static IReadOnlyList<EvidenceSample>? Join(params IReadOnlyList<EvidenceSample>?[] parts) =>
            parts.All(p => p is null) ? null : [.. parts.SelectMany(p => p ?? [])];
    }
}
