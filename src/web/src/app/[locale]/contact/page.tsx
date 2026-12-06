import { getTranslations, setRequestLocale } from "next-intl/server";
import { PortalHappiness } from "@/components/voice/VoiceViews";
import { Link } from "@/i18n/navigation";
import { loadVoiceSettings, optionalSession } from "@/lib/voice-pages";
import { typeSlug, voiceTypes, type VoiceType } from "@/lib/voice";
import { LinkTile, PortalPage } from "@/components/portal/PortalLayout";
import { PageHeader } from "@/components/ui";
import { CircleHelp, Lightbulb, MessageSquareWarning } from "lucide-react";

export async function generateMetadata({ params }: PageProps<"/[locale]/contact">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "voice.contact" });
  return { title: t("title") };
}

/** "Contact us" (module 3, task C6): send a complaint, inquiry or suggestion, follow an anonymous one, and rate our services (GOV-2). */
/** Decorative icons of the three kinds of message (UI redesign task U3); the names say what they are. */
const contactIcons: Record<VoiceType, React.ReactNode> = {
  Complaint: <MessageSquareWarning className="size-5" />,
  Inquiry: <CircleHelp className="size-5" />,
  Suggestion: <Lightbulb className="size-5" />,
};

export default async function ContactPage({ params }: PageProps<"/[locale]/contact">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "voice.contact" });
  const { session, tenant } = await optionalSession();
  const settings = await loadVoiceSettings(session?.data.accessToken ?? "", tenant);
  return (
    <PortalPage>
      <PageHeader title={t("title")} description={t("intro")} />
      <ul className="grid gap-3 sm:grid-cols-3">
        {voiceTypes.map((type) => (
          <li key={type}>
            <LinkTile href={`/contact/${typeSlug[type]}`} testId={`contact-${typeSlug[type]}`} icon={contactIcons[type]}
              title={t(`types.${type}.name`)} hint={t(`types.${type}.hint`)} />
          </li>
        ))}
      </ul>
      <p>
        {session ? (
          <Link href="/my-voice" className="font-semibold text-brand underline">{t("mine")}</Link>
        ) : settings?.anonymousEnabled ? (
          <Link href="/track" className="font-semibold text-brand underline">{t("track")}</Link>
        ) : null}
      </p>
      {settings?.happiness.enabled && settings.happiness.inPortal && (
        <PortalHappiness settings={settings.happiness} csrfToken={session?.data.csrfToken ?? null} />
      )}
    </PortalPage>
  );
}
