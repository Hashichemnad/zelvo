import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { AgentsView, BacklogView, ExperienceView, HappinessView, ImprovementView, SlaView, VolumesView } from "@/components/reports/DashboardViews";
import { BillingFilter } from "@/components/reports/BillingFilter";
import { BillingView } from "@/components/reports/BillingView";
import { EvidenceFilter } from "@/components/reports/EvidenceFilter";
import { EvidenceView } from "@/components/reports/EvidenceView";
import { ReportShell } from "@/components/reports/ReportShell";
import { redirect } from "@/i18n/navigation";
import { chosenClient, getJsonAs } from "@/lib/api";
import { isClientChoice, ownClient } from "@/lib/clients";
import { getDisplayFormat } from "@/lib/display";
import { recentQuarters, type EvidenceReport } from "@/lib/evidence";
import { loadFilterGroups, loadReportScope } from "@/lib/report-pages";
import {
  apiSegment, dashboardOf, filterQuery, readFilter, type AgentsReport, type BacklogReport, type HappinessReport, type ImprovementReport, type SlaReport,
  type ReportFilterValues, type ReportScope, type VolumesReport,
} from "@/lib/reports";
import { requireSignedIn } from "@/lib/signed-in";
import type { ExperienceReport } from "@/lib/surveys";
import { lastMonth, monthStart, recentMonths, todayIn, type BillingReport } from "@/lib/time";

export async function generateMetadata({ params }: PageProps<"/[locale]/reports/[kind]">) {
  const { locale, kind } = await params;
  const dashboard = dashboardOf(kind);
  const t = await getTranslations({ locale, namespace: "reports" });
  return { title: dashboard ? t(`dashboards.${dashboard.kind}.title`) : t("title") };
}

/**
 * One dashboard of module 10 (task F2): volumes, backlog, SLA compliance, agent performance or
 * happiness, with its filter and exports. People who see only their own figures go to "My
 * performance" instead.
 */
export default async function DashboardPage({ params, searchParams }: PageProps<"/[locale]/reports/[kind]">) {
  const { locale, kind } = await params;
  const dashboard = dashboardOf(kind);
  if (!dashboard) notFound();
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/reports/${kind}`);
  const t = await getTranslations({ locale, namespace: "reports" });
  const token = session.data.accessToken;
  const scope = user ? await loadReportScope(token, tenant) : null;
  if (scope === "forbidden" || scope === null) {
    return <p role="alert" data-testid="reports-no-access">{t(scope === "forbidden" ? "noAccess" : "unavailable")}</p>;
  }
  if (dashboard.kind === "Evidence") {
    return <Evidence locale={locale} scope={scope} filter={readFilter(await searchParams)} token={token} tenant={tenant} csrfToken={session.data.csrfToken} canVerify={user?.permissions.includes("audit.read") ?? false} />;
  }
  if (scope.mode === "Own") {
    redirect({ href: "/reports", locale });
  }
  if (dashboard.kind === "Billing") {
    return <ClientReport locale={locale} scope={scope} filter={readFilter(await searchParams)} token={token} tenant={tenant} csrfToken={session.data.csrfToken} ownClientId={user?.clientId ?? null} />;
  }
  const filter = readFilter(await searchParams);
  const query = filterQuery(filter);
  const path = `/api/v1/reports/${apiSegment(dashboard.kind)}?${query}`;
  const [report, groups, format] = await Promise.all([
    getJsonAs<unknown>(path, token, tenant),
    loadFilterGroups(scope, user?.permissions ?? [], token, tenant),
    getDisplayFormat(),
  ]);
  const display = { locale, calendar: format.calendar, digits: format.digits };
  let body;
  if (!report) body = <p role="alert">{t("unavailableFilter")}</p>;
  else if (dashboard.kind === "Volumes") body = <VolumesView report={report as VolumesReport} display={display} />;
  else if (dashboard.kind === "Backlog") body = <BacklogView report={report as BacklogReport} display={display} />;
  else if (dashboard.kind === "Sla") body = <SlaView report={report as SlaReport} display={display} />;
  else if (dashboard.kind === "Agents") body = <AgentsView report={report as AgentsReport} display={display} />;
  else if (dashboard.kind === "Experience") body = <ExperienceView report={report as ExperienceReport} display={display} />;
  else if (dashboard.kind === "Improvement") body = <ImprovementView report={report as ImprovementReport} display={display} />;
  else body = <HappinessView report={report as HappinessReport} display={display} />;
  return (
    <ReportShell kind={dashboard.kind} locale={locale} scope={scope} filter={filter} query={query} groups={groups} csrfToken={session.data.csrfToken}
      showInterval={dashboard.kind !== "Agents"}>
      {body}
    </ReportShell>
  );
}

/**
 * A client's service report of one month (task T3): the client of the filter, else the one the
 * person is working for; people of a client see their own.
 */
async function ClientReport({ locale, scope, filter, token, tenant, csrfToken, ownClientId }: {
  locale: string;
  scope: ReportScope;
  filter: ReportFilterValues;
  token: string;
  tenant: string;
  csrfToken: string;
  ownClientId: string | null;
}) {
  const t = await getTranslations({ locale, namespace: "reports" });
  if (!scope.canReadBilling) return <p role="alert" data-testid="reports-no-access">{t("billing.noAccess")}</p>;
  const [format, working] = await Promise.all([getDisplayFormat(), chosenClient()]);
  const today = todayIn(format.timeZone);
  const months = recentMonths(today);
  const month = months.includes(filter.from.slice(0, 7)) ? filter.from.slice(0, 7) : lastMonth(today);
  const client = ownClientId ?? [filter.client, working].find((c) => isClientChoice(c) && c !== ownClient) ?? null;
  // Only what the report takes: the client and the month.
  const values: ReportFilterValues = { from: monthStart(month), to: "", types: [], groups: [], interval: "", ...(client ? { client } : {}) };
  const query = filterQuery(values);
  const report = client ? await getJsonAs<BillingReport>(`/api/v1/reports/billing?${query}`, token, tenant) : null;
  return (
    <ReportShell kind="Billing" locale={locale} scope={scope} filter={values} query={query} groups={[]} csrfToken={csrfToken} showExports={report !== null}
      filters={<BillingFilter key={`${client}:${month}`} client={client} month={month} months={months} chooseClient={ownClientId === null} display={{ locale, digits: format.digits }} />}>
      {!client ? <p role="status">{t("billing.chooseClient")}</p>
        : !report ? <p role="alert">{t("unavailable")}</p>
          : <BillingView report={report} display={{ locale, calendar: format.calendar, digits: format.digits }} />}
    </ReportShell>
  );
}

/** The ISO/IEC 20000-1 evidence of a quarter (task Q2): the last complete one unless another is chosen; for one client when chosen. */
async function Evidence({ locale, scope, filter, token, tenant, csrfToken, canVerify }: {
  locale: string;
  scope: ReportScope;
  filter: ReportFilterValues;
  token: string;
  tenant: string;
  csrfToken: string;
  canVerify: boolean;
}) {
  const t = await getTranslations({ locale, namespace: "reports" });
  if (!scope.canReadEvidence) return <p role="alert" data-testid="reports-no-access">{t("evidence.noAccess")}</p>;
  const [format, working] = await Promise.all([getDisplayFormat(), chosenClient()]);
  const quarters = recentQuarters(todayIn(format.timeZone));
  const period = filter.from && filter.to ? filter : quarters[1]!;
  const client = filter.client ?? (isClientChoice(working) ? working : undefined);
  const values: ReportFilterValues = { from: period.from, to: period.to, types: [], groups: [], interval: "", ...(client ? { client } : {}) };
  const query = filterQuery(values);
  const report = await getJsonAs<EvidenceReport>(`/api/v1/reports/evidence?${query}`, token, tenant);
  const display = { locale, calendar: format.calendar, digits: format.digits, timeZone: format.timeZone };
  return (
    <ReportShell kind="Evidence" locale={locale} scope={scope} filter={values} query={query} groups={[]} csrfToken={csrfToken} showExports={report !== null}
      filters={<EvidenceFilter key={query} from={values.from} to={values.to} client={client === "all" ? "" : client ?? ""} quarters={quarters} display={{ locale, calendar: format.calendar, digits: format.digits }} />}>
      {report ? <EvidenceView report={report} display={display} canVerify={canVerify} /> : <p role="alert">{t("unavailableFilter")}</p>}
    </ReportShell>
  );
}
