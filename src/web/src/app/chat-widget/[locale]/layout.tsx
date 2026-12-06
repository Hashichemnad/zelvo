import { notFound } from "next/navigation";
import { hasLocale, NextIntlClientProvider } from "next-intl";
import { setRequestLocale } from "next-intl/server";
import { getDirection, routing } from "@/i18n/routing";
import { getBranding } from "@/lib/api";
import { getRequestAuthConfig } from "@/lib/auth/config";
import { brandingFonts } from "@/lib/branding";
import { resolveTheme, themeCss } from "@/lib/themes";
import "../../globals.css";

/**
 * The chat widget's own page (task E2), shown in a frame on other websites: no header or menus,
 * only the chat and the "Powered by Zelvo" line. Which websites may frame it is set per widget.
 * Task F1: in the tenant's colours and font. UI redesign task U3: in the tenant's theme (UI-3), light
 * or dark as the visitor's device is set (the widget sits on another website, so no cookie of ours).
 */
export default async function ChatWidgetLayout({ children, params }: LayoutProps<"/chat-widget/[locale]">) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) {
    notFound();
  }
  setRequestLocale(locale);
  const branding = await getBranding((await getRequestAuthConfig()).tenant);
  const published = branding?.publishedAt ? branding : null;
  const { theme } = resolveTheme(null, published?.theme, null);
  const fontFamily = published ? brandingFonts[published.font] ?? null : null;
  const css = themeCss({ theme, mode: null, lightColour: published?.lightColour ?? null, darkColour: published?.darkColour ?? null })
    + (fontFamily ? `:root{--font-sans:"${fontFamily}", ui-sans-serif, system-ui, sans-serif;}` : "");
  return (
    <html lang={locale} dir={getDirection(locale)} data-theme={theme} data-mode="system">
      <head><style data-testid="branding-style">{css}</style></head>
      <body className="h-screen bg-surface font-sans text-ink antialiased">
        <NextIntlClientProvider>{children}</NextIntlClientProvider>
      </body>
    </html>
  );
}
