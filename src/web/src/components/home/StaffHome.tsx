import { ClientChip } from "@/components/clients/ClientChip";
import { getTranslations } from "next-intl/server";
import { StateBadge } from "@/components/incidents/StateBadge";
import { SlaCell } from "@/components/sla/SlaClocks";
import { DataTable, EmptyState, PageHeader, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs, type CurrentUser } from "@/lib/api";
import type { RequestTask, ServiceRequestPage } from "@/lib/catalog";
import { textOf } from "@/lib/directory";
import { formatDateTime, formatNumber, type DateDisplayOptions } from "@/lib/format";
import type { HomeKind } from "@/lib/home";
import type { Bilingual, Incident, IncidentPage, Locale } from "@/lib/incidents";
import type { Page } from "@/lib/integrations";
import type { McpAction } from "@/lib/mcp";
import type { CobrowseSession } from "@/lib/cobrowse";
import { EvidenceCard } from "./EvidenceCard";
import type { AgentsReport } from "@/lib/reports";
import type { WellbeingGroupSummary, WellbeingSettings } from "@/lib/wellbeing";
import type { ApprovalPage } from "@/lib/workflows";
import { FigureTile, HomeSection, HomeSwitch } from "./HomeParts";

interface Context {
  user: CurrentUser;
  token: string;
  tenant: string;
  locale: string;
  display: DateDisplayOptions;
  homes: HomeKind[];
}

const incidentsPath = (query: Record<string, string>) => `/incidents?${new URLSearchParams(query)}`;

/** A short list of incidents: number, title, state and the most urgent SLA clock. */
function IncidentList({ incidents, display, empty, testId }: { incidents: Incident[]; display: DateDisplayOptions; empty: string; testId: string }) {
  if (incidents.length === 0) return <p className="text-sm text-ink-muted" data-testid={`${testId}-empty`}>{empty}</p>;
  return (
    <ul className="divide-y divide-line" data-testid={testId}>
      {incidents.map((i) => (
        <li key={i.id} className="flex flex-wrap items-center justify-between gap-2 py-(--space-row)">
          <span className="min-w-0 space-y-0.5">
            <Link href={`/workspace/${i.id}`} className="block font-semibold text-brand underline-offset-4 hover:underline">
              <span dir="ltr" className="font-mono text-sm">{i.number}</span> <span dir="auto">{i.title}</span>
<ClientChip kind="ticket" id={i.id} />
            </Link>
            <span className="flex flex-wrap items-center gap-2 text-xs"><StateBadge state={i.state} /></span>
          </span>
          <SlaCell clocks={i.sla} display={display} />
        </li>
      ))}
    </ul>
  );
}

/** The person's pending approvals, newest first. */
function ApprovalList({ page, display, empty, locale }: { page: ApprovalPage | null; display: DateDisplayOptions; empty: string; locale: string }) {
  const items = page?.items ?? [];
  if (items.length === 0) return <p className="text-sm text-ink-muted">{empty}</p>;
  return (
    <ul className="divide-y divide-line" data-testid="home-approvals-list">
      {items.map((a) => (
        <li key={a.id} className="space-y-0.5 py-(--space-row)">
          <Link href={`/approvals/${a.id}`} className="block font-semibold text-brand underline-offset-4 hover:underline">
            <span dir="ltr" className="font-mono text-sm">{a.ticket.number}</span> <span dir="auto">{a.ticket.title}</span>
          </Link>
          <span className="block text-xs text-ink-muted">
            <span dir="auto">{textOf(a.levelName, locale as Locale)}</span> · {formatDateTime(new Date(a.createdAt), display)}
          </span>
        </li>
      ))}
    </ul>
  );
}

/** Unassigned work waiting in each of the person's groups (incidents and, with requests.read, service requests). */
async function QueueTable({ ctx, groups, title }: { ctx: Context; groups: { id: string; name: Bilingual }[]; title: string }) {
  const t = await getTranslations({ locale: ctx.locale, namespace: "home" });
  const get = <T,>(path: string) => getJsonAs<T>(path, ctx.token, ctx.tenant);
  const requests = ctx.user.permissions.includes("requests.read");
  const rows = await Promise.all(groups.map(async (g) => {
    const [incidents, atRisk, reqs] = await Promise.all([
      get<IncidentPage>(`/api/v1/incidents?group=${g.id}&assignee=none&open=true&pageSize=1`),
      get<IncidentPage>(`/api/v1/incidents?group=${g.id}&sla=atRisk&open=true&pageSize=1`),
      requests ? get<ServiceRequestPage>(`/api/v1/service-requests?group=${g.id}&assignee=none&open=true&pageSize=1`) : Promise.resolve(null),
    ]);
    return { id: g.id, name: textOf(g.name, ctx.locale as Locale), incidents: incidents?.totalCount ?? null, atRisk: atRisk?.totalCount ?? null, requests: reqs?.totalCount ?? null };
  }));
  const n = (v: number | null) => (v === null ? "—" : formatNumber(v, ctx.display.locale, ctx.display.digits));
  return (
    <DataTable
      caption={title}
      captionHidden
      columns={[
        { key: "group", header: t("queues.group"), cell: (r) => <span dir="auto">{r.name}</span> },
        { key: "incidents", header: t("queues.incidents"), align: "end", cell: (r) => <Link href={incidentsPath({ group: r.id, assignee: "none", open: "true" })} className="font-semibold text-brand underline-offset-4 hover:underline">{n(r.incidents)}</Link> },
        { key: "atRisk", header: t("queues.atRisk"), align: "end", cell: (r) => <Link href={incidentsPath({ group: r.id, sla: "atRisk", open: "true", sort: "due" })} className="font-semibold text-brand underline-offset-4 hover:underline">{n(r.atRisk)}</Link> },
        ...(requests ? [{ key: "requests", header: t("queues.requests"), align: "end" as const, cell: (r: (typeof rows)[number]) => n(r.requests) }] : []),
      ]}
      rows={rows}
      rowKey={(r) => r.id}
    />
  );
}

/**
 * The agent's home (UI-4, task U2): figures for their work, queues and SLA alerts, the incidents
 * assigned to them by the soonest SLA, their requests and tasks, their groups' queues, the SLA
 * alerts of their groups and their approvals. Everything links to the lists behind it.
 */
export async function AgentHome(ctx: Context) {
  const t = await getTranslations({ locale: ctx.locale, namespace: "home" });
  const get = <T,>(path: string) => getJsonAs<T>(path, ctx.token, ctx.tenant);
  const has = (p: string) => ctx.user.permissions.includes(p);
  const incidents = has("incidents.read");
  const requests = has("requests.read");
  const [mine, queue, atRisk, breached, myRequests, tasks, approvals, cobrowse, runbookRuns] = await Promise.all([
    incidents ? get<IncidentPage>("/api/v1/incidents?assignee=me&open=true&sort=due&pageSize=6") : null,
    incidents ? get<IncidentPage>("/api/v1/incidents?group=mine&assignee=none&open=true&pageSize=1") : null,
    incidents ? get<IncidentPage>("/api/v1/incidents?group=mine&sla=atRisk&open=true&sort=due&pageSize=5") : null,
    incidents ? get<IncidentPage>("/api/v1/incidents?group=mine&sla=breached&open=true&sort=due&pageSize=5") : null,
    requests ? get<ServiceRequestPage>("/api/v1/service-requests?assignee=me&open=true&pageSize=5") : null,
    requests ? get<{ items: RequestTask[] }>("/api/v1/request-tasks?assignee=me&pageSize=5") : null,
    get<ApprovalPage>("/api/v1/approvals?state=Pending&pageSize=5"),
    // Task S2: the agent's co-browse sessions that wait for the requester or run now.
    has("cobrowse.use") ? get<CobrowseSession[]>("/api/v1/cobrowse/sessions?open=true") : null,
    // Task R2: runs of runbooks that wait for this person.
    has("runbooks.run") ? get<Page<McpAction>>("/api/v1/ai/approvals?kind=runbook&pageSize=1") : null,
  ]);
  const myCobrowse = (cobrowse ?? []).filter((s) => s.agentId === ctx.user.id);
  const name = ctx.user.displayName ?? "";
  const groups = ctx.user.groups ?? [];

  return (
    <div className="space-y-(--space-gap)" data-testid="agent-home">
      <PageHeader title={name ? t("agent.titleNamed", { name }) : t("agent.title")} description={t("agent.intro")}
        actions={<><HomeSwitch homes={ctx.homes} current="agent" />{incidents && <Link href="/workspace" className={buttonClass("primary")}>{t("openWorkspace")}</Link>}</>} />
      <div className="grid gap-(--space-gap) sm:grid-cols-2 xl:grid-cols-5">
        {incidents && <FigureTile testId="tile-mine" label={t("figures.mine")} value={mine?.totalCount ?? null} href={incidentsPath({ assignee: "me", open: "true", sort: "due" })} display={ctx.display} />}
        {incidents && <FigureTile testId="tile-queue" label={t("figures.queue")} value={queue?.totalCount ?? null} href={incidentsPath({ group: "mine", assignee: "none", open: "true" })} display={ctx.display} />}
        {incidents && <FigureTile testId="tile-at-risk" label={t("figures.atRisk")} value={atRisk?.totalCount ?? null} tone="warn" href={incidentsPath({ group: "mine", sla: "atRisk", open: "true", sort: "due" })} display={ctx.display} />}
        {incidents && <FigureTile testId="tile-breached" label={t("figures.breached")} value={breached?.totalCount ?? null} tone="bad" href={incidentsPath({ group: "mine", sla: "breached", open: "true", sort: "due" })} display={ctx.display} />}
        <FigureTile testId="tile-approvals" label={t("figures.approvals")} value={approvals?.totalCount ?? null} href="/approvals" display={ctx.display} />
        {(runbookRuns?.totalCount ?? 0) > 0 && <FigureTile testId="tile-runbooks" label={t("figures.runbooks")} value={runbookRuns!.totalCount} tone="warn" href="/ai-approvals" display={ctx.display} />}
      </div>
      <div className="grid gap-(--space-gap) lg:grid-cols-2">
        {incidents && (
          <HomeSection id="home-my-work" title={t("agent.myWork")} allHref={incidentsPath({ assignee: "me", open: "true", sort: "due" })} allLabel={t("seeAll")}>
            <IncidentList incidents={mine?.items ?? []} display={ctx.display} empty={t("agent.noWork")} testId="home-my-incidents" />
            {myRequests && myRequests.items.length > 0 && (
              <>
                <h3 className="pt-2 text-sm font-semibold text-ink-muted">{t("agent.myRequests")}</h3>
                <ul className="divide-y divide-line">
                  {myRequests.items.map((r) => (
                    <li key={r.id} className="flex flex-wrap items-center justify-between gap-2 py-(--space-row)">
                      <Link href={`/requests/${r.id}`} className="font-semibold text-brand underline-offset-4 hover:underline">
                        <span dir="ltr" className="font-mono text-sm">{r.number}</span> <span dir="auto">{r.title}</span>
                      </Link>
                      <StateBadge state={r.state} />
                    </li>
                  ))}
                </ul>
              </>
            )}
            {tasks && tasks.items.length > 0 && (
              <p className="pt-2 text-sm"><Link href="/tasks" className="font-semibold text-brand underline-offset-4 hover:underline">{t("agent.tasks", { count: tasks.items.length })}</Link></p>
            )}
          </HomeSection>
        )}
        {incidents && (
          <HomeSection id="home-sla" title={t("sla.title")} allHref={incidentsPath({ group: "mine", sla: "atRisk", open: "true", sort: "due" })} allLabel={t("seeAll")}>
            <IncidentList incidents={[...(breached?.items ?? []), ...(atRisk?.items ?? [])].slice(0, 6)} display={ctx.display} empty={t("sla.none")} testId="home-sla-list" />
          </HomeSection>
        )}
        {incidents && groups.length > 0 && (
          <HomeSection id="home-queues" title={t("queues.title")}>
            <QueueTable ctx={ctx} groups={groups} title={t("queues.title")} />
          </HomeSection>
        )}
        <HomeSection id="home-approvals" title={t("approvals.title")} allHref="/approvals" allLabel={t("seeAll")}>
          <ApprovalList page={approvals} display={ctx.display} empty={t("approvals.none")} locale={ctx.locale} />
        </HomeSection>
        {has("evidence.read") && <EvidenceCard token={ctx.token} tenant={ctx.tenant} locale={ctx.locale} display={ctx.display} />}
        {myCobrowse.length > 0 && (
          <HomeSection id="home-cobrowse" title={t("cobrowse.title")} allHref="/cobrowse" allLabel={t("seeAll")}>
            <ul className="divide-y divide-line" data-testid="home-cobrowse-list">
              {myCobrowse.map((s) => (
                <li key={s.id} className="flex flex-wrap items-center justify-between gap-2 py-(--space-row)">
                  <Link href={`/cobrowse/${s.id}`} className="font-semibold text-brand underline-offset-4 hover:underline"><bdi>{s.requesterName}</bdi></Link>
                  <span className="text-sm text-ink-muted">{s.state === "Active" ? t("cobrowse.active") : t("cobrowse.waiting")}</span>
                </li>
              ))}
            </ul>
          </HomeSection>
        )}
      </div>
    </div>
  );
}

/** The default period of the team load: the last 30 days, as the reports' own default. */
function lastDays(days: number): { from: string; to: string } {
  const to = new Date();
  const from = new Date(to.getTime() - days * 86_400_000);
  return { from: from.toISOString().slice(0, 10), to: to.toISOString().slice(0, 10) };
}

/**
 * The team lead's home (UI-4, task U2): the team's load from F2's agent figures and K4's
 * wellbeing totals, listed by name and never ranked (module 21); approvals waiting; breaches and
 * tickets at risk in the groups they lead; and those groups' queues.
 */
export async function TeamLeadHome(ctx: Context) {
  const t = await getTranslations({ locale: ctx.locale, namespace: "home" });
  const get = <T,>(path: string) => getJsonAs<T>(path, ctx.token, ctx.tenant);
  const has = (p: string) => ctx.user.permissions.includes(p);
  const led = (ctx.user.groups ?? []).filter((g) => g.isLead);
  const groups = led.length > 0 ? led : (ctx.user.groups ?? []);
  const period = lastDays(30);
  const reports = has("reports.read") || has("reports.all");
  const [open, unassigned, atRisk, breached, approvals, agents, wellbeingSettings, runbookRuns] = await Promise.all([
    get<IncidentPage>("/api/v1/incidents?group=mine&open=true&pageSize=1"),
    get<IncidentPage>("/api/v1/incidents?group=mine&assignee=none&open=true&pageSize=1"),
    get<IncidentPage>("/api/v1/incidents?group=mine&sla=atRisk&open=true&sort=due&pageSize=5"),
    get<IncidentPage>("/api/v1/incidents?group=mine&sla=breached&open=true&sort=due&pageSize=5"),
    get<ApprovalPage>("/api/v1/approvals?state=Pending&pageSize=5"),
    reports ? get<AgentsReport>(`/api/v1/reports/agents?${new URLSearchParams(period)}`) : Promise.resolve(null),
    has("wellbeing.read") ? get<WellbeingSettings>("/api/v1/wellbeing/settings") : Promise.resolve(null),
    has("runbooks.run") ? get<Page<McpAction>>("/api/v1/ai/approvals?kind=runbook&pageSize=1") : Promise.resolve(null),
  ]);
  const wellbeing = wellbeingSettings?.enabled ? await get<WellbeingGroupSummary[]>("/api/v1/wellbeing/groups") : null;
  // Module 21: by name only, never by a figure.
  const collator = new Intl.Collator(ctx.locale);
  const team = [...(agents?.agents ?? [])].sort((a, b) => collator.compare(a.name, b.name));
  const n = (v: number) => formatNumber(v, ctx.display.locale, ctx.display.digits);
  const name = ctx.user.displayName ?? "";

  return (
    <div className="space-y-(--space-gap)" data-testid="lead-home">
      <PageHeader title={name ? t("lead.titleNamed", { name }) : t("lead.title")} description={t("lead.intro")}
        actions={<><HomeSwitch homes={ctx.homes} current="lead" /><Link href="/workspace" className={buttonClass("primary")}>{t("openWorkspace")}</Link></>} />
      <div className="grid gap-(--space-gap) sm:grid-cols-2 xl:grid-cols-5">
        <FigureTile testId="tile-open" label={t("figures.teamOpen")} value={open?.totalCount ?? null} href={incidentsPath({ group: "mine", open: "true" })} display={ctx.display} />
        <FigureTile testId="tile-queue" label={t("figures.queue")} value={unassigned?.totalCount ?? null} href={incidentsPath({ group: "mine", assignee: "none", open: "true" })} display={ctx.display} />
        <FigureTile testId="tile-at-risk" label={t("figures.atRisk")} value={atRisk?.totalCount ?? null} tone="warn" href={incidentsPath({ group: "mine", sla: "atRisk", open: "true", sort: "due" })} display={ctx.display} />
        <FigureTile testId="tile-breached" label={t("figures.breached")} value={breached?.totalCount ?? null} tone="bad" href={incidentsPath({ group: "mine", sla: "breached", open: "true", sort: "due" })} display={ctx.display} />
        <FigureTile testId="tile-approvals" label={t("figures.approvalsWaiting")} value={approvals?.totalCount ?? null} href="/approvals" display={ctx.display} />
        {(runbookRuns?.totalCount ?? 0) > 0 && <FigureTile testId="tile-runbooks" label={t("figures.runbooks")} value={runbookRuns!.totalCount} tone="warn" href="/ai-approvals" display={ctx.display} />}
      </div>
      <div className="grid gap-(--space-gap) lg:grid-cols-2">
        <HomeSection id="home-team" title={t("lead.team")} allHref={reports ? "/reports/agents" : undefined} allLabel={t("lead.teamReport")} className="lg:col-span-2">
          <p className="text-sm text-ink-muted">{t("lead.notRanking")}</p>
          {wellbeing && wellbeing.length > 0 && (
            <ul className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3" data-testid="home-wellbeing">
              {wellbeing.map((g) => (
                <li key={g.id} className="rounded-control border border-line p-3">
                  <Link href="/wellbeing" className="font-semibold text-brand underline-offset-4 hover:underline" dir="auto">{textOf(g.name, ctx.locale as Locale)}</Link>
                  <dl className="mt-1 grid grid-cols-3 gap-2 text-sm">
                    <div><dt className="text-ink-muted">{t("lead.agents")}</dt><dd className="font-semibold">{n(g.totals.agents)}</dd></div>
                    <div><dt className="text-ink-muted">{t("lead.openAssigned")}</dt><dd className="font-semibold">{n(g.totals.openAssigned)}</dd></div>
                    <div><dt className="text-ink-muted">{t("lead.withAlerts")}</dt><dd className="font-semibold">{n(g.agentsWithAlerts)}</dd></div>
                  </dl>
                </li>
              ))}
            </ul>
          )}
          {team.length === 0 ? (
            <EmptyState title={reports ? t("lead.noTeam") : t("lead.noReports")} />
          ) : (
            <DataTable
              id="home-team"
              caption={t("lead.teamCaption")}
              columns={[
                { key: "name", header: t("lead.agent"), cell: (a) => <span dir="auto">{a.name}</span> },
                { key: "open", header: t("lead.openNow"), label: t("lead.openNow"), align: "end", cell: (a) => n(a.openNow) },
                { key: "assigned", header: t("lead.assigned"), label: t("lead.assigned"), align: "end", cell: (a) => n(a.assigned) },
                { key: "resolved", header: t("lead.resolved"), label: t("lead.resolved"), align: "end", cell: (a) => n(a.resolved) },
              ]}
              rows={team}
              rowKey={(a) => a.id}
            />
          )}
        </HomeSection>
        <HomeSection id="home-sla" title={t("sla.leadTitle")} allHref={incidentsPath({ group: "mine", sla: "breached", open: "true", sort: "due" })} allLabel={t("seeAll")}>
          <IncidentList incidents={[...(breached?.items ?? []), ...(atRisk?.items ?? [])].slice(0, 8)} display={ctx.display} empty={t("sla.none")} testId="home-sla-list" />
        </HomeSection>
        <HomeSection id="home-approvals" title={t("approvals.waitingTitle")} allHref="/approvals" allLabel={t("seeAll")}>
          <ApprovalList page={approvals} display={ctx.display} empty={t("approvals.none")} locale={ctx.locale} />
        </HomeSection>
        {groups.length > 0 && (
          <HomeSection id="home-queues" title={t("queues.leadTitle")} className="lg:col-span-2">
            <QueueTable ctx={ctx} groups={groups} title={t("queues.leadTitle")} />
          </HomeSection>
        )}
      </div>
    </div>
  );
}
