import { getTranslations, setRequestLocale } from "next-intl/server";
import { RunTable } from "@/components/runbooks/RunbookTables";
import { EmptyState, FilterCheck, FilterPanel, FilterSelect, PageHeader, Pagination, SegmentNav } from "@/components/ui";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { activeCount, listHref, readListQuery } from "@/lib/list-query";
import { canSeeRunbooks, runStatuses, type Paged, type RunSummary } from "@/lib/runbooks";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/runbooks/runs">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "runbooks" });
  return { title: t("runs") };
}

const filterKeys = ["status", "open", "dryRun"] as const;

/** Every run of every runbook, newest first (module 29, task R1). */
export default async function RunbookRunsPage({ params, searchParams }: PageProps<"/[locale]/runbooks/runs">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/runbooks/runs`);
  const t = await getTranslations({ locale, namespace: "runbooks" });
  if (!canSeeRunbooks(user?.permissions ?? [])) {
    return (
      <section className="space-y-4">
        <PageHeader title={t("runs")} />
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const query = readListQuery(await searchParams, [...filterKeys, "page"], 40);
  if (query.status && !(runStatuses as string[]).includes(query.status)) delete query.status;
  if (query.open && query.open !== "true") delete query.open;
  if (query.dryRun && !["true", "false"].includes(query.dryRun)) delete query.dryRun;
  if (query.page && !/^[1-9]\d{0,3}$/.test(query.page)) delete query.page;
  const [page, format] = await Promise.all([
    getJsonAs<Paged<RunSummary>>(`/api/v1/runbook-runs?${new URLSearchParams({ ...query, pageSize: "25" })}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  return (
    <section aria-labelledby="runs-heading" className="space-y-(--space-gap)">
      <PageHeader title={t("runs")} titleId="runs-heading" description={t("runsIntro")} />
      <SegmentNav label={t("title")} items={[
        { key: "runbooks", label: t("title"), href: "/runbooks", current: false },
        { key: "runs", label: t("runs"), href: "/runbooks/runs", current: true },
      ]} />
      <FilterPanel label={t("filters")} active={activeCount(query, filterKeys)} clearHref="/runbooks/runs">
        <FilterSelect label={t("status")} name="status" value={query.status}>
          <option value="">{t("any")}</option>
          {runStatuses.map((s) => <option key={s} value={s}>{t(`runStatus.${s}`)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("kind")} name="dryRun" value={query.dryRun}>
          <option value="">{t("any")}</option>
          <option value="false">{t("realRuns")}</option>
          <option value="true">{t("dryRuns")}</option>
        </FilterSelect>
        <FilterCheck label={t("openOnly")} name="open" checked={query.open === "true"} />
      </FilterPanel>
      {!page ? <p role="alert">{t("unavailable")}</p> : page.items.length === 0 ? <EmptyState title={t("noRuns")} /> : (
        <>
          <RunTable runs={page.items} display={{ locale, ...format }} />
          <Pagination page={page.page} pageSize={page.pageSize} totalCount={page.totalCount} href={(n) => listHref("/runbooks/runs", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
