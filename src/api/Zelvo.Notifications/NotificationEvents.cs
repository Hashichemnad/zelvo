namespace Zelvo.Notifications;

/// <summary>Who a notification event is for; decides which people see it under Account → Notifications.</summary>
public enum NotificationAudience
{
    /// <summary>The person a ticket is for (portal users and staff alike).</summary>
    Requester,

    /// <summary>Agents and team leads working on tickets.</summary>
    Staff,

    /// <summary>People who publish knowledge articles.</summary>
    Publisher,

    /// <summary>People asked to approve requests (task C3); anyone can be an approver.</summary>
    Approver,
}

/// <summary>One kind of notification.</summary>
/// <param name="Type">Stable key, for example <c>incident.assigned</c>.</param>
/// <param name="Audience">Who it is for.</param>
/// <param name="EmailOptional">
/// Whether a person may turn its email off (product owner decision 2026-11-24: SLA alerts cannot be turned off).
/// </param>
/// <param name="Placeholders">Placeholders its templates may use, besides <see cref="NotificationEvents.Common"/>.</param>
public sealed record NotificationEventDefinition(string Type, NotificationAudience Audience, bool EmailOptional, IReadOnlyList<string> Placeholders)
{
    /// <summary>Every placeholder its templates may use.</summary>
    public IReadOnlyList<string> AllPlaceholders { get; } = [.. NotificationEvents.Common, .. Placeholders];
}

/// <summary>
/// The notifications of task B5 (product owner decision 2026-11-24): updates to requesters about
/// their own incidents, assignment to staff, SLA alerts and the knowledge review queue. Each can be
/// switched off by administrators; their wording is a template they can change. The no-code rule
/// builder (task C3) adds more later.
/// </summary>
public static class NotificationEvents
{
    /// <summary>A requester's incident was logged.</summary>
    public const string IncidentReceived = "incident.received";

    /// <summary>An incident was put on hold waiting for its requester.</summary>
    public const string IncidentAwaitingRequester = "incident.awaiting-requester";

    /// <summary>An incident was resolved; the requester can reopen it until it closes.</summary>
    public const string IncidentResolved = "incident.resolved";

    /// <summary>An incident was closed.</summary>
    public const string IncidentClosed = "incident.closed";

    /// <summary>A major-incident update meant for requesters was posted.</summary>
    public const string IncidentMajorUpdate = "incident.major-update";

    /// <summary>An incident was assigned to someone (not by themselves).</summary>
    public const string IncidentAssigned = "incident.assigned";

    /// <summary>An incident arrived in a group's queue without an assignee.</summary>
    public const string IncidentQueued = "incident.queued";

    /// <summary>A staff member posted a public reply on a requester's incident (task B4).</summary>
    public const string IncidentReplied = "incident.replied";

    /// <summary>Someone was @mentioned in a comment on an incident (task B4).</summary>
    public const string IncidentMentioned = "incident.mentioned";

    /// <summary>
    /// The AI found the requester of an incident frustrated (task E5; product owner decision
    /// 2026-11-24): the group's team leads hear about it, or the assignee when the group has none.
    /// </summary>
    public const string IncidentRequesterFrustrated = "incident.requester-frustrated";

    /// <summary>A ticket reached an escalation threshold of an SLA target (task B3).</summary>
    public const string SlaThreshold = "sla.threshold";

    /// <summary>A ticket passed an SLA target.</summary>
    public const string SlaBreached = "sla.breached";

    /// <summary>A knowledge article version waits for review (four-eyes rule, task D1).</summary>
    public const string KnowledgeReviewRequested = "knowledge.review-requested";

    /// <summary>A requester's complaint, inquiry or suggestion was received (task C6).</summary>
    public const string VoiceReceived = "voice.received";

    /// <summary>Staff replied publicly on a complaint, inquiry or suggestion.</summary>
    public const string VoiceReplied = "voice.replied";

    /// <summary>A complaint was resolved; the requester confirms or rejects the resolution.</summary>
    public const string ComplaintResolved = "complaint.resolved";

    /// <summary>An inquiry was answered (resolved).</summary>
    public const string InquiryAnswered = "inquiry.answered";

    /// <summary>A suggestion's review changed, with feedback to the submitter.</summary>
    public const string SuggestionReviewed = "suggestion.reviewed";

    /// <summary>A complaint, inquiry or suggestion was assigned to someone (not by themselves).</summary>
    public const string VoiceAssigned = "voice.assigned";

    /// <summary>A complaint, inquiry or suggestion arrived in a group's queue without an assignee.</summary>
    public const string VoiceQueued = "voice.queued";
    /// <summary>A problem was assigned to someone (not by themselves; task H1).</summary>
    public const string ProblemAssigned = "problem.assigned";

    /// <summary>A problem arrived in a group's queue without an assignee (task H1).</summary>
    public const string ProblemQueued = "problem.queued";

    /// <summary>A known error with a workaround was recorded for a problem; the assignees of its open incidents hear about it (task H1).</summary>
    public const string ProblemKnownError = "problem.known-error";

    /// <summary>A problem was resolved; the assignees of its incidents and the person who raised it hear about it (task H1).</summary>
    public const string ProblemResolved = "problem.resolved";

    /// <summary>A change was assigned to someone (not by themselves; task H3).</summary>
    public const string ChangeAssigned = "change.assigned";

    /// <summary>A change arrived in a group's queue without an assignee (task H3).</summary>
    public const string ChangeQueued = "change.queued";

    /// <summary>A change's approval path asks an approver for their decision (task H3).</summary>
    public const string ChangeApprovalRequested = "change.approval-requested";

    /// <summary>A change was approved (or a standard change scheduled); its requester and assignee hear about it (task H3).</summary>
    public const string ChangeApproved = "change.approved";

    /// <summary>A change was rejected by its approval path; its requester and assignee hear about it (task H3).</summary>
    public const string ChangeRejected = "change.rejected";

    /// <summary>A change was implemented and its post-implementation review is due; its requester and the group's team leads hear about it (task H3).</summary>
    public const string ChangeImplemented = "change.implemented";

    /// <summary>A member is invited to a change advisory board meeting, or the meeting changed; the email carries a calendar file (task H4).</summary>
    public const string CabInvited = "cab.invited";

    /// <summary>A board meeting was called off, or the member was taken off it; the email carries the calendar cancellation (task H4).</summary>
    public const string CabCancelled = "cab.cancelled";

    /// <summary>A requester's custom record was received (task K2).</summary>
    public const string RecordReceived = "record.received";

    /// <summary>Staff replied publicly on a requester's custom record (task K2).</summary>
    public const string RecordReplied = "record.replied";

    /// <summary>A requester's custom record was resolved (task K2).</summary>
    public const string RecordResolved = "record.resolved";

    /// <summary>A custom record was assigned to someone (not by themselves; task K2).</summary>
    public const string RecordAssigned = "record.assigned";

    /// <summary>A custom record arrived in a group's queue without an assignee (task K2).</summary>
    public const string RecordQueued = "record.queued";

    /// <summary>An approver is asked to decide on a request (task C3); the email has Approve and Reject buttons.</summary>
    public const string ApprovalRequested = "approval.requested";

    /// <summary>A request was approved and goes to the service desk (task C3).</summary>
    public const string RequestApproved = "request.approved";

    /// <summary>A request was rejected before assignment and closed, with the reason (task C3).</summary>
    public const string RequestRejected = "request.rejected";

    /// <summary>The sign-off of a fulfilled request was rejected; the work goes back to the assignee (task C3).</summary>
    public const string RequestSignOffRejected = "request.signoff-rejected";

    /// <summary>A requester's service request was received (task C4).</summary>
    public const string RequestReceived = "request.received";

    /// <summary>A service request was put on hold waiting for its requester.</summary>
    public const string RequestAwaitingRequester = "request.awaiting-requester";

    /// <summary>A service request was completed (resolved).</summary>
    public const string RequestResolved = "request.resolved";

    /// <summary>A service request was closed.</summary>
    public const string RequestClosed = "request.closed";

    /// <summary>A service request was assigned to someone (not by themselves).</summary>
    public const string RequestAssigned = "request.assigned";

    /// <summary>A service request arrived in a group's queue without an assignee.</summary>
    public const string RequestQueued = "request.queued";

    /// <summary>A fulfilment task was given to someone (task C4).</summary>
    public const string TaskAssigned = "task.assigned";

    /// <summary>A fulfilment task opened in a group's queue without an assignee.</summary>
    public const string TaskQueued = "task.queued";

    /// <summary>A proactive service is offered to someone, to confirm with the form filled in (task C5).</summary>
    public const string ProactiveOffered = "proactive.offered";

    /// <summary>A request waits for its fee to be paid (task E8).</summary>
    public const string PaymentRequested = "payment.requested";

    /// <summary>A fee was paid: the e-receipt (task E8).</summary>
    public const string PaymentReceived = "payment.received";

    /// <summary>A payment was refunded (task E8).</summary>
    public const string PaymentRefunded = "payment.refunded";

    /// <summary>A request was closed because its fee was not paid in time (task E8).</summary>
    public const string PaymentExpired = "payment.expired";

    /// <summary>A data subject request was received (task F5); to the person it is about.</summary>
    public const string PrivacyRequestReceived = "privacy.request.received";

    /// <summary>A data subject request was completed (task F5).</summary>
    public const string PrivacyRequestCompleted = "privacy.request.completed";

    /// <summary>A data subject request was refused, with the reason (task F5).</summary>
    public const string PrivacyRequestRejected = "privacy.request.rejected";

    /// <summary>
    /// Task K4 (module 21; product owner decision 2026-11-26): an administrator turned agent
    /// wellbeing on; to every agent, in the app and by email (which cannot be turned off).
    /// </summary>
    public const string WellbeingEnabled = "wellbeing.enabled";

    /// <summary>A new data subject request waits; to holders of <c>privacy.requests</c> (task F5).</summary>
    public const string PrivacyRequestNew = "privacy.request.new";

    /// <summary>
    /// The malware definitions ClamAV has loaded are older than the warning period (task M1); to the
    /// operator tenant's holders of <c>installation.manage</c>, once per daily version.
    /// </summary>
    public const string MalwareDefinitionsOutdated = "malware.definitions-outdated";

    /// <summary>
    /// A contract or warranty on assets ends within the tenant's warning period (task G3); to the
    /// holders of <c>assets.manage</c> and its owner, once per end date.
    /// </summary>
    public const string AssetContractExpiring = "asset.contract-expiring";

    /// <summary>A software licence ends within the warning period (task G3); to the same people.</summary>
    public const string AssetLicenseExpiring = "asset.license-expiring";

    /// <summary>
    /// "Reset demo" finished (demo mode, task D; runs as a background job since task L1's fix); to
    /// the demo administrator who asked, in the app and by email.
    /// </summary>
    public const string DemoResetFinished = "demo.reset-finished";

    /// <summary>Task N4: the confirmation code of a status page subscription by WhatsApp (its Meta template).</summary>
    public const string StatusConfirm = "status.confirm";

    /// <summary>Task N4: a status page update to subscribers by WhatsApp (its Meta template).</summary>
    public const string StatusUpdate = "status.update";

    /// <summary>"Reset demo" stopped with an error; to the demo administrator who asked.</summary>
    public const string DemoResetFailed = "demo.reset-failed";

    /// <summary>
    /// Task M3 (decision 24): problem detection (task H2) put new suggestions in the queue; to the
    /// problem managers (<c>problems.manage</c>), once per run that made any.
    /// </summary>
    public const string ProblemSuggestionsFound = "problem.suggestions-found";

    /// <summary>
    /// Task M3 (decision 24): a wellbeing alert opened (task K4); to the agent and the team leads of
    /// the group, never to anyone else.
    /// </summary>
    public const string WellbeingAlertOpened = "wellbeing.alert-opened";

    /// <summary>Task R2 (module 29): a run of a runbook waits for approval; to those who may give it.</summary>
    public const string RunbookApprovalRequested = "runbook.approval-requested";

    /// <summary>Task R2: a runbook that started by itself failed; to the people who have the incident now.</summary>
    public const string RunbookFailed = "runbook.failed";

    /// <summary>Task R2: a runbook failed so often that Zelvo paused its automatic runs; to the holders of <c>runbooks.manage</c>.</summary>
    public const string RunbookPaused = "runbook.paused";

    /// <summary>
    /// Task N1: a new alert group opened and its event rule notifies people; to the rule's recipients
    /// (B5 recipients of the rule, staff only).
    /// </summary>
    public const string AlertGroupOpened = "alert.group-opened";

    /// <summary>
    /// Task P3 (module 25, decision 19): a person is asked to answer an experience survey, after a
    /// ticket of theirs was resolved or as one of its audience; in the app, by email and by WhatsApp or
    /// SMS for people who turned them on.
    /// </summary>
    public const string SurveyInvited = "survey.invited";

    /// <summary>
    /// Task P1 (module 24): a post-incident review was sent for approval; to the other incident
    /// managers (holders of <c>incidents.major</c>).
    /// </summary>
    public const string ReviewRequested = "review.requested";

    /// <summary>
    /// Task M4 (Phase 4 plan decision 22): Zelvo started a required post-incident review of a major
    /// incident by itself; to the incident managers (holders of <c>incidents.major</c>).
    /// </summary>
    public const string ReviewStarted = "review.started";

    /// <summary>
    /// Task M4 (decision 22): an item of the continual improvement register reaches its target date
    /// within the warning period (7 days); once per target date, to its owner, else the owner group's team leads.
    /// </summary>
    public const string ImprovementDue = "improvement.due";

    /// <summary>Task M4 (decision 22): an improvement item passed its target date and is not done; once per target date.</summary>
    public const string ImprovementOverdue = "improvement.overdue";

    /// <summary>Task P1: a post-incident review was approved; to the people who wrote and sent it.</summary>
    public const string ReviewApproved = "review.approved";

    /// <summary>Task P1: an action item of a review was raised as a task for someone, or opened in a group's queue.</summary>
    public const string ReviewActionAssigned = "review.action-assigned";

    /// <summary>
    /// A notify action of a workflow rule (task C3). Its wording is the rule's own, carried in the
    /// notification's values; it is not listed in Settings → Notifications or Account → Notifications.
    /// </summary>
    public const string WorkflowRule = "workflow.rule";

    /// <summary>Event type of test emails sent from Settings → Notifications.</summary>
    public const string TestEmail = "notifications.test";

    /// <summary>
    /// Task V2: the one-time code a person gets by email to prove who they are before a sensitive
    /// action of the virtual agent on WhatsApp, SMS or Teams. Email only (never the channel being
    /// proven), not listed in Settings, and its body is not kept once sent.
    /// </summary>
    public const string AssistantCode = "assistant.code";

    /// <summary>Placeholders every template may use.</summary>
    public static IReadOnlyList<string> Common { get; } = [Placeholders.RecipientName, Placeholders.TenantName];

    /// <summary>Every event, in the order Settings shows them.</summary>
    public static IReadOnlyList<NotificationEventDefinition> All { get; } =
    [
        new(IncidentReceived, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketCreatedAt]),
        new(IncidentAwaitingRequester, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle]),
        new(IncidentResolved, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketResolutionNotes]),
        new(IncidentClosed, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle]),
        new(IncidentMajorUpdate, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.UpdateText, Placeholders.UpdatePostedAt]),
        new(IncidentAssigned, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketPriority, Placeholders.TicketGroup, Placeholders.RequesterName]),
        new(IncidentQueued, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketPriority, Placeholders.TicketGroup, Placeholders.RequesterName]),
        new(IncidentReplied, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.CommentText, Placeholders.CommentAuthor]),
        new(IncidentMentioned, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.CommentText, Placeholders.CommentAuthor]),
        new(IncidentRequesterFrustrated, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketPriority, Placeholders.TicketGroup, Placeholders.RequesterName]),
        new(SlaThreshold, NotificationAudience.Staff, false,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketPriority, Placeholders.SlaTarget, Placeholders.SlaPercent, Placeholders.SlaDueAt]),
        new(SlaBreached, NotificationAudience.Staff, false,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketPriority, Placeholders.SlaTarget, Placeholders.SlaDueAt]),
        new(KnowledgeReviewRequested, NotificationAudience.Publisher, true, [Placeholders.ArticleNumber, Placeholders.ArticleTitle, Placeholders.AuthorName]),
        new(VoiceReceived, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.TicketCreatedAt]),
        new(VoiceReplied, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.CommentText, Placeholders.CommentAuthor]),
        new(ComplaintResolved, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketResolutionNotes]),
        new(InquiryAnswered, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketResolutionNotes]),
        new(SuggestionReviewed, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ReviewState, Placeholders.ReviewFeedback]),
        new(VoiceAssigned, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.TicketGroup, Placeholders.RequesterName]),
        new(VoiceQueued, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.TicketGroup, Placeholders.RequesterName]),
        new(ApprovalRequested, NotificationAudience.Approver, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.RequesterName, Placeholders.ServiceName, Placeholders.ApprovalLevel]),
        new(RequestApproved, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ServiceName]),
        new(RequestRejected, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ServiceName, Placeholders.ApprovalReason]),
        new(RequestSignOffRejected, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ApprovalReason]),
        new(RequestReceived, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketCreatedAt, Placeholders.ServiceName]),
        new(RequestAwaitingRequester, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ServiceName]),
        new(RequestResolved, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketResolutionNotes, Placeholders.ServiceName]),
        new(RequestClosed, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ServiceName]),
        new(RequestAssigned, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketGroup, Placeholders.RequesterName, Placeholders.ServiceName]),
        new(RequestQueued, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketGroup, Placeholders.RequesterName, Placeholders.ServiceName]),
        new(TaskAssigned, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TaskName, Placeholders.TaskDueAt, Placeholders.ServiceName]),
        new(TaskQueued, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TaskName, Placeholders.TaskDueAt, Placeholders.TicketGroup, Placeholders.ServiceName]),
        new(ProactiveOffered, NotificationAudience.Requester, true, [Placeholders.ServiceName, Placeholders.OfferExpiresAt]),
        new(PaymentRequested, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ServiceName, Placeholders.PaymentAmount, Placeholders.PaymentDueBy]),
        // The e-receipt: its email cannot be turned off.
        new(PaymentReceived, NotificationAudience.Requester, false,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ServiceName, Placeholders.PaymentAmount, Placeholders.PaymentReceipt, Placeholders.PaymentTransaction, Placeholders.PaymentPaidAt]),
        new(PaymentRefunded, NotificationAudience.Requester, false,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ServiceName, Placeholders.PaymentReceipt, Placeholders.RefundAmount, Placeholders.RefundReason]),
        new(PaymentExpired, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ServiceName, Placeholders.PaymentAmount]),
        // Task F5: what happens to a person's data subject request; the email cannot be turned off.
        new(PrivacyRequestReceived, NotificationAudience.Requester, false, [Placeholders.PrivacyRequestNumber, Placeholders.PrivacyRequestType, Placeholders.PrivacyRequestDueAt]),
        new(PrivacyRequestCompleted, NotificationAudience.Requester, false, [Placeholders.PrivacyRequestNumber, Placeholders.PrivacyRequestType, Placeholders.PrivacyRequestResolution]),
        new(PrivacyRequestRejected, NotificationAudience.Requester, false, [Placeholders.PrivacyRequestNumber, Placeholders.PrivacyRequestType, Placeholders.PrivacyRequestResolution]),
        new(PrivacyRequestNew, NotificationAudience.Staff, false, [Placeholders.PrivacyRequestNumber, Placeholders.PrivacyRequestType, Placeholders.PrivacyRequestDueAt]),
        // Task H1: problem management.
        new(ProblemAssigned, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketGroup]),
        new(ProblemQueued, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketGroup]),
        new(ProblemKnownError, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ProblemNumber, Placeholders.KnownErrorNumber, Placeholders.KnownErrorTitle]),
        new(ProblemResolved, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketResolutionNotes]),
        // Task H3: change management.
        new(ChangeAssigned, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketGroup, Placeholders.ChangeStart, Placeholders.ChangeEnd]),
        new(ChangeQueued, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketGroup, Placeholders.ChangeStart, Placeholders.ChangeEnd]),
        new(ChangeApprovalRequested, NotificationAudience.Staff, true,
            [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.RequesterName, Placeholders.ApprovalLevel, Placeholders.ChangeRisk, Placeholders.ChangeStart, Placeholders.ChangeEnd]),
        new(ChangeApproved, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ChangeStart, Placeholders.ChangeEnd]),
        new(ChangeRejected, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.ApprovalReason]),
        new(ChangeImplemented, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketResolutionNotes]),
        // Task H4: board meetings; the invitation's email carries the calendar file, so it cannot be turned off.
        new(CabInvited, NotificationAudience.Staff, false,
            [Placeholders.MeetingTitle, Placeholders.MeetingStart, Placeholders.MeetingEnd, Placeholders.MeetingLocation, Placeholders.MeetingItems]),
        new(CabCancelled, NotificationAudience.Staff, false, [Placeholders.MeetingTitle, Placeholders.MeetingStart, Placeholders.MeetingEnd]),
        // Task K2: custom records, with the type's own name as {{ticket.type}}.
        new(RecordReceived, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.TicketCreatedAt]),
        new(RecordReplied, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.CommentText, Placeholders.CommentAuthor]),
        new(RecordResolved, NotificationAudience.Requester, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.TicketResolutionNotes]),
        new(RecordAssigned, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.TicketGroup, Placeholders.RequesterName]),
        new(RecordQueued, NotificationAudience.Staff, true, [Placeholders.TicketNumber, Placeholders.TicketTitle, Placeholders.TicketType, Placeholders.TicketGroup, Placeholders.RequesterName]),
        // Task K4: agents are told when wellbeing is turned on (UAE PDPL).
        new(WellbeingEnabled, NotificationAudience.Staff, false, []),
        // Task M1: the scanner's definitions are out of date.
        new(MalwareDefinitionsOutdated, NotificationAudience.Staff, true, [Placeholders.DefinitionsVersion, Placeholders.DefinitionsBuiltAt, Placeholders.DefinitionsDays]),
        // Task G3: contracts, warranties and licences about to end.
        new(AssetContractExpiring, NotificationAudience.Staff, true,
            [Placeholders.ContractName, Placeholders.ContractKind, Placeholders.ContractSupplier, Placeholders.ContractEndsOn, Placeholders.ContractAssets]),
        new(AssetLicenseExpiring, NotificationAudience.Staff, true, [Placeholders.LicenseName, Placeholders.LicenseQuantity, Placeholders.LicenseEndsOn]),
        // Demo mode: the background reset of the demo ended.
        new(DemoResetFinished, NotificationAudience.Staff, true, []),
        new(DemoResetFailed, NotificationAudience.Staff, true, []),
        // Task M3: new problem suggestions and wellbeing alerts.
        new(ProblemSuggestionsFound, NotificationAudience.Staff, true, [Placeholders.SuggestionsCount]),
        // Task P3: an invitation to answer a survey.
        new(SurveyInvited, NotificationAudience.Requester, true, [Placeholders.SurveyName, Placeholders.TicketNumber]),
        new(WellbeingAlertOpened, NotificationAudience.Staff, true,
            [Placeholders.WellbeingAgent, Placeholders.WellbeingKind, Placeholders.WellbeingGroup, Placeholders.WellbeingValue, Placeholders.WellbeingThreshold]),
        // Task N1: alert groups whose rule notifies.
        new(AlertGroupOpened, NotificationAudience.Staff, true, [Placeholders.AlertTitle, Placeholders.AlertSeverity, Placeholders.AlertSource, Placeholders.AlertItem]),
        // Task R2: runbooks that start by themselves.
        new(RunbookApprovalRequested, NotificationAudience.Staff, true, [Placeholders.RunbookName, Placeholders.RunbookRun, Placeholders.TicketNumber, Placeholders.AlertItem]),
        new(RunbookFailed, NotificationAudience.Staff, true, [Placeholders.RunbookName, Placeholders.RunbookRun, Placeholders.TicketNumber, Placeholders.AlertItem]),
        new(RunbookPaused, NotificationAudience.Staff, true, [Placeholders.RunbookName, Placeholders.RunbookRun]),
        // Task P1: post-incident reviews.
        new(ReviewRequested, NotificationAudience.Staff, true, [Placeholders.ReviewNumber, Placeholders.ReviewTitle, Placeholders.TicketNumber, Placeholders.TicketTitle]),
        new(ReviewApproved, NotificationAudience.Staff, true, [Placeholders.ReviewNumber, Placeholders.ReviewTitle, Placeholders.TicketNumber, Placeholders.TicketTitle]),
        new(ReviewActionAssigned, NotificationAudience.Staff, true,
            [Placeholders.ReviewNumber, Placeholders.ReviewTitle, Placeholders.TicketNumber, Placeholders.TaskName, Placeholders.TaskDueAt, Placeholders.TicketGroup]),
        // Task M4 (decision 22): a required review Zelvo started, and improvement items due or overdue.
        new(ReviewStarted, NotificationAudience.Staff, true, [Placeholders.ReviewNumber, Placeholders.ReviewTitle, Placeholders.TicketNumber, Placeholders.TicketTitle]),
        new(ImprovementDue, NotificationAudience.Staff, true, [Placeholders.ImprovementNumber, Placeholders.ImprovementTitle, Placeholders.ImprovementTargetDate]),
        new(ImprovementOverdue, NotificationAudience.Staff, true, [Placeholders.ImprovementNumber, Placeholders.ImprovementTitle, Placeholders.ImprovementTargetDate]),
    ];

    /// <summary>Events that are not set up in Settings (their wording comes from elsewhere).</summary>
    public static IReadOnlyList<NotificationEventDefinition> Internal { get; } =
    [
        new(WorkflowRule, NotificationAudience.Staff, false, [Placeholders.RuleSubject, Placeholders.RuleBody]),
        // Task N4: status page subscribers (not users); listed so WhatsApp templates can be named for them.
        new(StatusConfirm, NotificationAudience.Requester, false, []),
        new(StatusUpdate, NotificationAudience.Requester, false, []),
    ];

    /// <summary>The event with key <paramref name="type"/>, or <see langword="null"/>.</summary>
    public static NotificationEventDefinition? Find(string? type) =>
        All.FirstOrDefault(e => string.Equals(e.Type, type, StringComparison.Ordinal))
        ?? Internal.FirstOrDefault(e => string.Equals(e.Type, type, StringComparison.Ordinal));
}

/// <summary>Placeholder names (<c>{{ticket.number}}</c> in templates).</summary>
public static class Placeholders
{
    /// <summary>The recipient's name.</summary>
    public const string RecipientName = "recipient.name";

    /// <summary>The organisation's name in the recipient's language.</summary>
    public const string TenantName = "tenant.name";

    /// <summary>Ticket number, for example INC-000123.</summary>
    public const string TicketNumber = "ticket.number";

    /// <summary>Ticket title as the requester wrote it.</summary>
    public const string TicketTitle = "ticket.title";

    /// <summary>When the ticket was logged.</summary>
    public const string TicketCreatedAt = "ticket.createdAt";

    /// <summary>How the ticket was resolved.</summary>
    public const string TicketResolutionNotes = "ticket.resolutionNotes";

    /// <summary>Priority name from the tenant's matrix.</summary>
    public const string TicketPriority = "ticket.priority";

    /// <summary>The group's name.</summary>
    public const string TicketGroup = "ticket.group";

    /// <summary>The requester's name.</summary>
    public const string RequesterName = "requester.name";

    /// <summary>Text of a major-incident update.</summary>
    public const string UpdateText = "update.text";

    /// <summary>When the update was posted.</summary>
    public const string UpdatePostedAt = "update.postedAt";

    /// <summary>Text of a reply or note (task B4).</summary>
    public const string CommentText = "comment.text";

    /// <summary>Who wrote the reply or note.</summary>
    public const string CommentAuthor = "comment.author";

    /// <summary>"response" or "resolution".</summary>
    public const string SlaTarget = "sla.target";

    /// <summary>Share of the target reached.</summary>
    public const string SlaPercent = "sla.percent";

    /// <summary>When the target is (or was) due.</summary>
    public const string SlaDueAt = "sla.dueAt";

    /// <summary>Article number, for example KB-000123.</summary>
    public const string ArticleNumber = "article.number";

    /// <summary>Article title.</summary>
    public const string ArticleTitle = "article.title";

    /// <summary>Who submitted the version for review.</summary>
    public const string AuthorName = "author.name";

    /// <summary>Record type in words: complaint, inquiry or suggestion (task C6).</summary>
    public const string TicketType = "ticket.type";

    /// <summary>A suggestion's review state in words.</summary>
    public const string ReviewState = "review.state";

    /// <summary>Feedback to a suggestion's submitter.</summary>
    public const string ReviewFeedback = "review.feedback";
    /// <summary>The requested service's name (task C3).</summary>
    public const string ServiceName = "service.name";

    /// <summary>A fulfilment task's name (task C4).</summary>
    public const string TaskName = "task.name";

    /// <summary>When a fulfilment task is due.</summary>
    public const string TaskDueAt = "task.dueAt";

    /// <summary>A data subject request's number, for example DSR-000123 (task F5).</summary>
    public const string PrivacyRequestNumber = "privacyRequest.number";

    /// <summary>The right a data subject request uses, in words (task F5).</summary>
    public const string PrivacyRequestType = "privacyRequest.type";

    /// <summary>When a data subject request is due (task F5).</summary>
    public const string PrivacyRequestDueAt = "privacyRequest.dueAt";

    /// <summary>The daily version of the malware definitions ClamAV has loaded (task M1).</summary>
    public const string DefinitionsVersion = "definitions.version";

    /// <summary>When those definitions were built.</summary>
    public const string DefinitionsBuiltAt = "definitions.builtAt";

    /// <summary>The warning period in days.</summary>
    public const string DefinitionsDays = "definitions.days";

    /// <summary>A contract's or warranty's name (task G3).</summary>
    public const string ContractName = "contract.name";

    /// <summary>What kind of contract it is, in words.</summary>
    public const string ContractKind = "contract.kind";

    /// <summary>Task N1: the first alert's summary of an alert group.</summary>
    public const string AlertTitle = "alert.title";

    /// <summary>Task N1: the group's severity, in words.</summary>
    public const string AlertSeverity = "alert.severity";

    /// <summary>Task N1: the monitoring source's name.</summary>
    public const string AlertSource = "alert.source";

    /// <summary>Task N1: the group's root configuration item (number and name), or its host.</summary>
    public const string AlertItem = "alert.item";

    /// <summary>Task M3: how many new problem suggestions a detection run made.</summary>
    public const string SuggestionsCount = "suggestions.count";

    /// <summary>Task M3: the agent a wellbeing alert is about.</summary>
    public const string WellbeingAgent = "wellbeing.agent";

    /// <summary>Task M3: what the wellbeing alert is about, in words (workload, new assignments, after-hours work, difficult tickets).</summary>
    public const string WellbeingKind = "wellbeing.kind";

    /// <summary>Task M3: the group whose threshold was passed.</summary>
    public const string WellbeingGroup = "wellbeing.group";

    /// <summary>Task M3: the figure that passed the threshold.</summary>
    public const string WellbeingValue = "wellbeing.value";

    /// <summary>Task M3: the group's threshold.</summary>
    public const string WellbeingThreshold = "wellbeing.threshold";

    /// <summary>The contract's supplier.</summary>
    public const string ContractSupplier = "contract.supplier";

    /// <summary>Task P3: the survey's name in the recipient's language.</summary>
    public const string SurveyName = "survey.name";

    /// <summary>Task V2: the one-time code of a virtual agent action.</summary>
    public const string AssistantCode = "assistant.code";

    /// <summary>Task V2: the name of the virtual agent action.</summary>
    public const string AssistantAction = "assistant.action";

    /// <summary>The last day the contract covers (YYYY-MM-DD).</summary>
    public const string ContractEndsOn = "contract.endsOn";

    /// <summary>How many assets the contract covers.</summary>
    public const string ContractAssets = "contract.assets";

    /// <summary>A software licence's name (task G3).</summary>
    public const string LicenseName = "license.name";

    /// <summary>How many entitlements the licence has.</summary>
    public const string LicenseQuantity = "license.quantity";

    /// <summary>The day the licence ends (YYYY-MM-DD).</summary>
    public const string LicenseEndsOn = "license.endsOn";

    /// <summary>What was done, or why a data subject request was refused (task F5).</summary>
    public const string PrivacyRequestResolution = "privacyRequest.resolution";

    /// <summary>A fee in AED (task E8).</summary>
    public const string PaymentAmount = "payment.amount";

    /// <summary>The receipt number (task E8).</summary>
    public const string PaymentReceipt = "payment.receipt";

    /// <summary>The gateway's transaction id (task E8).</summary>
    public const string PaymentTransaction = "payment.transactionId";

    /// <summary>When it was paid (task E8).</summary>
    public const string PaymentPaidAt = "payment.paidAt";

    /// <summary>When an unpaid request closes (task E8).</summary>
    public const string PaymentDueBy = "payment.dueBy";

    /// <summary>An amount refunded (task E8).</summary>
    public const string RefundAmount = "refund.amount";

    /// <summary>Why it was refunded (task E8).</summary>
    public const string RefundReason = "refund.reason";

    /// <summary>When a proactive offer expires (task C5).</summary>
    public const string OfferExpiresAt = "offer.expiresAt";

    /// <summary>The approval level's name.</summary>
    public const string ApprovalLevel = "approval.level";

    /// <summary>Why a request was rejected.</summary>
    public const string ApprovalReason = "approval.reason";

    /// <summary>The ticket's state, named in the recipient's language.</summary>
    public const string TicketState = "ticket.state";

    /// <summary>A workflow rule's subject, in both languages (its own placeholders are filled in when sent).</summary>
    public const string RuleSubject = "rule.subject";

    /// <summary>A workflow rule's message.</summary>
    public const string RuleBody = "rule.body";

    /// <summary>Whether a workflow rule's notification also goes by email ("true").</summary>
    public const string RuleEmail = "rule.email";

    /// <summary>
    /// Task K1: the messaging channels a workflow rule names (<c>WhatsApp,Sms,Teams</c>, empty for
    /// none). Missing for rules made before K1, which follow each person's choices.
    /// </summary>
    public const string RuleChannels = "rule.channels";

    /// <summary>A problem's number (task H1), for example <c>PRB-000123</c>.</summary>
    public const string ProblemNumber = "problem.number";

    /// <summary>A known error's number (task H1), for example <c>KE-000123</c>.</summary>
    public const string KnownErrorNumber = "knownError.number";

    /// <summary>A known error's title in the recipient's language (task H1).</summary>
    public const string KnownErrorTitle = "knownError.title";

    /// <summary>Start of a change's planned window (task H3), in the recipient's calendar and time zone.</summary>
    public const string ChangeStart = "change.start";

    /// <summary>End of a change's planned window (task H3).</summary>
    public const string ChangeEnd = "change.end";

    /// <summary>A change's risk level in the recipient's language (task H3).</summary>
    public const string ChangeRisk = "change.risk";

    /// <summary>A board meeting's title in the recipient's language (task H4).</summary>
    public const string MeetingTitle = "meeting.title";

    /// <summary>When a board meeting starts (task H4).</summary>
    public const string MeetingStart = "meeting.start";

    /// <summary>When a board meeting ends (task H4).</summary>
    public const string MeetingEnd = "meeting.end";

    /// <summary>A board meeting's room or online address (task H4).</summary>
    public const string MeetingLocation = "meeting.location";

    /// <summary>How many changes are on a board meeting's agenda (task H4).</summary>
    public const string MeetingItems = "meeting.items";

    /// <summary>A runbook's name in the recipient's language (task R2).</summary>
    public const string RunbookName = "runbook.name";

    /// <summary>The number of a runbook's run (task R2), for example <c>RBK-000001/4</c>.</summary>
    public const string RunbookRun = "runbook.run";

    /// <summary>A post-incident review's number (task P1), for example <c>PIR-000123</c>.</summary>
    public const string ReviewNumber = "review.number";

    /// <summary>A post-incident review's title in the recipient's language (task P1).</summary>
    public const string ReviewTitle = "review.title";

    /// <summary>An improvement item's number (task M4), for example <c>CSI-000123</c>.</summary>
    public const string ImprovementNumber = "improvement.number";

    /// <summary>An improvement item's title in the recipient's language (task M4).</summary>
    public const string ImprovementTitle = "improvement.title";

    /// <summary>An improvement item's target date (task M4), as yyyy-MM-dd.</summary>
    public const string ImprovementTargetDate = "improvement.target";
}
