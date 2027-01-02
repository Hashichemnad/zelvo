import { getTranslations, setRequestLocale } from "next-intl/server";
import { StaffRequestTable, requestSorts } from "@/components/catalog/StaffRequestTable";
import { EmptyState, FilterPanel, FilterSelect, PageHeader, Pagination } from "@/components/ui";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { ticketStates } from "@/lib/incidents";
import type { ServiceRequestPage } from "@/lib/catalog";
import { listHref, pick, readListQuery, type ListQuery } from "@/lib/list-query";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/requests">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "catalog.requests" });
  return { title: t("title") };
}

/** Service requests for staff (requests.read): filter by open, state, assignee and group; sorted by the API (task U2: on the list pattern). */
export default async function RequestsPage({ params, searchParams }: PageProps<"/[locale]/requests">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/requests`);
  const t = await getTranslations({ locale, namespace: "catalog.requests" });
  const tStates = await getTranslations({ locale, namespace: "incidents.states" });
  if (!user?.permissions.includes("requests.read")) {
    return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  }
  const raw = readListQuery(await searchParams, ["state", "open", "assignee", "group", "sort", "page"]);
  const allowed = (key: string, values: readonly string[]) => (raw[key] && values.includes(raw[key]) ? raw[key] : "");
  const state = allowed("state", ticketStates);
  const assignee = allowed("assignee", ["me", "none"]);
  const group = allowed("group", ["mine", "none"]);
  const open = raw.open === "false" ? "false" : "true";
  const sort = allowed("sort", requestSorts);
  const requested = Number(raw.page);
  const page = Number.isInteger(requested) && requested > 0 && requested < 10_000 ? requested : 1;
  const client: ListQuery = raw.client ? { client: raw.client } : {};
  const filter: ListQuery = { ...client, ...(state ? { state } : { open }), ...(assignee ? { assignee } : {}), ...(group ? { group } : {}) };
  // The page's address: the filters as chosen (open only when "all" was chosen), the sort and the page.
  const query: ListQuery = {
    ...client, ...(state ? { state } : {}), ...(open === "false" ? { open } : {}), ...(assignee ? { assignee } : {}), ...(group ? { group } : {}),
    ...(sort ? { sort } : {}), ...(page > 1 ? { page: String(page) } : {}),
  };
  const [requests, format] = await Promise.all([
    getJsonAs<ServiceRequestPage>(`/api/v1/service-requests?${new URLSearchParams({ ...filter, ...(sort ? { sort } : {}), page: String(page), pageSize: "25" })}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const sortOnly = pick(query, ["sort"]);
  const active = [state, assignee, group].filter(Boolean).length + (open === "false" ? 1 : 0) + (raw.client ? 1 : 0);
  return (
    <section aria-labelledby="requests-heading" className="space-y-(--space-gap)">
      <PageHeader title={<span id="requests-heading">{t("title")}</span>} description={t("list.intro")} />
      <FilterPanel label={t("filters")} active={active} clearHref={listHref("/requests", sortOnly, {})} keep={sortOnly}>
        <FilterSelect label={t("state")} name="state" value={state}>
          <option value="">{t("anyState")}</option>
          {ticketStates.map((s) => <option key={s} value={s}>{tStates(s)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("openFilter")} name="open" value={open}>
          <option value="true">{t("openOnly")}</option>
          <option value="false">{t("allRequests")}</option>
        </FilterSelect>
        <FilterSelect label={t("assignee")} name="assignee" value={assignee}>
          <option value="">{t("anyone")}</option>
          <option value="me">{t("me")}</option>
          <option value="none">{t("nobody")}</option>
        </FilterSelect>
        <FilterSelect label={t("group")} name="group" value={group}>
          <option value="">{t("anyGroup")}</option>
          <option value="mine">{t("myGroups")}</option>
          <option value="none">{t("noGroup")}</option>
        </FilterSelect>
      </FilterPanel>
      {!requests ? <p role="alert">{t("unavailable")}</p> : requests.items.length === 0 ? <EmptyState title={t("empty")} /> : (
        <>
          <p className="text-sm text-ink-muted" aria-live="polite">{t("list.count", { count: requests.totalCount })}</p>
          <StaffRequestTable requests={requests.items} display={{ locale, ...format }} query={query} />
          <Pagination page={requests.page} pageSize={requests.pageSize} totalCount={requests.totalCount} href={(n) => listHref("/requests", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
