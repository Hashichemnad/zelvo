import { getTranslations, setRequestLocale } from "next-intl/server";
import { ImprovementSettingsForm } from "@/components/improvement/Improvement";
import { getJsonAs } from "@/lib/api";
import type { VoiceThemeSettings } from "@/lib/improvement";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/improvement">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.improvement" });
  return { title: t("title") };
}

/** Settings → Improvement (task P2, improvement.manage): customer voice themes and the register's number prefix. */
export default async function ImprovementSettingsPage({ params }: PageProps<"/[locale]/settings/improvement">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/improvement`);
  const [t, tSection] = await Promise.all([
    getTranslations({ locale, namespace: "improvement.settings" }),
    getTranslations({ locale, namespace: "settings.sections.improvement" }),
  ]);
  const canManage = (user?.permissions ?? []).includes("improvement.manage");
  const [themes, register] = canManage
    ? await Promise.all([
      getJsonAs<VoiceThemeSettings>("/api/v1/settings/improvement/themes", session.data.accessToken, tenant),
      getJsonAs<{ numberPrefix: string }>("/api/v1/settings/improvement", session.data.accessToken, tenant),
    ])
    : [null, null];
  return (
    <section aria-labelledby="improvement-settings-heading" className="space-y-6">
      <h2 id="improvement-settings-heading" className="text-2xl font-bold">{tSection("title")}</h2>
      {!themes || !register ? <p role="alert">{t("noAccess")}</p> : (
        <>
          <p className="max-w-2xl">{t("intro")}</p>
          <ImprovementSettingsForm themes={themes} prefix={register.numberPrefix} csrfToken={session.data.csrfToken} />
        </>
      )}
    </section>
  );
}
