import type { Metadata, Viewport } from "next";
import { notFound } from "next/navigation";
import { hasLocale, NextIntlClientProvider } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { PortalChatLauncher } from "@/components/channels/PortalChatLauncher";
import { CobrowseHost } from "@/components/cobrowse/CobrowseHost";
import { PoweredByFooter } from "@/components/PoweredByFooter";
import { PrivacyBanner } from "@/components/privacy/PrivacyBanner";
import { AppRuntime } from "@/components/pwa/AppRuntime";
import { AppShell } from "@/components/shell/AppShell";
import { ToastProvider } from "@/components/ui/Toast";
import { ConfirmProvider } from "@/components/ui/useConfirm";
import { getDirection, routing } from "@/i18n/routing";
import { getAppInfo, getBranding, getCurrentUser, getPublishedPrivacyNotice, getSystemInfo } from "@/lib/api";
import { moduleShown, modules } from "@/lib/license";
import { getSession } from "@/lib/auth/session";
import { appIconPath, productNameIn } from "@/lib/pwa/manifest";
import { getRequestAuthConfig } from "@/lib/auth/config";
import { brandingFonts, brandingImagePath, defaultDarkColour, defaultLightColour, isColour } from "@/lib/branding";
import { modeCookie, resolveTheme, themeCss } from "@/lib/themes";
import { cookies } from "next/headers";
import "../globals.css";

export function generateStaticParams() {
  return routing.locales.map((locale) => ({ locale }));
}

/**
 * Task F1: the tenant's product name names the browser tab (pages' titles come first) and its
 * favicon replaces Zelvo's. Task J1: the installable app's manifest in the page's language and the
 * home-screen icon for iPhone and iPad, both with the tenant's branding.
 */
export async function generateMetadata({ params }: LayoutProps<"/[locale]">): Promise<Metadata> {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "meta" });
  const { tenant } = await getRequestAuthConfig();
  const branding = await getBranding(tenant);
  const product = (locale === "ar" ? branding?.productName.ar ?? branding?.productName.en : branding?.productName.en ?? branding?.productName.ar) ?? null;
  const favicon = brandingImagePath(tenant, "Favicon", branding?.images.favicon);
  const app = await getAppInfo(tenant);
  return {
    title: product ? { default: product, template: `%s · ${product}` } : t("title"),
    description: t("description"),
    manifest: `/manifest.webmanifest?lang=${locale === "ar" ? "ar" : "en"}`,
    icons: { ...(favicon ? { icon: favicon } : {}), apple: appIconPath(tenant, "apple-180", app) },
    appleWebApp: { capable: true, title: productNameIn(branding, locale), statusBarStyle: "default" },
  };
}

/** Task J1: the browser and the installed app's title bar take the brand colour. */
export async function generateViewport(): Promise<Viewport> {
  const { tenant } = await getRequestAuthConfig();
  const branding = await getBranding(tenant);
  const light = branding?.publishedAt && isColour(branding.lightColour) ? branding.lightColour : defaultLightColour;
  const dark = branding?.publishedAt && isColour(branding.darkColour) ? branding.darkColour : defaultDarkColour;
  return {
    width: "device-width",
    initialScale: 1,
    themeColor: [
      { media: "(prefers-color-scheme: light)", color: light },
      { media: "(prefers-color-scheme: dark)", color: dark },
    ],
  };
}

export default async function LocaleLayout({ children, params }: LayoutProps<"/[locale]">) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) {
    notFound();
  }
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "common" });
  const { tenant } = await getRequestAuthConfig();
  const branding = await getBranding(tenant);
  // Task F5: the published privacy notice (cached), for the footer link and the acceptance banner.
  const notice = await getPublishedPrivacyNotice(tenant);
  // Task J1: the installable app needs the person (offline data belongs to one person) and the tenant's offline setting.
  const config = await getRequestAuthConfig();
  const session = await getSession(config).catch(() => null);
  const user = session ? await getCurrentUser(session.data.accessToken, tenant) : null;
  const app = await getAppInfo(tenant);
  // Task S2: a signed-in person's tab answers co-browse requests (module 31).
  const cobrowse = user && session && moduleShown((await getSystemInfo())?.modules, modules.recordingCobrowse) ? session.data.csrfToken : null;
  // UI-3: the person's theme and mode, else the tenant's theme and (for visitors) the mode chosen on
  // this device, else the device's own light or dark setting.
  const published = branding?.publishedAt ? branding : null;
  const deviceMode = user ? null : (await cookies()).get(modeCookie)?.value;
  const { theme, mode } = resolveTheme(user?.preferences, published?.theme, deviceMode);
  const fontFamily = published ? brandingFonts[published.font] ?? null : null;
  const css = themeCss({ theme, mode, lightColour: published?.lightColour ?? null, darkColour: published?.darkColour ?? null })
    + (fontFamily ? `:root{--font-sans:"${fontFamily}", ui-sans-serif, system-ui, sans-serif;}` : "");

  return (
    <html lang={locale} dir={getDirection(locale)} data-theme={theme} data-mode={mode ?? "system"}>
      {/* UI-3 and task F1: the theme's tokens with the tenant's published colours and font; only checked values reach the style sheet. */}
      <head><style data-testid="branding-style">{css}</style></head>
      <body className="min-h-screen bg-canvas font-sans text-ink antialiased">
        <a
          href="#main"
          className="sr-only focus:not-sr-only focus:absolute focus:start-2 focus:top-2 focus:z-10 focus:rounded focus:bg-surface focus:px-3 focus:py-2"
        >
          {t("skipToContent")}
        </a>
        <NextIntlClientProvider>
          <ToastProvider>
            <ConfirmProvider>
            <AppShell mode={mode}>
              <AppRuntime userId={user?.id ?? null} csrfToken={session?.data.csrfToken ?? null} offlineData={app?.offlineData ?? true} />
              <PrivacyBanner notice={notice} />
              <main id="main" tabIndex={-1} className="mx-auto w-full max-w-6xl flex-1 px-4 py-8 focus:outline-none lg:px-(--space-page) has-[[data-layout=wide]]:max-w-none has-[[data-layout=wide]]:py-4">
                {children}
              </main>
              <PortalChatLauncher />
              {cobrowse && <CobrowseHost csrfToken={cobrowse} />}
              <PoweredByFooter privacyNotice={notice !== null} />
            </AppShell>
            </ConfirmProvider>
          </ToastProvider>
        </NextIntlClientProvider>
      </body>
    </html>
  );
}
