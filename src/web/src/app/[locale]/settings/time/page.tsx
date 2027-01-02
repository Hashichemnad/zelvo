import { getTranslations, setRequestLocale } from "next-intl/server";
import { TimeSettingsForm } from "@/components/settings/TimeSettingsForm";
import { getJsonAs } from "@/lib/api";
import { requireSignedIn } from "@/lib/signed-in";
import type { TimeSettings } from "@/lib/time";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/time">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.time" });
  return { title: t("title") };
}

/** Settings → Time tracking (module 30, task T3): the kinds of work, and for how many days people change their own time. */
export default async function TimeSettingsPage({ params }: PageProps<"/[locale]/settings/time">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/time`);
  const t = await getTranslations({ locale, namespace: "settings" });
  const allowed = user?.permissions.includes("settings.manage") ?? false;
  const settings = allowed ? await getJsonAs<TimeSettings>("/api/v1/settings/time", session.data.accessToken, tenant) : null;
  return (
    <section aria-labelledby="settings-heading" className="space-y-4">
      {!settings ? <p role="alert">{t(allowed ? "unavailable" : "noAccess")}</p> : <TimeSettingsForm initial={settings} csrfToken={session.data.csrfToken} />}
    </section>
  );
}
