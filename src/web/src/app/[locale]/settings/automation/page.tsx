import { getTranslations, setRequestLocale } from "next-intl/server";
import { AutomationSettingsForm } from "@/components/settings/AutomationSettingsForm";
import { AutomationSwitch } from "@/components/settings/AutomationSwitch";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { RunbookSettings } from "@/lib/runbooks";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/automation">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.automation" });
  return { title: t("title") };
}

/** Settings → Operations → Automation (module 29): who may approve runbooks, and the limits and the switch of automatic runs. */
export default async function AutomationSettingsPage({ params }: PageProps<"/[locale]/settings/automation">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/automation`);
  const [t, tSettings] = await Promise.all([getTranslations({ locale, namespace: "settings.automation" }), getTranslations({ locale, namespace: "settings" })]);
  const allowed = user?.permissions.includes("runbooks.manage") ?? false;
  const settings = allowed ? await getJsonAs<RunbookSettings>("/api/v1/settings/runbooks", session.data.accessToken, tenant) : null;
  return (
    <section aria-labelledby="settings-heading" className="space-y-4">
      {!settings ? <p role="alert">{tSettings(allowed ? "unavailable" : "noAccess")}</p> : (
        <>
          <p className="max-w-2xl">{t("intro")} <Link href="/runbooks" className="text-brand underline">{t("openRunbooks")}</Link></p>
          <AutomationSwitch initial={settings.pauseAll} csrfToken={session.data.csrfToken} />
          <AutomationSettingsForm initial={settings} canChange={user?.permissions.includes("runbooks.approve") ?? false} csrfToken={session.data.csrfToken} />
        </>
      )}
    </section>
  );
}
