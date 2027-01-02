import type { ReactNode } from "react";
import { getTranslations } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { CalendarClock, ChevronLeft, Eye, FileSpreadsheet, FileText } from "lucide-react";
import { ExportPdfButton } from "@/components/ExportPdfButton";
import { PageHeader, buttonClass } from "@/components/ui";
import { apiSegment, dashboardsFor, nameIn, type ReportFilterValues, type ReportKind, type ReportName, type ReportScope } from "@/lib/reports";
import { ReportFilters } from "./ReportFilters";

/**
 * The frame of every dashboard (task F2): the menu of dashboards, what the person sees, the
 * filter, the exports (CSV, Excel, PDF) and "Schedule this report", then the dashboard itself.
 */
export async function ReportShell({ kind, locale, scope, filter, query, groups, csrfToken, children, showInterval = true, filters, showExports = true }: {
  kind: ReportKind;
  locale: string;
  scope: ReportScope;
  filter: ReportFilterValues;
  /** The API query of the filter. */
  query: string;
  groups: { id: string; name: ReportName }[];
  csrfToken: string;
  children: ReactNode;
  showInterval?: boolean;
  /** The report's own filter instead of the shared one (task T3: the client and month of a client service report). */
  filters?: ReactNode;
  /** False while there is nothing to export (no client chosen). */
  showExports?: boolean;
}) {
  const t = await getTranslations({ locale, namespace: "reports" });
  // The evidence report is never of one's own figures (task Q2).
  const own = scope.mode === "Own" && kind !== "Evidence";
  const title = own ? t("myPerformance.title") : t(`dashboards.${kind}.title`);
  const segment = apiSegment(kind);
  const table = (format: "csv" | "xlsx") => `/bff/api/v1/reports/${segment}/table?${new URLSearchParams([...new URLSearchParams(query), ["format", format], ...(kind === "Evidence" ? [["language", locale === "ar" ? "ar" : "en"]] : [])])}`;
  const scheduleQuery = new URLSearchParams({ report: kind, ...(filter.types.length ? { types: filter.types.join(",") } : {}), ...(filter.groups.length ? { groups: filter.groups.join(",") } : {}), ...(filter.client && !["own", "all"].includes(filter.client) ? { client: filter.client } : {}) });

  const scopeText = kind === "Evidence" ? t("evidence.scope") : scope.mode === "Groups" ? t("scope.Groups", { groups: scope.groups.map((g) => nameIn(g.name, locale)).join(locale === "ar" ? "، " : ", ") }) : t(`scope.${scope.mode}`);

  return (
    <section aria-labelledby="report-heading" className="space-y-(--space-gap)">
      {kind !== "Overview" && (
        <Link href="/reports" className="inline-flex items-center gap-1 text-sm font-semibold text-brand underline-offset-4 hover:underline">
          <ChevronLeft aria-hidden="true" className="size-4 rtl:rotate-180" />
          {t("back")}
        </Link>
      )}
      <PageHeader
        titleId="report-heading"
        title={title}
        description={own ? t("myPerformance.intro") : t(`dashboards.${kind}.description`)}
        meta={<span className="inline-flex items-center gap-1.5 text-sm text-ink-muted" data-testid="report-scope"><Eye aria-hidden="true" className="size-4" />{scopeText}</span>}
        actions={showExports &&
          <div className="flex flex-wrap items-center gap-2" role="group" aria-label={t("actions.label")}>
            <a href={table("csv")} className={buttonClass("secondary", "sm")} data-testid="report-csv"><FileText aria-hidden="true" className="size-4" />{t("actions.csv")}</a>
            <a href={table("xlsx")} className={buttonClass("secondary", "sm")} data-testid="report-xlsx"><FileSpreadsheet aria-hidden="true" className="size-4" />{t("actions.xlsx")}</a>
            <ExportPdfButton path={`/reports/${segment}`} query={query} csrfToken={csrfToken} />
            {scope.canSchedule && (
              <Link href={`/reports/schedules/new?${scheduleQuery}`} className={buttonClass("primary", "sm")} data-testid="report-schedule">
                <CalendarClock aria-hidden="true" className="size-4" />
                {t("actions.schedule")}
              </Link>
            )}
          </div>
        }
      />
      {!own && (
        <nav aria-label={t("menuLabel")} className="overflow-x-auto border-b border-line">
          <ul className="flex min-w-max gap-1 text-sm font-semibold">
            {scope.types.length > 0 && <li><Link href="/reports" aria-current={kind === "Overview" ? "page" : undefined} className={pill(kind === "Overview")}>{t("dashboards.Overview.title")}</Link></li>}
            {dashboardsFor(scope).map((d) => (
              <li key={d.slug}>
                <Link href={`/reports/${d.slug}`} aria-current={kind === d.kind ? "page" : undefined} className={pill(kind === d.kind)}>{t(`dashboards.${d.kind}.title`)}</Link>
              </li>
            ))}
            {scope.canSchedule && <li><Link href="/reports/schedules" className={pill(false)}>{t("schedules.title")}</Link></li>}
          </ul>
        </nav>
      )}
      {filters ?? <ReportFilters values={filter} types={scope.types} groups={own ? [] : groups} showInterval={showInterval} />}
      {children}
    </section>
  );
}

/** A dashboard tab of the menu: the current one underlined in the brand colour and bold, not by colour alone. */
function pill(current: boolean): string {
  return `-mb-px block border-b-2 px-3 py-2 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand ${current ? "border-brand text-brand" : "border-transparent text-ink-muted hover:border-line hover:text-ink"}`;
}
