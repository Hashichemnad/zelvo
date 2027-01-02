import { loadRecordTime } from "@/components/time/RecordTime";
import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { ChangePlan, RiskQuestionnaire } from "@/components/changes/ChangePlan";
import { ChangeConflicts, ChangeLinks, ChangeNotes, ChangeTasks } from "@/components/changes/ChangeRelated";
import { ChangeWorkPanel } from "@/components/changes/ChangeWork";
import { ChangeBoardHistory } from "@/components/changes/ChangeBoard";
import { ChangeFacts } from "@/components/changes/ChangeFacts";
import { ChangeWhatIf } from "@/components/changes/ChangeWhatIf";
import { ChangeStageBadge, RiskBadge } from "@/components/changes/common";
import { TicketCiPanel } from "@/components/cmdb/TicketCiPanel";
import { Badge, RecordHeader, RecordLayout, RecordTabs, type RecordTab } from "@/components/ui";
import { RequestApprovals } from "@/components/workflows/Approvals";
import { getJsonAs } from "@/lib/api";
import type { RequestTask } from "@/lib/catalog";
import type { Change, ChangeBoardEntry, ChangeComment, ChangeLink, ChangeSettings, WhatIf } from "@/lib/changes";
import { getDisplayFormat } from "@/lib/display";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import { isId } from "@/lib/incident-pages";
import type { ApprovalProcessView } from "@/lib/workflows";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/changes/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "changes.list" });
  return { title: t("title") };
}

/**
 * One change (task H3) on the record page pattern (task U2): the header with stage, type, risk
 * and conflicts; the work panel (submit, implement, review, assignment) above the tabs Details
 * (facts, conflicts, plans and window, the risk questionnaire), What if (task H5), Approval (its
 * approval and the change advisory board's meetings, task H4), Tasks, Notes and Related
 * (problems and incidents); configuration items in the side panel.
 */
export default async function ChangePage({ params }: PageProps<"/[locale]/changes/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  if (!isId(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/changes/${id}`);
  const [t, tList, tUi, tKinds, tWhatIf, tTasks, tNotes, tBoard] = await Promise.all([
    getTranslations({ locale, namespace: "changes.detail" }), getTranslations({ locale, namespace: "changes.list" }),
    getTranslations({ locale, namespace: "ui.record" }), getTranslations({ locale, namespace: "changes.kinds" }),
    getTranslations({ locale, namespace: "changes.whatIf" }), getTranslations({ locale, namespace: "changes.tasks" }),
    getTranslations({ locale, namespace: "changes.notes" }), getTranslations({ locale, namespace: "changes.board" }),
  ]);
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("changes.read")) {
    return <p role="alert">{user ? tList("noAccess") : tList("unavailable")}</p>;
  }
  const token = session.data.accessToken;
  const get = <T,>(path: string) => getJsonAs<T>(path, token, tenant);
  const [change, tasks, links, notes, approvals, settings, choices, format, board, whatIf, ai] = await Promise.all([
    get<Change>(`/api/v1/changes/${id}`),
    get<RequestTask[]>(`/api/v1/changes/${id}/tasks`),
    get<ChangeLink[]>(`/api/v1/changes/${id}/links`),
    get<ChangeComment[]>(`/api/v1/changes/${id}/comments`),
    get<ApprovalProcessView[]>(`/api/v1/changes/${id}/approvals`),
    get<ChangeSettings>("/api/v1/settings/changes"),
    loadDirectoryChoices(token, tenant, permissions),
    getDisplayFormat(),
    get<ChangeBoardEntry[]>(`/api/v1/changes/${id}/board`),
    // Task H5: the what-if simulation and whether the AI can explain it.
    get<WhatIf>(`/api/v1/changes/${id}/what-if`),
    get<{ available: boolean }>("/api/v1/changes/what-if/availability"),
  ]);
  if (!change) notFound();
  const display = { locale, ...format };
  const csrfToken = session.data.csrfToken;
  const canEdit = permissions.includes("changes.edit") && change.state !== "Closed";
  const canManage = permissions.includes("changes.manage");
  const conflicts = change.conflicts ?? [];
  const hasApprovals = (approvals?.length ?? 0) > 0;
  // Task H4: the meetings the change was on, with votes, decisions and minutes.
  const hasBoard = (board?.length ?? 0) > 0 || change.approval?.board === "Advisory";

  // Task T3: working time, with its timer.
  const time = await loadRecordTime({ ticketId: change.id, permissions: permissions, token, tenant, csrfToken: csrfToken, display });

  const chips = (
    <>
      <ChangeStageBadge stage={change.stage} />
      <Badge>{tKinds(change.kind)}</Badge>
      <RiskBadge level={change.riskLevel} />
      {conflicts.length > 0 && <Badge tone="warn">{tBoard("conflicts", { count: conflicts.length })}</Badge>}
      {time.chip}
    </>
  );

  const tabs: RecordTab[] = [
    {
      key: "details",
      label: tUi("details"),
      content: (
        <>
          <ChangeFacts change={change} display={display} />
          <ChangeConflicts conflicts={conflicts} display={display} />
          <ChangePlan key={`plan-${change.etag}`} change={change} canEdit={canEdit} csrfToken={csrfToken} display={display} />
          {settings && <RiskQuestionnaire key={`risk-${change.etag}`} change={change} settings={settings} canEdit={canEdit} csrfToken={csrfToken} />}
        </>
      ),
    },
  ];
  if (whatIf) {
    tabs.push({
      key: "what-if",
      label: tWhatIf("heading"),
      content: <ChangeWhatIf key={`what-if-${change.etag}`} initial={whatIf} aiAvailable={ai?.available ?? false} csrfToken={csrfToken} display={display} />,
    });
  }
  if (hasApprovals || hasBoard) {
    tabs.push({
      key: "approval",
      label: t("approvals"),
      content: (
        <>
          {hasApprovals && (
            <section aria-labelledby="change-approvals-heading" className="space-y-3">
              <h2 id="change-approvals-heading" className="text-lg font-semibold">{t("approvals")}</h2>
              <RequestApprovals processes={approvals ?? []} display={display} />
            </section>
          )}
          {hasBoard && <ChangeBoardHistory entries={board ?? []} display={display} />}
        </>
      ),
    });
  }
  tabs.push(
    {
      key: "tasks",
      label: tTasks("heading"),
      count: tasks?.length,
      content: <ChangeTasks changeId={change.id} initial={tasks ?? []} groups={choices.groups ?? []} canEdit={canEdit && change.stage !== "Review"} csrfToken={csrfToken} display={display} />,
    },
    {
      key: "notes",
      label: tNotes("heading"),
      count: notes?.length,
      content: <ChangeNotes changeId={change.id} initial={notes ?? []} canWrite={canEdit} csrfToken={csrfToken} display={display} />,
    },
    {
      key: "related",
      label: tUi("related"),
      count: links?.length,
      content: <ChangeLinks changeId={change.id} initial={links ?? []} canEdit={canEdit} csrfToken={csrfToken} />,
    },
    ...time.tabs,
  );

  return (
    <article aria-labelledby="change-heading" className="space-y-(--space-gap)" data-layout="wide">
      <RecordHeader client={{ kind: "ticket", id: change.id }} headingId="change-heading" backHref="/changes" backLabel={t("back")} number={change.number} title={change.title} chips={chips} />
      <RecordLayout labelledBy="change-heading" sideLabel={tUi("side")}
        main={
          <>
            <ChangeWorkPanel key={`work-${change.etag}`} change={change} groups={choices.groups ?? []} canAssign={canManage} csrfToken={csrfToken} />
            {time.timer}
            <RecordTabs label={tUi("tabs")} tabs={tabs} />
          </>
        }
        side={<TicketCiPanel ticketId={change.id} kind="changes" canEdit={canEdit && change.stage === "New"} canOpenItems={permissions.includes("cmdb.read")} csrfToken={csrfToken} />} />
    </article>
  );
}
