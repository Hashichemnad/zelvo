import { getTranslations, setRequestLocale } from "next-intl/server";
import { ChangeTable, changeSorts } from "@/components/changes/ChangeTable";
import { EmptyState, FilterCheck, FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { changeKinds, changeStages, riskLevels, type ChangePage } from "@/lib/changes";
import { getDisplayFormat } from "@/lib/display";
import { activeCount, listHref, pick, readListQuery } from "@/lib/list-query";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/changes">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "changes.list" });
  return { title: t("title") };
}

const filterKeys = ["stage", "kind", "riskLevel", "assignee", "open"] as const;

/** Changes for staff (task H3, changes.read): filters by stage, type, risk and assignee (task U2: on the list pattern, sorted on the server). */
export default async function ChangesPage({ params, searchParams }: PageProps<"/[locale]/changes">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/changes`);
  const [t, tStages, tKinds, tRisk] = await Promise.all([
    getTranslations({ locale, namespace: "changes.list" }), getTranslations({ locale, namespace: "changes.stages" }),
    getTranslations({ locale, namespace: "changes.kinds" }), getTranslations({ locale, namespace: "changes.risk" }),
  ]);
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("changes.read")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const query = readListQuery(await searchParams, [...filterKeys, "sort", "page"], 40);
  if (query.stage && !(changeStages as readonly string[]).includes(query.stage)) delete query.stage;
  if (query.kind && !(changeKinds as readonly string[]).includes(query.kind)) delete query.kind;
  if (query.riskLevel && !(riskLevels as readonly string[]).includes(query.riskLevel)) delete query.riskLevel;
  if (query.open && query.open !== "true") delete query.open;
  if (query.assignee && !["me", "none"].includes(query.assignee)) delete query.assignee;
  if (query.sort && !changeSorts.includes(query.sort)) delete query.sort;
  if (query.page && !/^[1-9]\d{0,3}$/.test(query.page)) delete query.page;
  const [changes, format] = await Promise.all([
    getJsonAs<ChangePage>(`/api/v1/changes?${new URLSearchParams({ ...query, pageSize: "25" })}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const display = { locale, ...format };
  const sortOnly = pick(query, ["sort"]);

  return (
    <section aria-labelledby="changes-heading" className="space-y-(--space-gap)">
      <PageHeader
        title={<span id="changes-heading">{t("title")}</span>}
        description={t("intro")}
        actions={
          <>
            <Link href="/changes/calendar" className={buttonClass("secondary")}>{t("calendar")}</Link>
            <Link href="/changes/board" className={buttonClass("secondary")}>{t("board")}</Link>
            {permissions.includes("changes.edit") && <Link href="/changes/new" className={buttonClass("primary")}>{t("new")}</Link>}
          </>
        }
      />
      <FilterPanel label={t("filters")} active={activeCount(query, filterKeys)} clearHref={listHref("/changes", sortOnly, {})} keep={sortOnly}>
        <FilterSelect label={t("stage")} name="stage" value={query.stage}>
          <option value="">{t("anyStage")}</option>
          {changeStages.map((s) => <option key={s} value={s}>{tStages(s)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("kind")} name="kind" value={query.kind}>
          <option value="">{t("anyKind")}</option>
          {changeKinds.map((k) => <option key={k} value={k}>{tKinds(k)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("risk")} name="riskLevel" value={query.riskLevel}>
          <option value="">{t("anyRisk")}</option>
          {riskLevels.map((r) => <option key={r} value={r}>{tRisk(`levels.${r}`)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("assignee")} name="assignee" value={query.assignee}>
          <option value="">{t("anyone")}</option>
          <option value="me">{t("me")}</option>
          <option value="none">{t("nobody")}</option>
        </FilterSelect>
        <FilterCheck label={t("openOnly")} name="open" checked={query.open === "true"} />
      </FilterPanel>
      {!changes ? (
        <p role="alert">{t("unavailable")}</p>
      ) : changes.items.length === 0 ? (
        <EmptyState title={t("empty")} />
      ) : (
        <>
          <p className="text-sm text-ink-muted" role="status">{t("count", { count: changes.totalCount })}</p>
          <ChangeTable changes={changes.items} display={display} query={query} />
          <Pagination page={changes.page} pageSize={changes.pageSize} totalCount={changes.totalCount} href={(n) => listHref("/changes", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
