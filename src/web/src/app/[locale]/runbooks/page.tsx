import { getTranslations, setRequestLocale } from "next-intl/server";
import { Localized } from "@/components/directory/common";
import { RiskBadge, RunStatusBadge } from "@/components/runbooks/common";
import { Badge, DataTable, EmptyState, FilterInput, FilterPanel, FilterSelect, PageHeader, Pagination, SegmentNav, buttonClass, type Column } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { activeCount, listHref, readListQuery } from "@/lib/list-query";
import { canSeeRunbooks, risks, type Paged, type RunbookSummary } from "@/lib/runbooks";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/runbooks">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "runbooks" });
  return { title: t("title") };
}

const filterKeys = ["q", "risk", "active"] as const;

/** Operations → Runbooks (module 29, task R1): the list with each runbook's risk, draft and last run. */
export default async function RunbooksPage({ params, searchParams }: PageProps<"/[locale]/runbooks">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/runbooks`);
  const t = await getTranslations({ locale, namespace: "runbooks" });
  const permissions = user?.permissions ?? [];
  if (!canSeeRunbooks(permissions)) {
    return (
      <section className="space-y-4">
        <PageHeader title={t("title")} />
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const query = readListQuery(await searchParams, [...filterKeys, "page"], 100);
  if (query.risk && !(risks as readonly string[]).includes(query.risk)) delete query.risk;
  if (query.active && !["true", "false"].includes(query.active)) delete query.active;
  if (query.page && !/^[1-9]\d{0,3}$/.test(query.page)) delete query.page;
  const [page, format] = await Promise.all([
    getJsonAs<Paged<RunbookSummary>>(`/api/v1/runbooks?${new URLSearchParams({ ...query, pageSize: "25" })}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const display = { locale, ...format };
  const columns: Column<RunbookSummary>[] = [
    { key: "number", header: t("number"), cell: (r) => <Link href={`/runbooks/${r.id}`} className="font-semibold text-brand underline-offset-4 hover:underline"><bdi dir="ltr" className="whitespace-nowrap">{r.number}</bdi></Link> },
    { key: "name", header: t("name"), cell: (r) => <Link href={`/runbooks/${r.id}`} className="font-semibold text-brand underline-offset-4 hover:underline"><Localized text={r.name} locale={locale as Locale} /></Link> },
    { key: "risk", header: t("riskLevel"), label: t("riskLevel"), cell: (r) => <RiskBadge risk={r.risk} /> },
    { key: "changes", header: t("changesSystems"), label: t("changesSystems"), hideOnPhone: true, cell: (r) => (r.changesSystems ? t("yes") : t("no")) },
    { key: "state", header: t("status"), label: t("status"), cell: (r) => <span className="flex flex-wrap gap-1"><Badge tone={r.active ? "ok" : "neutral"}>{t(r.active ? "on" : "off")}</Badge>{r.draftVersion && <Badge tone="brand">{t("draftVersion", { number: r.draftVersion })}</Badge>}</span> },
    {
      key: "last", header: t("lastRun"), label: t("lastRun"), hideOnPhone: true,
      cell: (r) => (r.lastRunId && r.lastRunStatus && r.lastRunAt ? <span className="flex flex-wrap items-center gap-2"><RunStatusBadge status={r.lastRunStatus} /><Link href={`/runbooks/runs/${r.lastRunId}`} className="text-brand underline">{formatDateTime(new Date(r.lastRunAt), display)}</Link></span> : "—"),
    },
  ];

  return (
    <section aria-labelledby="runbooks-heading" className="space-y-(--space-gap)">
      <PageHeader title={t("title")} titleId="runbooks-heading" description={t("intro")}
        actions={permissions.includes("runbooks.manage") && <Link href="/runbooks/new" className={buttonClass("primary")}>{t("new")}</Link>} />
      <SegmentNav label={t("title")} items={[
        { key: "runbooks", label: t("title"), href: "/runbooks", current: true },
        { key: "runs", label: t("runs"), href: "/runbooks/runs", current: false },
      ]} />
      <FilterPanel label={t("filters")} active={activeCount(query, filterKeys)} clearHref="/runbooks">
        <FilterInput label={t("search")} name="q" value={query.q} maxLength={100} />
        <FilterSelect label={t("riskLevel")} name="risk" value={query.risk}>
          <option value="">{t("any")}</option>
          {risks.map((r) => <option key={r} value={r}>{t(`risk.${r}`)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("status")} name="active" value={query.active}>
          <option value="">{t("any")}</option>
          <option value="true">{t("on")}</option>
          <option value="false">{t("off")}</option>
        </FilterSelect>
      </FilterPanel>
      {!page ? <p role="alert">{t("unavailable")}</p> : page.items.length === 0 ? <EmptyState title={t("empty")} /> : (
        <>
          <DataTable id="runbooks" caption={t("title")} captionHidden columns={columns} rows={page.items} rowKey={(r) => r.id} rowTestId={() => "runbook-row"}
            toolbar={<span role="status">{t("count", { count: page.totalCount })}</span>} />
          <Pagination page={page.page} pageSize={page.pageSize} totalCount={page.totalCount} href={(n) => listHref("/runbooks", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
