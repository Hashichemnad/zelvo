import { getTranslations, setRequestLocale } from "next-intl/server";
import { ProblemTable, problemSorts } from "@/components/problems/ProblemTable";
import { EmptyState, FilterCheck, FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { activeCount, listHref, pick, readListQuery } from "@/lib/list-query";
import { problemStages, type ProblemPage, type ProblemSuggestionPage } from "@/lib/problems";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/problems">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "problems.list" });
  return { title: t("title") };
}

const filterKeys = ["stage", "open", "assignee"] as const;

/** Problems for staff (task H1, problems.read): filters by stage, open and assignee (task U2: on the list pattern, sorted on the server). */
export default async function ProblemsPage({ params, searchParams }: PageProps<"/[locale]/problems">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/problems`);
  const [t, tStages] = await Promise.all([getTranslations({ locale, namespace: "problems.list" }), getTranslations({ locale, namespace: "problems.stages" })]);
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("problems.read")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const query = readListQuery(await searchParams, [...filterKeys, "sort", "page"], 40);
  if (query.stage && !(problemStages as readonly string[]).includes(query.stage)) delete query.stage;
  if (query.open && query.open !== "true") delete query.open;
  if (query.assignee && !["me", "none"].includes(query.assignee)) delete query.assignee;
  if (query.sort && !problemSorts.includes(query.sort)) delete query.sort;
  if (query.page && !/^[1-9]\d{0,3}$/.test(query.page)) delete query.page;
  const canManage = permissions.includes("problems.manage");
  const [problems, suggestions, format] = await Promise.all([
    getJsonAs<ProblemPage>(`/api/v1/problems?${new URLSearchParams({ ...query, pageSize: "25" })}`, session.data.accessToken, tenant),
    canManage ? getJsonAs<ProblemSuggestionPage>("/api/v1/problem-suggestions?pageSize=1", session.data.accessToken, tenant) : Promise.resolve(null),
    getDisplayFormat(),
  ]);
  const display = { locale, ...format };
  const sortOnly = pick(query, ["sort"]);

  return (
    <section aria-labelledby="problems-heading" className="space-y-(--space-gap)">
      <PageHeader
        title={<span id="problems-heading">{t("title")}</span>}
        description={t("intro")}
        actions={
          <>
            {canManage && (
              <Link href="/problems/suggestions" className={buttonClass("secondary")}>{t("suggestions", { count: suggestions?.totalCount ?? 0 })}</Link>
            )}
            <Link href="/known-errors" className={buttonClass("secondary")}>{t("knownErrors")}</Link>
            {permissions.includes("problems.edit") && <Link href="/problems/new" className={buttonClass("primary")}>{t("new")}</Link>}
          </>
        }
      />
      <FilterPanel label={t("filters")} active={activeCount(query, filterKeys)} clearHref={listHref("/problems", sortOnly, {})} keep={sortOnly}>
        <FilterSelect label={t("stage")} name="stage" value={query.stage}>
          <option value="">{t("anyStage")}</option>
          {problemStages.map((s) => <option key={s} value={s}>{tStages(s)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("assignee")} name="assignee" value={query.assignee}>
          <option value="">{t("anyone")}</option>
          <option value="me">{t("me")}</option>
          <option value="none">{t("nobody")}</option>
        </FilterSelect>
        <FilterCheck label={t("openOnly")} name="open" checked={query.open === "true"} />
      </FilterPanel>
      {!problems ? (
        <p role="alert">{t("unavailable")}</p>
      ) : problems.items.length === 0 ? (
        <EmptyState title={t("count", { count: 0 })} />
      ) : (
        <>
          <p className="text-sm text-ink-muted" role="status">{t("count", { count: problems.totalCount })}</p>
          <ProblemTable problems={problems.items} display={display} query={query} />
          <Pagination page={problems.page} pageSize={problems.pageSize} totalCount={problems.totalCount} href={(n) => listHref("/problems", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
