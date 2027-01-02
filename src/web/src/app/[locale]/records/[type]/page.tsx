import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { RecordTable, recordSorts } from "@/components/records/RecordTable";
import { EmptyState, FilterCheck, FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { inLanguage, type Locale } from "@/lib/incidents";
import { activeCount, listHref, pick, readListQuery, type ListQuery } from "@/lib/list-query";
import type { RecordPage, RecordType } from "@/lib/records";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/records/[type]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "records.index" });
  return { title: t("title") };
}

const filterKeys = ["state", "open", "assignee"] as const;

/**
 * Records of one custom type: all of them for staff with its read permission, otherwise the
 * person's own; sorted by the API (task U2: on the list pattern).
 */
export default async function RecordListPage({ params, searchParams }: PageProps<"/[locale]/records/[type]">) {
  const { locale, type: key } = await params;
  setRequestLocale(locale);
  if (!/^[a-z][a-z0-9-]{0,39}$/.test(key)) notFound();
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/records/${key}`);
  const t = await getTranslations({ locale, namespace: "records.list" });
  const token = session.data.accessToken;
  const type = await getJsonAs<RecordType>(`/api/v1/record-types/${key}`, token, tenant);
  if (!type) notFound();
  const raw = readListQuery(await searchParams, [...filterKeys, "sort", "page"]);
  const query: ListQuery = raw.client ? { client: raw.client } : {};
  if (raw.state && type.states.some((s) => s.key === raw.state)) query.state = raw.state;
  if (raw.open === "true") query.open = "true";
  if (type.access.read && raw.assignee && ["me", "none"].includes(raw.assignee)) query.assignee = raw.assignee;
  if (raw.sort && recordSorts.includes(raw.sort)) query.sort = raw.sort;
  const pageNumber = Number(raw.page);
  const page = Number.isInteger(pageNumber) && pageNumber > 0 && pageNumber < 10000 ? pageNumber : 1;
  if (page > 1) query.page = String(page);
  const basePath = `/records/${key}`;
  const [records, format] = await Promise.all([
    getJsonAs<RecordPage>(`/api/v1/records/${key}?${new URLSearchParams({ ...query, page: String(page), pageSize: "25" })}`, token, tenant),
    getDisplayFormat(),
  ]);
  const l = locale as Locale;
  const name = inLanguage(type.name, l);
  const description = inLanguage(type.description, l);
  const sortOnly = pick(query, ["sort"]);

  return (
    <section aria-labelledby="record-list-heading" className="space-y-(--space-gap)">
      <Link href="/records" className="text-sm font-semibold text-brand underline-offset-4 hover:underline">{t("back")}</Link>
      <PageHeader
        title={<span id="record-list-heading"><span lang={name.lang} dir={name.dir}>{name.value}</span></span>}
        description={description.value ? <span lang={description.lang} dir={description.dir}>{description.value}</span> : type.access.read ? t("introStaff") : t("introMine")}
        actions={type.access.raise && type.active ? <Link href={`/records/${key}/new`} className={buttonClass("primary")}>{t("raise")}</Link> : undefined}
      />
      <FilterPanel label={t("filters")} active={activeCount(query, filterKeys)} clearHref={listHref(basePath, sortOnly, {})} keep={sortOnly}>
        <FilterSelect label={t("state")} name="state" value={query.state}>
          <option value="">{t("anyState")}</option>
          {type.states.map((s) => <option key={s.key} value={s.key}>{inLanguage(s.name, l).value}</option>)}
        </FilterSelect>
        {type.access.read && (
          <FilterSelect label={t("assignee")} name="assignee" value={query.assignee}>
            <option value="">{t("anyone")}</option>
            <option value="me">{t("me")}</option>
            <option value="none">{t("nobody")}</option>
          </FilterSelect>
        )}
        <FilterCheck label={t("openOnly")} name="open" checked={query.open === "true"} />
      </FilterPanel>
      {!records ? <p role="alert">{t("unavailable")}</p> : records.items.length === 0 ? <EmptyState title={t("count", { count: 0 })} /> : (
        <>
          <p className="text-sm text-ink-muted" role="status">{t("count", { count: records.totalCount })}</p>
          <RecordTable records={records.items} typeKey={key} caption={name.value} staff={type.access.read} display={{ locale, ...format }} query={query} />
          <Pagination page={records.page} pageSize={records.pageSize} totalCount={records.totalCount} href={(n) => listHref(basePath, query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
