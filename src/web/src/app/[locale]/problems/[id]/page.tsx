import { loadRecordTime } from "@/components/time/RecordTime";
import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { TicketCiPanel } from "@/components/cmdb/TicketCiPanel";
import { SlaCell, SlaClocks } from "@/components/sla/SlaClocks";
import { KnownErrorEditor } from "@/components/problems/KnownErrorEditor";
import { ProblemAnalysisEditor } from "@/components/problems/ProblemAnalysisEditor";
import { ProblemFacts } from "@/components/problems/ProblemFacts";
import { ProblemArticles, ProblemIncidents } from "@/components/problems/ProblemLinks";
import { ProblemNotes, ProblemTimeline } from "@/components/problems/ProblemNotes";
import { ProblemPriorityBadge } from "@/components/problems/ProblemTable";
import { ProblemWorkPanel } from "@/components/problems/ProblemWorkPanel";
import { ProblemStageBadge } from "@/components/problems/common";
import { Badge, RecordHeader, RecordLayout, RecordTabs, buttonClass, type RecordTab } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import { isId } from "@/lib/incident-pages";
import { inLanguage, type IncidentSettings, type Locale } from "@/lib/incidents";
import type { Problem, ProblemArticle, ProblemComment, ProblemIncident, ProblemSettings, TimelineEntry } from "@/lib/problems";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/problems/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "problems.list" });
  return { title: t("title") };
}

/**
 * One problem (task H1) on the record page pattern (task U2): the header with stage, priority,
 * the known error and the SLA; the work panel (stages, assignment) above the tabs Details,
 * Root-cause analysis (5 Whys, fishbone and the known error), Notes, Related (incidents and
 * articles) and History (the timeline); configuration items in the side panel.
 */
export default async function ProblemPage({ params }: PageProps<"/[locale]/problems/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  if (!isId(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/problems/${id}`);
  const [t, tList, tUi, tAnalysis, tNotes, tKnownError] = await Promise.all([
    getTranslations({ locale, namespace: "problems.detail" }), getTranslations({ locale, namespace: "problems.list" }),
    getTranslations({ locale, namespace: "ui.record" }), getTranslations({ locale, namespace: "problems.analysis" }),
    getTranslations({ locale, namespace: "problems.notes" }), getTranslations({ locale, namespace: "problems.knownError" }),
  ]);
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("problems.read")) {
    return <p role="alert">{user ? tList("noAccess") : tList("unavailable")}</p>;
  }
  const token = session.data.accessToken;
  const get = <T,>(path: string) => getJsonAs<T>(path, token, tenant);
  const [problem, incidents, articles, notes, timeline, settings, incidentSettings, choices, format] = await Promise.all([
    get<Problem>(`/api/v1/problems/${id}`),
    get<ProblemIncident[]>(`/api/v1/problems/${id}/incidents`),
    get<ProblemArticle[]>(`/api/v1/problems/${id}/articles`),
    get<ProblemComment[]>(`/api/v1/problems/${id}/comments`),
    get<TimelineEntry[]>(`/api/v1/problems/${id}/timeline`),
    get<ProblemSettings>("/api/v1/settings/problems"),
    get<IncidentSettings>("/api/v1/settings/incidents"),
    loadDirectoryChoices(token, tenant, permissions),
    getDisplayFormat(),
  ]);
  if (!problem) notFound();
  const display = { locale, ...format };
  const csrfToken = session.data.csrfToken;
  const canEdit = permissions.includes("problems.edit") && problem.state !== "Closed";
  const canManage = permissions.includes("problems.manage");
  const reason = incidentSettings?.onHoldReasons.find((r) => r.key === problem.onHoldReason);

  // Task T3: working time, with its timer.
  const time = await loadRecordTime({ ticketId: problem.id, permissions: permissions, token, tenant, csrfToken: csrfToken, display });

  const chips = (
    <>
      <ProblemStageBadge stage={problem.stage} />
      <ProblemPriorityBadge priority={problem.priority} />
      {problem.knownError?.status === "Active" && <Badge tone="warn">{tKnownError("heading")} <span dir="ltr">{problem.knownError.number}</span></Badge>}
      <Badge>{t("openIncidents", { count: problem.openIncidentCount })}</Badge>
      {problem.sla.length > 0 && <SlaCell clocks={problem.sla} display={display} />}
      {time.chip}
    </>
  );
  const actions = (
    <>
      {/* Task H3: the change that fixes the problem, linked to it. */}
      {permissions.includes("changes.edit") && problem.state !== "Closed" && (
        <Link href={`/changes/new?problem=${encodeURIComponent(problem.number)}`} className={buttonClass("secondary", "sm")}>{t("raiseChange")}</Link>
      )}
    </>
  );

  const tabs: RecordTab[] = [
    {
      key: "details",
      label: tUi("details"),
      content: (
        <>
          <ProblemFacts key={problem.etag} problem={problem} categories={choices.categories} reasonName={reason ? inLanguage(reason.name, locale as Locale).value : null}
            canEdit={canEdit} csrfToken={csrfToken} display={display} />
          {problem.sla.length > 0 && <SlaClocks clocks={problem.sla} display={display} />}
        </>
      ),
    },
    {
      key: "analysis",
      label: tAnalysis("heading"),
      content: (
        <>
          <ProblemAnalysisEditor key={`analysis-${problem.etag}`} problemId={problem.id} etag={problem.etag}
            fiveWhys={problem.fiveWhys ?? { statement: null, steps: [], conclusion: null }} fishbone={problem.fishbone ?? { effect: null, causes: [] }}
            categories={settings?.fishboneCategories ?? []} canEdit={canEdit} csrfToken={csrfToken} />
          <KnownErrorEditor key={`ke-${problem.knownError?.etag ?? "none"}`} problemId={problem.id} knownError={problem.knownError} canEdit={canEdit} canManage={canManage}
            canWriteArticles={permissions.includes("knowledge.write")} csrfToken={csrfToken} />
        </>
      ),
    },
    {
      key: "notes",
      label: tNotes("heading"),
      count: notes?.length,
      content: <ProblemNotes problemId={problem.id} initial={notes ?? []} canWrite={canEdit} csrfToken={csrfToken} display={display} />,
    },
    {
      key: "related",
      label: tUi("related"),
      count: (incidents?.length ?? 0) + (articles?.length ?? 0),
      content: (
        <>
          <ProblemIncidents problemId={problem.id} initial={incidents ?? []} canEdit={canEdit} csrfToken={csrfToken} display={display} />
          <ProblemArticles problemId={problem.id} initial={articles ?? []} canEdit={canEdit} csrfToken={csrfToken} />
        </>
      ),
    },
    {
      key: "history",
      label: tUi("history"),
      content: <ProblemTimeline entries={timeline ?? []} display={display} />,
    },
    ...time.tabs,
  ];

  return (
    <article aria-labelledby="problem-heading" className="space-y-(--space-gap)" data-layout="wide">
      <RecordHeader client={{ kind: "ticket", id: problem.id }} headingId="problem-heading" backHref="/problems" backLabel={t("back")} number={problem.number} title={problem.title}
        chips={chips} actions={actions} />
      <RecordLayout labelledBy="problem-heading" sideLabel={tUi("side")}
        main={
          <>
            <ProblemWorkPanel key={`work-${problem.etag}`} problem={problem} reasons={incidentSettings?.onHoldReasons ?? []} groups={choices.groups ?? []}
              canAssign={canManage} csrfToken={csrfToken} />
            {time.timer}
            <RecordTabs label={tUi("tabs")} tabs={tabs} />
          </>
        }
        side={<TicketCiPanel ticketId={problem.id} kind="problems" canEdit={canEdit} canOpenItems={permissions.includes("cmdb.read")} csrfToken={csrfToken} />} />
    </article>
  );
}
