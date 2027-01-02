import { getTranslations, setRequestLocale } from "next-intl/server";
import { EventRulesEditor, EventSettingsForm, type EventRuleChoices } from "@/components/events/EventRulesEditor";
import { getJsonAs } from "@/lib/api";
import type { CiClass, CiPage } from "@/lib/cmdb";
import type { MonitoringSource } from "@/lib/connectors";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import type { EventRule, EventSettings } from "@/lib/events";
import type { Paged, RunbookSummary } from "@/lib/runbooks";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/event-rules">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "events.rules" });
  return { title: t("title") };
}

/** Settings → Event rules (module 22, task N1; events.manage). */
export default async function EventRulesPage({ params }: PageProps<"/[locale]/settings/event-rules">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/event-rules`);
  const t = await getTranslations({ locale, namespace: "events.rules" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("events.manage")) {
    return null;
  }
  const token = session.data.accessToken;
  const [rules, settings, sources, classes, services, directory] = await Promise.all([
    getJsonAs<EventRule[]>("/api/v1/event-rules", token, tenant),
    getJsonAs<EventSettings>("/api/v1/settings/events", token, tenant),
    permissions.includes("connectors.manage") ? getJsonAs<MonitoringSource[]>("/api/v1/monitoring/sources", token, tenant) : Promise.resolve(null),
    permissions.includes("cmdb.read") ? getJsonAs<CiClass[]>("/api/v1/cmdb/classes", token, tenant) : Promise.resolve(null),
    permissions.includes("cmdb.read") ? getJsonAs<CiPage>("/api/v1/cmdb/items?family=BusinessService&pageSize=100", token, tenant) : Promise.resolve(null),
    loadDirectoryChoices(token, tenant, permissions),
  ]);
  if (!rules || !settings) {
    return <p role="alert">{t("unavailable")}</p>;
  }
  const choices: EventRuleChoices = {
    sources: (sources ?? []).map((s) => ({ id: s.id, name: s.name })),
    classes: (classes ?? []).map((c) => ({ id: c.id, path: c.path })),
    services: (services?.items ?? []).map((s) => ({ id: s.id, number: s.number, name: s.name })),
    groups: directory.groups ?? [],
    categories: directory.categories,
    locations: directory.locations,
    runbooks: permissions.some((p) => p.startsWith("runbooks.")) ? ((await getJsonAs<Paged<RunbookSummary>>("/api/v1/runbooks?pageSize=100", token, tenant))?.items ?? []) : [],
  };
  return (
    <section aria-labelledby="settings-heading" className="space-y-4">
      <EventRulesEditor initial={rules} choices={choices} csrfToken={session.data.csrfToken} />
      <EventSettingsForm initial={settings} csrfToken={session.data.csrfToken} />
    </section>
  );
}
