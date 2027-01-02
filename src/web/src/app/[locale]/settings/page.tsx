import { getTranslations, setRequestLocale } from "next-intl/server";
import { SettingsIndex, type SettingsIndexCategory } from "@/components/settings/SettingsIndex";
import { Link } from "@/i18n/navigation";
import { otherLocale, type Locale } from "@/i18n/routing";
import { getJsonAs } from "@/lib/api";
import type { MalwareDefinitionsState } from "@/lib/malware-definitions";
import type { SetupState } from "@/lib/reports";
import { sectionsByCategory, sectionsFor } from "@/lib/settings-sections";
import { requireSignedIn } from "@/lib/signed-in";
import { buttonClass } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings" });
  return { title: t("title") };
}

/** Settings index (task U4): the sections the person may open, grouped by category and searchable. */
export default async function SettingsPage({ params }: PageProps<"/[locale]/settings">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings`);
  const [t, tOther] = await Promise.all([
    getTranslations({ locale, namespace: "settings" }),
    getTranslations({ locale: otherLocale(locale as Locale), namespace: "settings" }),
  ]);
  const sections = sectionsFor(user?.permissions ?? [], user?.clientId ?? null);
  // Task F2: administrators are reminded of the setup wizard until they finish it.
  const setup = user?.permissions.includes("setup.manage") ? await getJsonAs<SetupState>("/api/v1/setup", session.data.accessToken, tenant) : null;
  // Task M1: the installation's administrators are warned while the malware definitions are out of date.
  const definitions = user?.permissions.includes("installation.manage")
    ? await getJsonAs<MalwareDefinitionsState>("/api/v1/malware-definitions", session.data.accessToken, tenant).catch(() => null)
    : null;
  const categories: SettingsIndexCategory[] = sectionsByCategory(sections).map((g) => ({
    key: g.category,
    title: t(`categories.${g.category}.title`),
    description: t(`categories.${g.category}.description`),
    sections: g.sections.map((s) => ({
      key: s.key,
      href: s.href,
      title: t(`sections.${s.key}.title`),
      description: t(`sections.${s.key}.description`),
      other: tOther(`sections.${s.key}.title`),
    })),
  }));

  return (
    <div className="space-y-(--space-gap)">
      {setup && !setup.completedAt && (
        <div role="status" className="rounded-card border-2 border-brand bg-surface p-(--space-card)" data-testid="setup-banner">
          <p className="font-semibold">{t("setupBanner.title")}</p>
          <p className="text-sm">{t("setupBanner.text", { done: setup.finished, total: setup.total })}</p>
          <Link href="/setup" className={buttonClass("primary", "md", "mt-2")}>{t("setupBanner.action")}</Link>
        </div>
      )}
      {definitions?.outdated && (
        <div role="alert" className="rounded-card border-2 border-bad bg-surface p-(--space-card)" data-testid="definitions-banner">
          <p className="font-semibold">{t("definitionsBanner.title")}</p>
          <p className="text-sm">{t("definitionsBanner.text", { days: definitions.warningDays })}</p>
          <Link href="/settings/updates/malware-definitions" className="mt-2 inline-block font-semibold text-brand underline-offset-4 hover:underline">{t("definitionsBanner.action")}</Link>
        </div>
      )}
      <SettingsIndex categories={categories} />
    </div>
  );
}
