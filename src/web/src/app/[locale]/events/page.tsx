import { getTranslations, setRequestLocale } from "next-intl/server";
import { EventConsole } from "@/components/events/EventConsole";
import { FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { listHref, readListQuery } from "@/lib/list-query";
import type { AlertGroupPage } from "@/lib/events";
import { requireSignedIn } from "@/lib/signed-in";

const filters = ["open", "cleared", "all"] as const;

export async function generateMetadata({ params }: PageProps<"/[locale]/events">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "events.console" });
  return { title: t("title") };
}

/**
 * The event console (module 22, task N1; events.read): groups of related alerts and what the
 * event rules did with them (task U2: on the list pattern, the state filter in the filter panel).
 */
export default async function EventsPage({ params, searchParams }: PageProps<"/[locale]/events">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/events`);
  const t = await getTranslations({ locale, namespace: "events.console" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("events.read")) {
    return (
      <section className="space-y-4">
        <PageHeader title={t("title")} />
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const raw = await searchParams;
  const value = (key: string) => (typeof raw[key] === "string" ? (raw[key] as string) : "");
  const state = (filters as readonly string[]).includes(value("state")) ? value("state") : "open";
  const pageNumber = Number(value("page"));
  const page = Number.isInteger(pageNumber) && pageNumber > 0 && pageNumber < 10000 ? pageNumber : 1;
  const group = /^[0-9a-f-]{36}$/i.test(value("group")) ? value("group") : null;
  const client = readListQuery(raw, []);
  const query = new URLSearchParams({ state, page: String(page), pageSize: "20", ...client }).toString();
  const [groups, format] = await Promise.all([
    getJsonAs<AlertGroupPage>(`/api/v1/alert-groups?${query}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);

  const listQuery: Record<string, string> = state === "open" ? { ...client } : { state, ...client };
  const mayManageWindows = permissions.some((p) => p === "events.manage" || p === "changes.manage");

  return (
    <section aria-labelledby="events-heading" className="space-y-(--space-gap)">
      <PageHeader
        title={<span id="events-heading">{t("title")}</span>}
        description={t("intro")}
        actions={(permissions.includes("events.manage") || mayManageWindows) && (
          <>
            {permissions.includes("events.manage") && <Link href="/settings/event-rules" className={buttonClass("secondary")}>{t("rules")}</Link>}
            {mayManageWindows && <Link href="/maintenance-windows" className={buttonClass("secondary")}>{t("maintenance")}</Link>}
          </>
        )}
      />
      <FilterPanel label={t("filterLabel")} active={(state === "open" ? 0 : 1) + (client.client ? 1 : 0)} clearHref="/events">
        <FilterSelect label={t("state")} name="state" value={state}>
          {filters.map((f) => <option key={f} value={f}>{t(`filter.${f}`)}</option>)}
        </FilterSelect>
      </FilterPanel>
      {!groups ? (
        <p role="alert">{t("unavailable")}</p>
      ) : (
        <>
          <EventConsole key={query} initial={groups} query={query} csrfToken={session.data.csrfToken} display={{ locale, ...format }} openGroup={group} canRunRunbooks={permissions.includes("runbooks.run")} />
          <Pagination page={groups.page} pageSize={groups.pageSize} totalCount={groups.totalCount} href={(n) => listHref("/events", listQuery, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
