import { getTranslations, setRequestLocale } from "next-intl/server";
import { RecordingSettingsForm } from "@/components/settings/RecordingSettingsForm";
import { getJsonAs } from "@/lib/api";
import type { AttachmentSettings } from "@/lib/incidents";
import type { RecordingSettings } from "@/lib/recording";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/recording">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.recording" });
  return { title: t("title") };
}

/** Settings → Recording and co-browse (module 31, task S1): screen recording on or off, its longest length and the microphone. */
export default async function RecordingSettingsPage({ params }: PageProps<"/[locale]/settings/recording">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/recording`);
  const [t, tSettings] = await Promise.all([
    getTranslations({ locale, namespace: "settings.recording" }),
    getTranslations({ locale, namespace: "settings" }),
  ]);
  const allowed = user?.permissions.includes("settings.manage") ?? false;
  const [settings, attachments] = allowed
    ? await Promise.all([
        getJsonAs<RecordingSettings>("/api/v1/settings/recording", session.data.accessToken, tenant),
        getJsonAs<AttachmentSettings>("/api/v1/settings/attachments", session.data.accessToken, tenant),
      ])
    : [null, null];
  const fileTypesAllowed = (attachments?.allowedExtensions ?? []).some((e) => e === "webm" || e === "mp4");
  return (
    <section aria-labelledby="settings-heading" className="space-y-4">
      {!settings ? (
        <p role="alert">{tSettings(allowed ? "unavailable" : "noAccess")}</p>
      ) : (
        <>
          <p className="max-w-2xl">{t("intro")}</p>
          <RecordingSettingsForm initial={settings} csrfToken={session.data.csrfToken} fileTypesAllowed={fileTypesAllowed} />
        </>
      )}
    </section>
  );
}
