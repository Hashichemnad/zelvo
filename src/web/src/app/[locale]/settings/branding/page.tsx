import { getTranslations, setRequestLocale } from "next-intl/server";
import { BrandingPanel } from "@/components/settings/BrandingPanel";
import { getJsonAs } from "@/lib/api";
import type { BrandingSettings, CustomDomain, SenderDomain } from "@/lib/branding";
import { isClientChoice, ofClient } from "@/lib/clients";
import { ClientSettingsPicker } from "@/components/clients/ClientSettingsPicker";
import { requireSignedIn } from "@/lib/signed-in";
import { getRequestAuthConfig } from "@/lib/auth/config";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/branding">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.branding" });
  return { title: t("title") };
}

/** Settings → Branding (module 11, task F1). */
export default async function BrandingSettingsPage({ params, searchParams }: PageProps<"/[locale]/settings/branding">) {
  const { locale } = await params;
  setRequestLocale(locale);
  // Task T2: a client's own, on the same page.
  const named = (await searchParams).client;
  const client = typeof named === "string" && isClientChoice(named) ? named : null;
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/branding`);
  if (!user?.permissions.includes("branding.manage")) {
    return null;
  }
  const token = session.data.accessToken;
  const [settings, domains, sender, app, config, t] = await Promise.all([
    getJsonAs<BrandingSettings>(`/api/v1/settings/branding${ofClient(client)}`, token, tenant),
    getJsonAs<CustomDomain[]>("/api/v1/settings/branding/domains", token, tenant),
    getJsonAs<SenderDomain>("/api/v1/settings/branding/email", token, tenant),
    // Task J1: the installable app's settings and the addresses its QR code can open.
    getJsonAs<{ offlineData: boolean }>("/api/v1/settings/app", token, tenant),
    getRequestAuthConfig(),
    getTranslations({ locale, namespace: "settings" }),
  ]);
  if (!settings || !domains) {
    return <p role="alert">{t("unavailable")}</p>;
  }
  return (
    <div className="space-y-(--space-gap)">
      <ClientSettingsPicker />
      <BrandingPanel key={client ?? "own"} client={client} initial={settings} domains={domains} sender={sender} tenant={tenant} csrfToken={session.data.csrfToken}
      app={{ offlineData: app?.offlineData ?? true, address: config.appUrl.origin }} />
    </div>
  );
}
