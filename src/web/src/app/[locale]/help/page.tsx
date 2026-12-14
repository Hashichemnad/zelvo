import { getTranslations, setRequestLocale } from "next-intl/server";
import { HelpCenter } from "@/components/knowledge/HelpCenter";
import { loadHelp } from "@/lib/knowledge-pages";
import type { Locale } from "@/lib/incidents";
import type { Page } from "@/lib/integrations";
import type { PublishedSummary } from "@/lib/knowledge";
import { PortalPage } from "@/components/portal/PortalLayout";
import { PageHeader, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getSystemInfo } from "@/lib/api";
import { moduleShown, modules } from "@/lib/license";

export async function generateMetadata({ params }: PageProps<"/[locale]/help">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "knowledge.help" });
  return { title: t("title") };
}

/** The portal's knowledge base: external articles, for visitors too when the tenant allows it. */
export default async function HelpPage({ params }: PageProps<"/[locale]/help">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "knowledge.help" });
  // Task S2: "Get help" with a code for the service desk (module 31).
  const cobrowse = moduleShown((await getSystemInfo())?.modules, modules.recordingCobrowse);
  const { result, signInRequired } = await loadHelp<Page<PublishedSummary>>("/api/v1/knowledge/published?pageSize=25&visibility=External");
  return (
    <PortalPage testId="help-page">
      <PageHeader
        title={t("title")}
        description={t("intro")}
        actions={cobrowse ? <Link href="/get-help" className={buttonClass("secondary")} data-testid="get-help-link">{t("getHelp")}</Link> : undefined}
      />
      {signInRequired ? (
        <p role="alert">
          {t("signInRequired")}{" "}
          <a href={`/auth/login?${new URLSearchParams({ locale, returnTo: `/${locale}/help` })}`} className="font-semibold text-brand underline">{t("signIn")}</a>
        </p>
      ) : result ? (
        <HelpCenter initial={result} locale={locale as Locale} />
      ) : (
        <p role="alert">{t("failed")}</p>
      )}
    </PortalPage>
  );
}
