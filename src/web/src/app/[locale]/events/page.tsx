import { getTranslations, setRequestLocale } from "next-intl/server";
import { EventConsole } from "@/components/events/EventConsole";
import { Pagination } from "@/components/incidents/IncidentTable";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import type { AlertGroupPage } from "@/lib/events";
import { requireSignedIn } from "@/lib/signed-in";

const filters = ["open", "cleared", "all"] as const;

export async function generateMetadata({ params }: PageProps<"/[locale]/events">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "events.console" });
  return { title: t("title") };
}

/** The event console (module 22, task N1; events.read): groups of related alerts and what the event rules did with them. */
export default async function EventsPage({ params, searchParams }: PageProps<"/[locale]/events">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/events`);
  const t = await getTranslations({ locale, namespace: "events.console" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("events.read")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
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
  const query = new URLSearchParams({ state, page: String(page), pageSize: "20" }).toString();
  const [groups, format] = await Promise.all([
    getJsonAs<AlertGroupPage>(`/api/v1/alert-groups?${query}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);

  return (
    <section aria-labelledby="events-heading" className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <h1 id="events-heading" className="text-3xl font-bold text-brand">{t("title")}</h1>
        <div className="flex flex-wrap gap-3">
          {permissions.includes("events.manage") && (
            <Link href="/settings/event-rules" className="px-2 py-2 font-semibold text-brand underline-offset-4 hover:underline">{t("rules")}</Link>
          )}
          {permissions.some((p) => p === "events.manage" || p === "changes.manage") && (
            <Link href="/maintenance-windows" className="px-2 py-2 font-semibold text-brand underline-offset-4 hover:underline">{t("maintenance")}</Link>
          )}
        </div>
      </div>
      <p className="max-w-3xl">{t("intro")}</p>
      <nav aria-label={t("filters")}>
        <ul className="flex flex-wrap gap-2">
          {filters.map((f) => (
            <li key={f}>
              <Link href={f === "open" ? "/events" : `/events?state=${f}`} aria-current={f === state ? "page" : undefined}
                className="inline-block rounded-md border border-line px-3 py-1 font-semibold aria-[current=page]:bg-brand aria-[current=page]:text-surface">
                {t(`filter.${f}`)}
              </Link>
            </li>
          ))}
        </ul>
      </nav>
      {!groups ? (
        <p role="alert">{t("unavailable")}</p>
      ) : (
        <>
          <EventConsole key={query} initial={groups} query={query} csrfToken={session.data.csrfToken} display={{ locale, ...format }} openGroup={group} />
          <Pagination page={groups.page} pageSize={groups.pageSize} totalCount={groups.totalCount} query={state === "open" ? {} : { state }} basePath="/events" />
        </>
      )}
    </section>
  );
}
