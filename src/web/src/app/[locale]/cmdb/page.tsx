import { getTranslations, setRequestLocale } from "next-intl/server";
import { CiTable } from "@/components/cmdb/CiTable";
import { EmptyState, FilterCheck, FilterInput, FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { ciStatuses, textIn, type CiClass, type CiPage } from "@/lib/cmdb";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import { selectableNodes } from "@/lib/directory";
import { isId } from "@/lib/incident-pages";
import type { Locale } from "@/lib/incidents";
import { activeCount, listHref, readListQuery } from "@/lib/list-query";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/cmdb">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "cmdb.list" });
  return { title: t("title") };
}

const filterKeys = ["q", "classId", "status", "groupId", "locationId", "includeRetired", "missing"] as const;

/**
 * Configuration items for staff (task G1, cmdb.read): search and filters by class, status, group
 * and location (task U2: on the list pattern). The CMDB's item list has no server-side sort.
 */
export default async function CmdbPage({ params, searchParams }: PageProps<"/[locale]/cmdb">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/cmdb`);
  const [t, tStatuses] = await Promise.all([
    getTranslations({ locale, namespace: "cmdb.list" }),
    getTranslations({ locale, namespace: "cmdb.statuses" }),
  ]);
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("cmdb.read")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const query = readListQuery(await searchParams, [...filterKeys, "page"], 200);
  for (const key of ["classId", "groupId", "locationId"]) if (query[key] && !isId(query[key])) delete query[key];
  if (query.status && !(ciStatuses as readonly string[]).includes(query.status)) delete query.status;
  if (query.includeRetired && query.includeRetired !== "true") delete query.includeRetired;
  if (query.missing && query.missing !== "true") delete query.missing;
  const pageNumber = Number(query.page);
  const page = Number.isInteger(pageNumber) && pageNumber > 0 && pageNumber < 10000 ? pageNumber : 1;
  delete query.page;

  const token = session.data.accessToken;
  const [items, classes, choices] = await Promise.all([
    getJsonAs<CiPage>(`/api/v1/cmdb/items?${new URLSearchParams({ ...query, page: String(page), pageSize: "25" })}`, token, tenant),
    getJsonAs<CiClass[]>("/api/v1/cmdb/classes", token, tenant),
    loadDirectoryChoices(token, tenant, permissions),
  ]);
  const l = locale as Locale;

  return (
    <section aria-labelledby="cmdb-heading" className="space-y-(--space-gap)">
      <PageHeader
        title={<span id="cmdb-heading">{t("title")}</span>}
        description={t("intro")}
        actions={permissions.includes("cmdb.manage") && (
          <>
            <Link href="/cmdb/review" className={buttonClass("secondary")}>{t("review")}</Link>
            <Link href="/cmdb/new" className={buttonClass("primary")}>{t("new")}</Link>
          </>
        )}
      />
      <FilterPanel label={t("filters")} active={activeCount(query, filterKeys)} clearHref="/cmdb">
        <FilterInput label={t("search")} name="q" value={query.q} />
        <FilterSelect label={t("class")} name="classId" value={query.classId}>
          <option value="">{t("anyClass")}</option>
          {(classes ?? []).map((c) => <option key={c.id} value={c.id}>{textIn(c.path, l) || c.key}</option>)}
        </FilterSelect>
        <FilterSelect label={t("status")} name="status" value={query.status}>
          <option value="">{t("anyStatus")}</option>
          {ciStatuses.map((s) => <option key={s} value={s}>{tStatuses(s)}</option>)}
        </FilterSelect>
        {choices.groups && (
          <FilterSelect label={t("group")} name="groupId" value={query.groupId}>
            <option value="">{t("anyGroup")}</option>
            {choices.groups.map((g) => <option key={g.id} value={g.id}>{textIn(g.name, l)}</option>)}
          </FilterSelect>
        )}
        <FilterSelect label={t("location")} name="locationId" value={query.locationId}>
          <option value="">{t("anyLocation")}</option>
          {selectableNodes(choices.locations).map((n) => <option key={n.id} value={n.id}>{textIn(n.path, l) || textIn(n.name, l)}</option>)}
        </FilterSelect>
        <FilterCheck label={t("includeRetired")} name="includeRetired" checked={query.includeRetired === "true"} />
        <FilterCheck label={t("onlyMissing")} name="missing" checked={query.missing === "true"} />
      </FilterPanel>

      {!items ? (
        <p role="alert">{t("unavailable")}</p>
      ) : items.items.length === 0 ? (
        <EmptyState title={t("count", { count: 0 })} />
      ) : (
        <>
          <p role="status" className="text-sm text-ink-muted">{t("count", { count: items.totalCount })}</p>
          <CiTable items={items.items} locale={l} />
          <Pagination page={items.page} pageSize={items.pageSize} totalCount={items.totalCount} href={(n) => listHref("/cmdb", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
