import { getTranslations, setRequestLocale } from "next-intl/server";
import { GetHelpCode } from "@/components/cobrowse/GetHelpCode";
import { PortalPage } from "@/components/portal/PortalLayout";
import { PageHeader, SectionCard } from "@/components/ui";
import { getJsonAs, getSystemInfo } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { moduleShown, modules } from "@/lib/license";
import type { RecordingOptions } from "@/lib/recording";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/get-help">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "cobrowse.getHelp" });
  return { title: t("title") };
}

/**
 * "Get help" (module 31, task S2): a signed-in person makes a code to read out to the service desk,
 * who can then ask to see this portal tab. What the agent will and will not see is said here first.
 */
export default async function GetHelpPage({ params }: PageProps<"/[locale]/get-help">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/get-help`);
  const t = await getTranslations({ locale, namespace: "cobrowse.getHelp" });
  const [system, options, format] = await Promise.all([
    getSystemInfo(),
    getJsonAs<RecordingOptions>("/api/v1/recording", session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const available = moduleShown(system?.modules, modules.recordingCobrowse) && options?.cobrowse === true;
  return (
    <PortalPage testId="get-help-page">
      <PageHeader title={t("title")} description={t("intro")} />
      {!available ? (
        <p role="alert">{t("problems.cobrowse-off")}</p>
      ) : (
        <div className="grid gap-(--space-gap) md:grid-cols-2">
          <SectionCard title={t("codeTitle")}>
            <GetHelpCode csrfToken={session.data.csrfToken} digits={format.digits} />
          </SectionCard>
          <SectionCard title={t("whatTitle")}>
            <ul className="list-disc space-y-2 ps-5">
              <li>{t("what.tab")}</li>
              <li>{t("what.masked")}</li>
              <li>{t("what.ask")}</li>
              <li>{t("what.control")}</li>
              <li>{t("what.stop")}</li>
              <li>{t("what.noRecording")}</li>
            </ul>
          </SectionCard>
        </div>
      )}
    </PortalPage>
  );
}
