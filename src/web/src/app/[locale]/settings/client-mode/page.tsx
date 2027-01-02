import { getTranslations, setRequestLocale } from "next-intl/server";
import { ClientModeForm } from "@/components/clients/ClientForms";
import { buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { ClientMode } from "@/lib/clients";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/client-mode">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.clientMode" });
  return { title: t("title") };
}

/** Settings → Client mode (module 30, task T1): whether this organisation serves clients from one Zelvo. */
export default async function ClientModePage({ params }: PageProps<"/[locale]/settings/client-mode">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/client-mode`);
  const [t, tSettings] = await Promise.all([getTranslations({ locale, namespace: "clients.mode" }), getTranslations({ locale, namespace: "settings" })]);
  const allowed = user?.permissions.includes("clients.manage") ?? false;
  const mode = allowed ? await getJsonAs<ClientMode>("/api/v1/settings/client-mode", session.data.accessToken, tenant) : null;
  return (
    <section aria-labelledby="settings-heading" className="space-y-4">
      {!mode ? <p role="alert">{tSettings(allowed ? "unavailable" : "noAccess")}</p> : (
        <>
          <p className="max-w-2xl">{t("intro")}</p>
          <ClientModeForm initial={mode} csrfToken={session.data.csrfToken} />
          <Link href="/clients" className={buttonClass("secondary")}>{t("toClients")}</Link>
        </>
      )}
    </section>
  );
}
