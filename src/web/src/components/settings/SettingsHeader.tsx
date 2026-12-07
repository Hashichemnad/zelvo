"use client";

import { useTranslations } from "next-intl";
import { usePathname } from "@/i18n/navigation";
import { PageHeader } from "@/components/ui";
import { sectionForPath, settingsSections } from "@/lib/settings-sections";

/** The id of every Settings page's heading; a page's own section is labelled by it. */
export const settingsHeadingId = "settings-heading";

/**
 * The heading of every Settings page (task U4): the section's name as the page's one h1 and its
 * description, or "Settings" on the index. The side navigation shows where the section sits.
 */
export function SettingsHeader() {
  const t = useTranslations("settings");
  const pathname = usePathname();
  const section = pathname === "/settings" ? null : sectionForPath(settingsSections, pathname);
  return section ? (
    <PageHeader titleId={settingsHeadingId} title={t(`sections.${section.key}.title`)} description={t(`sections.${section.key}.description`)} />
  ) : (
    <PageHeader titleId={settingsHeadingId} title={t("index.heading")} description={t("index.intro")} />
  );
}
