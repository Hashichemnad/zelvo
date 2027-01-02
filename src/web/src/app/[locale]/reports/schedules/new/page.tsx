import { getTranslations, setRequestLocale } from "next-intl/server";
import { ScheduleForm } from "@/components/reports/ScheduleForm";
import { newSchedule } from "@/components/reports/schedule-defaults";
import { loadFilterGroups, loadReportScope } from "@/lib/report-pages";
import { dashboardsFor, readFilter, type ReportKind } from "@/lib/reports";
import { requireSignedIn } from "@/lib/signed-in";
import { PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/reports/schedules/new">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "reports.schedules" });
  return { title: t("new") };
}

/** A new scheduled report, starting from a dashboard's filter when the person came from one. */
export default async function NewSchedulePage({ params, searchParams }: PageProps<"/[locale]/reports/schedules/new">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/reports/schedules/new`);
  const t = await getTranslations({ locale, namespace: "reports" });
  const scope = user ? await loadReportScope(session.data.accessToken, tenant) : null;
  if (scope === "forbidden" || scope === null || !scope.canSchedule || !user) {
    return <p role="alert" data-testid="reports-no-access">{t(scope === null ? "unavailable" : "schedules.noAccess")}</p>;
  }
  const search = await searchParams;
  const filter = readFilter(search);
  const kinds: ReportKind[] = ["Overview", ...dashboardsFor(scope).map((d) => d.kind)];
  const client = filter.client && filter.client !== "own" && filter.client !== "all" ? filter.client : "";
  const report = typeof search.report === "string" && (kinds as string[]).includes(search.report) ? (search.report as ReportKind) : "Overview";
  const groups = await loadFilterGroups(scope, user.permissions, session.data.accessToken, tenant);
  const me = { id: user.id, name: user.displayName ?? user.email ?? "" };
  return (
    <section aria-labelledby="schedule-heading" className="space-y-6">
      <PageHeader back={{ href: "/reports/schedules", label: t("schedules.back") }} titleId="schedule-heading" title={t("schedules.new")} description={t("schedules.formIntro")} />
      <ScheduleForm initial={newSchedule(me, report, filter.types, filter.groups, client)} kinds={kinds} types={scope.types} groups={groups}
        canChooseRecipients={scope.canManageSchedules} csrfToken={session.data.csrfToken} />
    </section>
  );
}
