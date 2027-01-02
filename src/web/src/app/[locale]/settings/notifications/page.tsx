import { getTranslations, setRequestLocale } from "next-intl/server";
import { NotificationSettingsPanel } from "@/components/notifications/NotificationSettingsPanel";
import { getJsonAs } from "@/lib/api";
import type { NotificationSettings } from "@/lib/notifications";
import { isClientChoice, ofClient } from "@/lib/clients";
import { ClientSettingsPicker } from "@/components/clients/ClientSettingsPicker";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/notifications">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.notifications" });
  return { title: t("title") };
}

/** Settings → Notifications → Events and wording. */
export default async function NotificationSettingsPage({ params, searchParams }: PageProps<"/[locale]/settings/notifications">) {
  const { locale } = await params;
  setRequestLocale(locale);
  // Task T2: a client's own, on the same page.
  const named = (await searchParams).client;
  const client = typeof named === "string" && isClientChoice(named) ? named : null;
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/notifications`);
  if (!user?.permissions.includes("notifications.manage")) {
    return null;
  }
  const [settings, t] = await Promise.all([
    getJsonAs<NotificationSettings>(`/api/v1/notifications/settings${ofClient(client)}`, session.data.accessToken, tenant),
    getTranslations({ locale, namespace: "settings" }),
  ]);
  if (!settings) {
    return <p role="alert">{t("unavailable")}</p>;
  }
  return (
    <div className="space-y-(--space-gap)">
      <ClientSettingsPicker />
      <NotificationSettingsPanel key={client ?? "own"} client={client} initial={settings} csrfToken={session.data.csrfToken} />
    </div>
  );
}
