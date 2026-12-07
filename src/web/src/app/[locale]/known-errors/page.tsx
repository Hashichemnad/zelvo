import { getTranslations, setRequestLocale } from "next-intl/server";
import { Badge, DataTable, EmptyState, FilterInput, FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass, type Column } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { inLanguage, type Locale } from "@/lib/incidents";
import { activeCount, listHref, readListQuery } from "@/lib/list-query";
import type { KnownError } from "@/lib/problems";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/known-errors">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "problems.knownErrors" });
  return { title: t("title") };
}

const filterKeys = ["q", "status"] as const;

/**
 * The known error database (task H1, problems.read): search in both languages and the status
 * (task U2: on the list pattern; its API has no sort order, so the columns do not sort).
 */
export default async function KnownErrorsPage({ params, searchParams }: PageProps<"/[locale]/known-errors">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/known-errors`);
  const [t, tList] = await Promise.all([getTranslations({ locale, namespace: "problems.knownErrors" }), getTranslations({ locale, namespace: "problems.list" })]);
  if (!(user?.permissions ?? []).includes("problems.read")) {
    return <p role="alert">{user ? tList("noAccess") : tList("unavailable")}</p>;
  }
  const query = readListQuery(await searchParams, [...filterKeys, "page"], 200);
  if (query.status && !["Active", "Retired"].includes(query.status)) delete query.status;
  if (query.page && !/^[1-9]\d{0,3}$/.test(query.page)) delete query.page;
  const errors = await getJsonAs<{ items: KnownError[]; page: number; pageSize: number; totalCount: number }>(
    `/api/v1/known-errors?${new URLSearchParams({ ...query, pageSize: "25" })}`, session.data.accessToken, tenant);
  const l = locale as Locale;

  const columns: Column<KnownError>[] = [
    { key: "number", header: tList("number"), label: tList("number"), cell: (e) => <span className="font-mono" dir="ltr">{e.number}</span> },
    {
      key: "title", header: tList("titleColumn"), label: tList("titleColumn"),
      cell: (e) => { const title = inLanguage(e.title, l); return <span lang={title.lang} dir={title.dir}>{title.value}</span>; },
    },
    { key: "status", header: t("status"), label: t("status"), cell: (e) => <Badge tone={e.status === "Active" ? "ok" : "neutral"}>{t(`statuses.${e.status}`)}</Badge> },
    {
      key: "problem", header: t("problem"), label: t("problem"),
      cell: (e) => <Link href={`/problems/${e.problemId}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{e.problemNumber}</Link>,
    },
  ];

  return (
    <section aria-labelledby="ke-heading" className="space-y-(--space-gap)">
      <PageHeader
        title={<span id="ke-heading">{t("title")}</span>}
        description={t("intro")}
        actions={<Link href="/problems" className={buttonClass("secondary")}>{tList("title")}</Link>}
      />
      <FilterPanel label={t("filters")} active={activeCount(query, filterKeys)} clearHref="/known-errors">
        <FilterInput label={t("search")} name="q" value={query.q} />
        <FilterSelect label={t("status")} name="status" value={query.status}>
          <option value="">{t("anyStatus")}</option>
          <option value="Active">{t("statuses.Active")}</option>
          <option value="Retired">{t("statuses.Retired")}</option>
        </FilterSelect>
      </FilterPanel>
      {!errors ? <p role="alert">{tList("unavailable")}</p> : errors.items.length === 0 ? (
        <EmptyState title={t("empty")} />
      ) : (
        <>
          <p className="text-sm text-ink-muted" role="status">{t("count", { count: errors.totalCount })}</p>
          <div data-testid="known-error-table">
            <DataTable id="known-errors" caption={t("title")} captionHidden columns={columns} rows={errors.items} rowKey={(e) => e.id}
              rowTestId={(e) => `known-error-row-${e.number}`} />
          </div>
          <Pagination page={errors.page} pageSize={errors.pageSize} totalCount={errors.totalCount} href={(n) => listHref("/known-errors", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
