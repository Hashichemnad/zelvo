import type { Metadata } from "next";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { VerifyIdentity } from "@/components/channels/VerifyIdentity";
import { getRequestAuthConfig } from "@/lib/auth/config";
import { getSession } from "@/lib/auth/session";
import { PageHeader } from "@/components/ui";
import { PortalPage } from "@/components/portal/PortalLayout";

export async function generateMetadata({ params }: PageProps<"/[locale]/assistant/verify">): Promise<Metadata> {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "channels.verify" });
  // The link's secret is in the address's fragment; never send the page's address anywhere.
  return { title: t("title"), referrer: "no-referrer" };
}

/**
 * Task M4 (Phase 4 plan decision 22): the one-time sign-in link the virtual agent sends on
 * WhatsApp, SMS and Teams before a sensitive action (`/<lang>/assistant/verify#<token>`). The
 * person signs in as usual; signing in as the conversation's person proves who they are.
 */
export default async function VerifyIdentityPage({ params }: PageProps<"/[locale]/assistant/verify">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "channels.verify" });
  const session = await getSession(await getRequestAuthConfig());
  const signIn = `/auth/login?${new URLSearchParams({ locale, returnTo: `/${locale}/assistant/verify` })}`;
  return (
    <PortalPage narrow testId="assistant-verify">
      <PageHeader titleId="verify-heading" title={t("title")} description={t("intro")} />
      <VerifyIdentity signedIn={session !== null} csrfToken={session?.data.csrfToken ?? ""} signInHref={signIn} />
    </PortalPage>
  );
}
