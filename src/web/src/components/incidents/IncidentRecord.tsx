import type { ReactNode } from "react";
import { getTranslations } from "next-intl/server";
import { AiAssistantPanel } from "@/components/ai/AiAssistantPanel";
import { TicketCiPanel } from "@/components/cmdb/TicketCiPanel";
import { IncidentAlerts } from "@/components/events/common";
import { ExportPdfButton } from "@/components/ExportPdfButton";
import { FormAnswersView } from "@/components/forms/FormAnswersView";
import { CreateArticleFromIncident } from "@/components/knowledge/NewArticle";
import { IncidentKnownErrors } from "@/components/problems/IncidentKnownErrors";
import { IncidentReviewPanel } from "@/components/reviews/IncidentReviewPanel";
import { AskForRecording } from "@/components/recording/AskForRecording";
import { StartCobrowse } from "@/components/cobrowse/StartCobrowse";
import type { RecordingOptions } from "@/lib/recording";
import { RunbookPanel } from "@/components/runbooks/RunbookPanel";
import { loadRecordTime } from "@/components/time/RecordTime";
import { SlaCell, SlaClocks } from "@/components/sla/SlaClocks";
import { buttonClass, type RecordTab } from "@/components/ui";
import { Composer, ConversationList } from "@/components/workspace/Conversation";
import { CustomerPanel } from "@/components/workspace/CustomerPanel";
import { LiveSlaTimers } from "@/components/workspace/SlaCountdown";
import { Link } from "@/i18n/navigation";
import type { AiInsights } from "@/lib/ai-features";
import { getJsonAs } from "@/lib/api";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import { loadAssignees, loadIncident } from "@/lib/incident-pages";
import type { Incident, Locale } from "@/lib/incidents";
import { composeInsertEvent } from "@/lib/problems";
import type { IncidentReviewState } from "@/lib/reviews";
import type { CannedResponse, Comment, Customer } from "@/lib/workspace";
import { AttachmentsPanel } from "./AttachmentsPanel";
import { IncidentFacts } from "./IncidentFacts";
import { IncidentHistory } from "./IncidentHistory";
import { IncidentWorkPanel } from "./IncidentWorkPanel";
import { MajorTimeline } from "./MajorTimeline";
import { MajorBadge, StateBadge } from "./StateBadge";
import { PriorityBadge } from "./StaffIncidentTable";

/**
 * Events that open the conversation tab: the workspace's reply shortcuts (`composeEvent` of the
 * composer, repeated here because a server module cannot read a client module's constants) and
 * "Insert into reply".
 */
export const conversationEvents: Record<string, string> = { "zelvo:compose": "conversation", [composeInsertEvent]: "conversation" };

export interface IncidentRecordParts {
  incident: Incident;
  chips: ReactNode;
  actions: ReactNode;
  /** The work panel (state, assignment): always shown, above the tabs. */
  work: ReactNode;
  tabs: RecordTab[];
  side: ReactNode;
}

/**
 * Everything an incident's record view shows (task U2, the record page pattern), loaded through
 * the public API and shared by the staff incident page and the workspace's record pane: chips
 * (state, priority, major, SLA), actions, the work panel, the tabs (Details, Conversation,
 * Related, History; the workspace opens on the conversation) and the side panel (the customer,
 * configuration items, the AI assistant). Null when the incident is not there.
 */
export async function loadIncidentRecord({ id, locale, token, tenant, csrfToken, permissions, view }: {
  id: string;
  locale: string;
  token: string;
  tenant: string;
  csrfToken: string;
  permissions: string[];
  /** "page": the staff incident page; "workspace": the record pane (live SLA timers, conversation first). */
  view: "page" | "workspace";
}): Promise<IncidentRecordParts | null> {
  const t = await getTranslations({ locale, namespace: "incidents" });
  const tUi = await getTranslations({ locale, namespace: "ui.record" });
  const tWorkspace = await getTranslations({ locale, namespace: "workspace" });
  const tRunbooks = await getTranslations({ locale, namespace: "runbooks" });
  const tStatusPage = await getTranslations({ locale, namespace: "statusPage.admin" });
  const get = <T,>(path: string) => getJsonAs<T>(path, token, tenant);
  const mayEdit = permissions.includes("incidents.edit");
  const [data, assignees, choices, comments, customer, insights, responses, reviewState, aiStatus, recording] = await Promise.all([
    loadIncident(id, token, tenant, locale, { staff: true }),
    permissions.includes("incidents.assign") ? loadAssignees(token, tenant) : Promise.resolve(null),
    loadDirectoryChoices(token, tenant, permissions),
    get<Comment[]>(`/api/v1/incidents/${id}/comments`),
    get<Customer>(`/api/v1/incidents/${id}/customer`),
    // Task E5: what the AI found and which AI features can be used now.
    get<AiInsights>(`/api/v1/incidents/${id}/ai`),
    mayEdit ? get<CannedResponse[]>("/api/v1/canned-responses") : Promise.resolve(null),
    // Task P1: the incident's post-incident review.
    view === "page" && permissions.includes("reviews.read") ? get<IncidentReviewState>(`/api/v1/incidents/${id}/review`) : Promise.resolve(null),
    view === "page" ? get<{ features: { feature: string; available: boolean }[] }>("/api/v1/ai/status") : Promise.resolve(null),
    // Task S1: whether requesters may record their screen (null without module 31).
    mayEdit ? get<RecordingOptions>("/api/v1/recording") : Promise.resolve(null),
  ]);
  const articleDraftsOn = aiStatus?.features.some((f) => f.feature === "articleDrafts" && f.available) ?? false;
  const { incident, settings, attachments, attachmentSettings, updates, history, display, form } = data;
  if (!incident) return null;
  const closed = incident.state === "Closed";
  const groups = choices.groups ?? [];
  const directory = { categories: choices.categories, locations: choices.locations, groups };
  const available = new Set(insights?.available ?? []);

  // Task T3: working time, with its timer.
  const time = await loadRecordTime({ ticketId: incident.id, permissions: permissions, token, tenant, csrfToken: csrfToken, display });

  const chips = (
    <>
      <StateBadge state={incident.state} />
      <PriorityBadge priority={incident.priority} settings={settings} locale={locale as Locale} />
      {incident.isMajor && <MajorBadge />}
      {incident.sla && (view === "workspace" ? <LiveSlaTimers clocks={incident.sla} display={display} /> : <SlaCell clocks={incident.sla} display={display} />)}
      {time.chip}
    </>
  );
  const actions = (
    <>
      {view === "page"
        ? <Link href={`/workspace/${incident.id}`} className={buttonClass("secondary", "sm")}>{t("openInWorkspace")}</Link>
        : <Link href={`/incidents/${incident.id}`} className={buttonClass("secondary", "sm")}>{tWorkspace("detail.fullPage")}</Link>}
      {/* Task F1: a branded PDF in the page's language. */}
      {view === "page" && <ExportPdfButton path={`/incidents/${incident.id}`} csrfToken={csrfToken} />}
      {/* Task N3: a status incident on the public status page for this major incident. */}
      {view === "page" && incident.isMajor && !closed && permissions.includes("statuspage.manage") && (
        <Link href={`/status-page?ticket=${incident.id}`} className={buttonClass("secondary", "sm")} data-testid="start-status-incident">{tStatusPage("startFromMajor")}</Link>
      )}
    </>
  );
  const work = (
    <div id={view === "workspace" ? "workspace-work" : undefined} className="space-y-3">
      <IncidentWorkPanel incident={incident} settings={settings} csrfToken={csrfToken} permissions={permissions} assignees={assignees} directory={directory} />
      {time.timer}
    </div>
  );

  const conversation: RecordTab = {
    key: "conversation",
    label: tUi("conversation"),
    count: comments?.length,
    content: (
      <>
        {(incident.isMajor || updates.length > 0) && (
          <MajorTimeline incidentId={incident.id} updates={updates} canPost={incident.isMajor && !closed && permissions.includes("incidents.major")}
            canPostToStatusPage={view === "page" && permissions.includes("statuspage.manage")} staff csrfToken={csrfToken} display={display} />
        )}
        <section aria-labelledby={`conversation-heading-${view}`} className="space-y-3">
          <h2 id={`conversation-heading-${view}`} className="text-xl font-bold">{tWorkspace("conversation.title")}</h2>
          {comments ? (
            <ConversationList comments={comments} display={display} staff
              translate={available.has("translation") ? { incidentId: incident.id, csrfToken } : null} />
          ) : <p role="alert">{tWorkspace("conversation.unavailable")}</p>}
          {mayEdit && !closed && (
            <Composer incidentId={incident.id} csrfToken={csrfToken} staff requesterLanguage={customer?.preferredLanguage ?? null}
              responses={responses ?? []} people={assignees ?? []} ai={{ reply: available.has("reply"), translation: available.has("translation") }} />
          )}
          {mayEdit && !closed && recording?.enabled && <AskForRecording incidentId={incident.id} csrfToken={csrfToken} />}
          {/* Task S2: co-browse the requester's portal tab, with their consent. */}
          {!closed && recording?.cobrowse && permissions.includes("cobrowse.use") && <StartCobrowse ticketId={incident.id} csrfToken={csrfToken} />}
          {closed && <p className="text-ink-muted">{tWorkspace("conversation.closed")}</p>}
        </section>
      </>
    ),
  };
  const details: RecordTab = {
    key: "details",
    label: tUi("details"),
    content: (
      <>
        <IncidentFacts incident={incident} settings={settings} display={display} basePath={view === "page" ? "/incidents" : "/workspace"} />
        {form && <FormAnswersView view={form} attachmentBase={`/bff/api/v1/incidents/${incident.id}/attachments`} />}
        {incident.sla && <SlaClocks clocks={incident.sla} display={display} />}
        <AttachmentsPanel incidentId={incident.id} attachments={attachments} csrfToken={csrfToken} canUpload={!closed && mayEdit} limits={attachmentSettings} display={display} />
      </>
    ),
  };
  const related: RecordTab = {
    key: "related",
    label: tUi("related"),
    content: (
      <>
        {/* Task N1: the alerts that raised or joined the incident. */}
        {permissions.includes("events.read") && <IncidentAlerts key={`alerts-${incident.id}`} incidentId={incident.id} display={display} />}
        {/* Task H1: known errors that match the incident (pasted into the reply in the workspace) and its problems. */}
        <IncidentKnownErrors key={`ke-${incident.id}`} incidentId={incident.id} canInsert={view === "workspace" && mayEdit && !closed}
          canSeeProblems={permissions.includes("problems.read")} canRaise={permissions.includes("problems.edit")} />
        {view === "page" && <IncidentReviewPanel incidentId={incident.id} state={reviewState} csrfToken={csrfToken} />}
        {view === "page" && (incident.state === "Resolved" || closed) && permissions.includes("knowledge.write") && (
          <CreateArticleFromIncident incidentId={incident.id} csrfToken={csrfToken} withAi={articleDraftsOn} />
        )}
      </>
    ),
  };
  // Task R1: approved runbooks that may act for the incident, and their runs step by step.
  const runbookTab: RecordTab | null = permissions.includes("runbooks.run") ? {
    key: "runbook",
    label: tRunbooks("runbook"),
    content: <RunbookPanel key={`rb-${incident.id}`} target={{ ticketId: incident.id }} csrfToken={csrfToken} display={display} canStart={!closed} />,
  } : null;
  const historyTab: RecordTab = {
    key: "history",
    label: tUi("history"),
    content: <IncidentHistory entries={history} settings={settings} display={display} />,
  };

  const side = (
    <>
      <CustomerPanel customer={customer} display={display} />
      {/* Task G1: the configuration items the incident is about. */}
      <TicketCiPanel key={`ci-${incident.id}`} ticketId={incident.id} kind="incidents" canEdit={mayEdit} canOpenItems={permissions.includes("cmdb.read")}
        canScan={permissions.includes("assets.read")} csrfToken={csrfToken} />
      <AiAssistantPanel incidentId={incident.id} insights={insights} csrfToken={csrfToken} permissions={permissions}
        settings={settings} categories={choices.categories} groups={groups} display={display} />
    </>
  );

  return {
    incident,
    chips,
    actions,
    work,
    tabs: [...(view === "workspace" ? [conversation, details, related] : [details, conversation, related]), ...(runbookTab ? [runbookTab] : []), historyTab, ...time.tabs],
    side,
  };
}
