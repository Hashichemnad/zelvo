import { getTranslations, setRequestLocale } from "next-intl/server";
import { StatusPageAdmin } from "@/components/status-page/StatusPageAdmin";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { isId } from "@/lib/incident-pages";
import type { Incident } from "@/lib/incidents";
import type { StatusComponent, StatusIncident } from "@/lib/status-page";
import { requireSignedIn } from "@/lib/signed-in";
import { PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/status-page">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "statusPage.admin" });
  return { title: t("pageTitle") };
}

/**
 * The status page for staff (module 26, task N3; statuspage.manage): publish component statuses
 * and Zelvo's suggestions, post status incidents and maintenance notices and their updates.
 * `?ticket=<id>` starts a status incident from that major incident.
 */
export default async function StatusPageAdminPage({ params, searchParams }: PageProps<"/[locale]/status-page">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/status-page`);
  const t = await getTranslations({ locale, namespace: "statusPage.admin" });
  if (!(user?.permissions ?? []).includes("statuspage.manage")) {
    return (
      <section className="space-y-4">
        <PageHeader title={t("pageTitle")} />
        <p role="alert">{t("noAccess")}</p>
      </section>
    );
  }
  const token = session.data.accessToken;
  const ticketId = (await searchParams).ticket;
  const [components, notices, format, major, subscribers] = await Promise.all([
    getJsonAs<StatusComponent[]>("/api/v1/status-page/components", token, tenant),
    getJsonAs<StatusIncident[]>("/api/v1/status-incidents", token, tenant),
    getDisplayFormat(),
    typeof ticketId === "string" && isId(ticketId) ? getJsonAs<Incident>(`/api/v1/incidents/${ticketId}`, token, tenant) : Promise.resolve(null),
    // Task N4: how many people subscribe, never their addresses.
    getJsonAs<{ channels: { channel: "Email" | "Sms" | "WhatsApp"; active: number; pending: number }[] }>("/api/v1/status-page/subscribers", token, tenant),
  ]);
  return (
    <section aria-labelledby="status-admin-heading" className="space-y-6">
      <PageHeader titleId="status-admin-heading" title={t("pageTitle")} description={t("intro")} />
      <p className="flex flex-wrap gap-4">
        <Link href="/status" className="font-semibold text-brand underline">{t("viewPublic")}</Link>
        <Link href="/settings/status-page" className="font-semibold text-brand underline">{t("settingsLink")}</Link>
      </p>
      {subscribers && (
        <section aria-labelledby="subscribers-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
          <h2 id="subscribers-heading" className="text-lg font-semibold">{t("subscribersHeading")}</h2>
          <ul className="flex flex-wrap gap-4" data-testid="status-subscribers">
            {subscribers.channels.map((c) => (
              <li key={c.channel} className="rounded-control border border-line px-3 py-2">{t("subscribers", { channel: t(`channels.${c.channel}`), active: c.active, pending: c.pending })}</li>
            ))}
          </ul>
        </section>
      )}
      {!components || !notices ? <p role="alert">{t("unavailable")}</p> : (
        <StatusPageAdmin components={components} notices={notices} csrfToken={session.data.csrfToken} display={{ locale, ...format }}
          ticket={major?.isMajor ? { id: major.id, number: major.number } : null} />
      )}
    </section>
  );
}
