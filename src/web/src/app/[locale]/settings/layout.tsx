import { getTranslations, setRequestLocale } from "next-intl/server";
import { SettingsHeader } from "@/components/settings/SettingsHeader";
import { sectionsFor } from "@/lib/settings-sections";
import { requireSignedIn } from "@/lib/signed-in";
import { MissingTranslationsWarning } from "./MissingTranslationsWarning";

/**
 * The Settings shell: the page's heading (the section's name, task U4), the missing-translation
 * warning for those who may see it (LANG-5), and the section itself. The sections are in the side
 * navigation's Administration area and on the searchable settings index.
 */
export default async function SettingsLayout({ children, params }: LayoutProps<"/[locale]/settings">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { user } = await requireSignedIn(locale, `/${locale}/settings`);
  const t = await getTranslations({ locale, namespace: "settings" });

  if (!user) {
    return <p role="alert">{t("unavailable")}</p>;
  }
  const sections = sectionsFor(user.permissions, user.clientId ?? null);

  return (
    <div className="space-y-(--space-gap) pb-4">
      <SettingsHeader />
      {sections.length === 0 ? (
        <p role="alert" data-testid="settings-no-access">
          {t("noAccess")}
        </p>
      ) : (
        <>
          {user.permissions.includes("translations.read") && <MissingTranslationsWarning />}
          <div className="min-w-0">{children}</div>
        </>
      )}
    </div>
  );
}
