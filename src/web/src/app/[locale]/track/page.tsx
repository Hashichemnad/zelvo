import { getTranslations, setRequestLocale } from "next-intl/server";
import { TrackVoice } from "@/components/voice/TrackVoice";
import { getDisplayFormat } from "@/lib/display";
import { loadVoiceSettings, optionalSession } from "@/lib/voice-pages";
import { PortalPage } from "@/components/portal/PortalLayout";
import { Card, PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/track">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "voice.track" });
  return { title: t("title") };
}

/** Following an anonymous complaint, inquiry or suggestion with its number and tracking code (task C6). */
export default async function TrackPage({ params }: PageProps<"/[locale]/track">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "voice.track" });
  const { session, tenant } = await optionalSession();
  const [settings, format] = await Promise.all([loadVoiceSettings(session?.data.accessToken ?? "", tenant), getDisplayFormat()]);
  return (
    <PortalPage narrow>
      <PageHeader title={t("title")} description={t("intro")} />
      <Card><TrackVoice settings={settings} display={format} /></Card>
    </PortalPage>
  );
}
