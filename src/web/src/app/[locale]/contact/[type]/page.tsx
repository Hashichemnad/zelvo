import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { VoiceForm } from "@/components/voice/VoiceForm";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import { loadVoiceSettings, optionalSession } from "@/lib/voice-pages";
import { typeOfSlug } from "@/lib/voice";
import { PortalPage } from "@/components/portal/PortalLayout";
import { buttonClass, Card, PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/contact/[type]">) {
  const { locale, type } = await params;
  const t = await getTranslations({ locale, namespace: "voice.contact" });
  const voiceType = typeOfSlug(type);
  return { title: voiceType ? t(`types.${voiceType}.send`) : t("title") };
}

/**
 * Sending a complaint, inquiry or suggestion. Signed in: with the record type's form. Visitors:
 * anonymously when the organisation allows it, otherwise they sign in first.
 */
export default async function SendVoicePage({ params }: PageProps<"/[locale]/contact/[type]">) {
  const { locale, type: slug } = await params;
  setRequestLocale(locale);
  const type = typeOfSlug(slug);
  if (!type) notFound();
  const t = await getTranslations({ locale, namespace: "voice.contact" });
  const { session, tenant } = await optionalSession();
  const signIn = `/auth/login?${new URLSearchParams({ locale, returnTo: `/${locale}/contact/${slug}` })}`;
  const settings = session ? null : await loadVoiceSettings("", tenant);
  const choices = session ? await loadDirectoryChoices(session.data.accessToken, tenant, []) : { categories: [], locations: [] };
  return (
    <PortalPage narrow>
      <PageHeader title={t(`types.${type}.send`)} description={t(`types.${type}.intro`)} />
      {session ? (
        <Card><VoiceForm type={type} csrfToken={session.data.csrfToken} categories={choices.categories} locations={choices.locations} /></Card>
      ) : settings?.anonymousEnabled ? (
        <>
          <p><a href={signIn} className="font-semibold text-brand underline">{t("signInInstead")}</a></p>
          <Card><VoiceForm type={type} csrfToken={null} categories={[]} locations={[]} /></Card>
        </>
      ) : (
        <p><a href={signIn} className={buttonClass("primary")}>{t("signInToSend")}</a></p>
      )}
    </PortalPage>
  );
}
