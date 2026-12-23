import type { ReactNode } from "react";
import { getLocale, getTranslations } from "next-intl/server";
import { chosenClient, getBranding, getCurrentUser, getDemo, getJsonAs, getSystemInfo } from "@/lib/api";
import { brandingImagePath } from "@/lib/branding";
import { getRequestAuthConfig } from "@/lib/auth/config";
import { getSession } from "@/lib/auth/session";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime, toDigitSystem } from "@/lib/format";
import { createActionsFor, navigationFor, settingsNavigation } from "@/lib/navigation";
import { sectionsFor } from "@/lib/settings-sections";
import { isThemeKey, type Mode } from "@/lib/themes";
import { ActivationBanner } from "../ActivationBanner";
import { DemoPanel } from "../DemoPanel";
import { LanguageSwitcher } from "../LanguageSwitcher";
import { MaintenanceBanner } from "../MaintenanceBanner";
import { TestInstallationBanner } from "../TestInstallationBanner";
import { NotificationBell } from "../notifications/NotificationBell";
import { ClientsProvider } from "../clients/ClientsProvider";
import { ProfileMenu } from "./ProfileMenu";
import { ShellFrame } from "./ShellFrame";

/**
 * The app shell's server half (UI-1, UI redesign task U1): works out the person's navigation and
 * Create actions from their permissions and the license (as the top menu did), the tenant's product
 * name and logos (F1), and renders the client frame around the page.
 */
export async function AppShell({ children, mode }: { children: ReactNode; mode: Mode | null }) {
  const t = await getTranslations("shell");
  const tCommon = await getTranslations("common");
  const config = await getRequestAuthConfig();
  const locale = await getLocale();
  const branding = await getBranding(config.tenant);
  const product = (locale === "ar" ? branding?.productName.ar ?? branding?.productName.en : branding?.productName.en ?? branding?.productName.ar) ?? tCommon("productName");
  const logoLight = brandingImagePath(config.tenant, "LogoLight", branding?.images.logoLight);
  const logoDark = brandingImagePath(config.tenant, "LogoDark", branding?.images.logoDark) ?? logoLight;
  const session = await getSession(config).catch(() => null);
  const licensed = (await getSystemInfo())?.modules;
  const user = session ? await getCurrentUser(session.data.accessToken, config.tenant) : null;
  const demo = config.demoTenants.length > 0 ? await getDemo(config.tenant) : null;
  const appCount = session && user
    ? ((await getJsonAs<{ active: boolean }[]>("/api/v1/apps", session.data.accessToken, config.tenant)) ?? []).filter((a) => a.active).length
    : 0;
  const unread = session && user
    ? await getJsonAs<{ count: number }>("/api/v1/me/notifications/unread-count", session.data.accessToken, config.tenant)
    : null;
  let lastReset: string | null = null;
  const demoFormat = demo ? await getDisplayFormat() : null;
  if (demo?.lastResetAt && demoFormat) {
    lastReset = formatDateTime(new Date(demo.lastResetAt), { locale, ...demoFormat });
  }

  const sections = sectionsFor(user?.permissions ?? [], user?.clientId ?? null);
  const showSettings = sections.length > 0;
  // Task U4: the Settings sections in the Administration area, findable in the palette in either language.
  const [tSettings, tOtherSettings] = showSettings
    ? await Promise.all([getTranslations("settings"), getTranslations({ locale: locale === "ar" ? "en" : "ar", namespace: "settings" })])
    : [null, null];
  const settingsCategories = tSettings && tOtherSettings
    ? settingsNavigation(
      sections,
      (key) => tSettings(`categories.${key}.title` as never),
      (key) => tSettings(`sections.${key}.title` as never),
      (key) => [tSettings(`sections.${key}.description` as never), tOtherSettings(`sections.${key}.title` as never)],
    )
    : [];
  const context = { permissions: user?.permissions ?? null, licensed, appCount, settings: showSettings, settingsCategories, servesClients: !!user?.clients, clientId: user?.clientId ?? null };
  const label = (key: string) => t(key as never);
  const groups = navigationFor(context, label);
  const createActions = createActionsFor(context, label);
  const tenantTheme = branding?.publishedAt && isThemeKey(branding.theme) ? branding.theme : "classic";

  // The logo for the mode in use: the person's choice, else the device's (a <picture> source).
  const logoSrc = mode === "dark" ? logoDark : logoLight;
  const logo = logoLight ? (
    <picture className="shrink-0">
      {mode === null && logoDark && <source srcSet={logoDark} media="(prefers-color-scheme: dark)" />}
      {/* The product name beside it says what the logo shows. */}
      <img src={logoSrc ?? logoLight} alt="" className="h-8 w-auto" />
    </picture>
  ) : null;

  const actions = (
    <>
      {user && unread && (
        <NotificationBell initialCount={unread.count} csrfToken={session?.data.csrfToken} locale={locale} digits={toDigitSystem(user.preferences.effective.digits)} />
      )}
      <LanguageSwitcher />
      <ProfileMenu
        userName={session ? (session.data.name ?? session.data.email ?? session.data.subject) : null}
        csrfToken={session?.data.csrfToken ?? null}
        showSettings={showSettings}
        preferences={user?.preferences ?? null}
        tenantTheme={tenantTheme}
        mode={mode}
      />
    </>
  );

  const banners = (
    <>
      <ActivationBanner />
      <MaintenanceBanner />
      <TestInstallationBanner />
      {demo && (
        <DemoPanel
          demo={demo}
          currentUsername={session?.data.email ?? null}
          csrfToken={session?.data.csrfToken ?? null}
          canReset={user?.permissions.includes("demo.reset") ?? false}
          lastReset={lastReset}
          digits={demoFormat?.digits ?? "latn"}
        />
      )}
    </>
  );

  return (
    <ClientsProvider key={user?.id ?? "visitor"} clients={user?.clients ?? []} choice={user ? await chosenClient() : null} permissions={user?.permissions ?? []} csrfToken={session?.data.csrfToken ?? null}>
      <ShellFrame groups={groups} createActions={createActions} product={product} logo={logo} personId={user?.id ?? null} actions={actions} banners={banners}>
        {children}
      </ShellFrame>
    </ClientsProvider>
  );
}
