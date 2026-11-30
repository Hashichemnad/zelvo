import { getTranslations, setRequestLocale } from "next-intl/server";
import { PublicStatusPage } from "@/components/status-page/PublicStatusPage";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { getBranding, getJsonAs, getPublishedPrivacyNotice } from "@/lib/api";
import { StatusSubscribeForm } from "@/components/status-page/StatusSubscriptions";
import { getDisplayFormat } from "@/lib/display";
import type { PublicStatus } from "@/lib/status-page";
import { optionalSession } from "@/lib/voice-pages";
import { PortalPage } from "@/components/portal/PortalLayout";
import { PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/status">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "statusPage" });
  return {
    title: t("heading"),
    alternates: { types: { "application/atom+xml": `/status.atom?lang=${locale}` } },
  };
}

/**
 * The public status page (module 26, task N3; decision 6 of the Phase 3 plan): each service's
 * status in the tenant's branding and both languages, open to visitors without signing in, on the
 * tenant's hosts and its custom domains. `?calendar=hijri` or `gregorian` changes the calendar
 * for this visit (LANG-8). The installation's technical status moved to /system-status.
 */
export default async function StatusPage({ params, searchParams }: PageProps<"/[locale]/status">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant } = await optionalSession();
  const [t, format, status, branding, notice] = await Promise.all([
    getTranslations({ locale, namespace: "statusPage" }),
    getDisplayFormat(),
    getJsonAs<PublicStatus>("/api/v1/public/status", session?.data.accessToken ?? "", tenant),
    getBranding(tenant),
    getPublishedPrivacyNotice(tenant),
  ]);
  const asked = (await searchParams).calendar;
  const calendar = asked === "hijri" ? "islamic-umalqura" : asked === "gregorian" ? "gregory" : format.calendar;
  const display = { locale, ...format, calendar } as const;
  const product = (locale === "ar" ? branding?.productName.ar ?? branding?.productName.en : branding?.productName.en ?? branding?.productName.ar) ?? null;
  return (
    <PortalPage testId="status-page">
      <PageHeader title={product ? t("headingOf", { name: product }) : t("heading")} />
      {!status ? <p role="alert">{t("unavailable")}</p> : (
        <>
          <nav aria-label={t("options")} className="flex flex-wrap gap-4 text-sm">
            <Link href={{ pathname: "/status", query: { calendar: calendar === "gregory" ? "hijri" : "gregorian" } }} className="font-semibold text-brand underline">
              {calendar === "gregory" ? t("showHijri") : t("showGregorian")}
            </Link>
            <a href={`/status.atom?lang=${locale}`} className="font-semibold text-brand underline">{t("feed")}</a>
            <a href="/status.json" className="font-semibold text-brand underline">{t("json")}</a>
          </nav>
          <PublicStatusPage status={status} locale={locale as Locale} display={display} />
          {/* Task N4: subscriptions by email, SMS or WhatsApp. */}
          <StatusSubscribeForm channels={status.subscriptionChannels} components={status.groups.flatMap((g) => g.components)} privacyNotice={!!notice}
            signedIn={!!session} csrfToken={session?.data.csrfToken ?? ""} />
        </>
      )}
    </PortalPage>
  );
}
