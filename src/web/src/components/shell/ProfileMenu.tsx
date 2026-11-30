"use client";

import * as Menu from "@radix-ui/react-dropdown-menu";
import { Check, ChevronDown, LogOut, Monitor, Moon, Settings, Sun, User } from "lucide-react";
import { useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { useRouter } from "@/i18n/navigation";
import type { Preferences } from "@/lib/api";
import { putJson } from "@/lib/client-api";
import { modeCookie, themeKeys, type ColourScheme, type ThemeKey } from "@/lib/themes";
import { SignOutForm } from "../SignOutForm";
import { useToast } from "../ui/Toast";

export interface ProfileMenuProps {
  /** The signed-in person's name, or null for visitors. */
  userName: string | null;
  csrfToken: string | null;
  showSettings: boolean;
  /** The person's own display choices (signed in), sent back whole when the theme or mode changes. */
  preferences: Preferences | null;
  /** The organisation's theme, used while the person has none of their own. */
  tenantTheme: ThemeKey;
  /** The mode in use now (null: the device's). */
  mode: "light" | "dark" | null;
}

const triggerLook =
  "items-center gap-2 rounded-control border border-line px-2 py-1.5 sm:px-2.5 text-sm font-semibold text-ink hover:bg-surface-muted";
const trigger = `inline-flex ${triggerLook}`;
const itemClass =
  "flex cursor-pointer select-none items-center gap-2 rounded-control px-3 py-2 text-sm text-ink outline-none data-[highlighted]:bg-brand-soft data-[highlighted]:text-brand";

function initials(name: string): string {
  const parts = name.trim().split(/[\s@.]+/).filter(Boolean);
  return (parts[0]?.[0] ?? "?").toUpperCase() + (parts[1]?.[0] ?? "").toUpperCase();
}

/**
 * The profile menu of the top bar (UI-1): the account page, Settings, the theme and light or dark
 * mode (UI-3, saved to the profile; visitors' mode is remembered on the device), and signing out
 * (a POST form with the CSRF token). Visitors get the "Sign in" link.
 */
export function ProfileMenu({ userName, csrfToken, showSettings, preferences, tenantTheme, mode }: ProfileMenuProps) {
  const t = useTranslations("shell.profile");
  const tAuth = useTranslations("auth");
  const tThemes = useTranslations("themes");
  const locale = useLocale();
  const router = useRouter();
  const toast = useToast();
  const [saving, setSaving] = useState(false);

  async function choose(change: { theme?: ThemeKey | null; colourScheme?: ColourScheme | null }) {
    if (!preferences || !csrfToken) {
      // Visitors: only the mode, on this device.
      const value = change.colourScheme === "Dark" ? "dark" : change.colourScheme === "Light" ? "light" : "";
      document.cookie = `${modeCookie}=${value}; path=/; max-age=${value ? 31536000 : 0}; samesite=lax`;
      router.refresh();
      return;
    }
    setSaving(true);
    try {
      await putJson("/v1/me/preferences", {
        language: preferences.language,
        calendar: preferences.calendar,
        digits: preferences.digits,
        theme: "theme" in change ? change.theme : preferences.theme ?? null,
        colourScheme: "colourScheme" in change ? change.colourScheme : preferences.colourScheme ?? null,
      }, csrfToken);
      router.refresh();
    } catch {
      toast.show({ tone: "bad", message: t("saveFailed") });
    } finally {
      setSaving(false);
    }
  }

  const modeValue = mode === "dark" ? "Dark" : mode === "light" ? "Light" : "device";
  const modes = [
    { value: "Light", icon: Sun, label: tThemes("modes.light") },
    { value: "Dark", icon: Moon, label: tThemes("modes.dark") },
    { value: "device", icon: Monitor, label: tThemes("modes.system") },
  ] as const;

  const modeItems = (
    <Menu.RadioGroup value={modeValue} onValueChange={(v) => void choose({ colourScheme: v === "device" ? null : (v as ColourScheme) })}>
      <Menu.Label className="px-3 pt-2 pb-1 text-xs font-semibold uppercase text-ink-muted">{t("mode")}</Menu.Label>
      {modes.map((m) => (
        <Menu.RadioItem key={m.value} value={m.value} className={itemClass} disabled={saving} data-testid={`mode-${m.value}`}>
          <m.icon aria-hidden="true" className="size-4" />
          <span className="flex-1">{m.label}</span>
          <Menu.ItemIndicator><Check aria-hidden="true" className="size-4" /></Menu.ItemIndicator>
        </Menu.RadioItem>
      ))}
    </Menu.RadioGroup>
  );

  const content = "z-50 min-w-60 rounded-card border border-line bg-surface p-1 text-ink shadow-raised";

  if (!userName || !csrfToken) {
    const params = new URLSearchParams({ locale, returnTo: `/${locale}/account` });
    return (
      <div className="flex items-center gap-1 sm:gap-2">
        <Menu.Root>
          {/* Visitors on the narrowest phones follow the device's mode; the bar keeps sign-in in view. */}
          <Menu.Trigger className={`${triggerLook} hidden min-[360px]:inline-flex`} aria-label={t("display")}>
            {mode === "dark" ? <Moon aria-hidden="true" className="size-4" /> : mode === "light" ? <Sun aria-hidden="true" className="size-4" /> : <Monitor aria-hidden="true" className="size-4" />}
          </Menu.Trigger>
          <Menu.Portal>
            <Menu.Content align="end" sideOffset={6} className={content}>{modeItems}</Menu.Content>
          </Menu.Portal>
        </Menu.Root>
        <a href={`/auth/login?${params}`} className={trigger}>{tAuth("signIn")}</a>
      </div>
    );
  }

  return (
    <Menu.Root>
      <Menu.Trigger className={trigger} data-testid="profile-menu">
        <span aria-hidden="true" className="grid size-7 place-items-center rounded-pill bg-brand text-xs text-on-brand">{initials(userName)}</span>
        {/* The accessible name contains the visible name (WCAG 2.5.3). */}
        <span className="sr-only">{tAuth("accountOf")} </span>
        <span className="sr-only md:not-sr-only md:max-w-40 md:truncate">{userName}</span>
        <ChevronDown aria-hidden="true" className="hidden size-4 text-ink-muted sm:block" />
      </Menu.Trigger>
      <Menu.Portal>
        <Menu.Content align="end" sideOffset={6} className={content}>
          <Menu.Item asChild className={itemClass}>
            <a href={`/${locale}/account`}><User aria-hidden="true" className="size-4" />{t("account")}</a>
          </Menu.Item>
          {showSettings && (
            <Menu.Item asChild className={itemClass}>
              <a href={`/${locale}/settings`}><Settings aria-hidden="true" className="size-4" />{tAuth("settings")}</a>
            </Menu.Item>
          )}
          <Menu.Separator className="my-1 h-px bg-line" />
          <Menu.RadioGroup value={preferences?.theme ?? "default"} onValueChange={(v) => void choose({ theme: v === "default" ? null : (v as ThemeKey) })}>
            <Menu.Label className="px-3 pt-2 pb-1 text-xs font-semibold uppercase text-ink-muted">{t("theme")}</Menu.Label>
            <Menu.RadioItem value="default" className={itemClass} disabled={saving}>
              <span className="flex-1">{t("organisationTheme", { theme: tThemes(`names.${tenantTheme}`) })}</span>
              <Menu.ItemIndicator><Check aria-hidden="true" className="size-4" /></Menu.ItemIndicator>
            </Menu.RadioItem>
            {themeKeys.map((key) => (
              <Menu.RadioItem key={key} value={key} className={itemClass} disabled={saving} data-testid={`theme-${key}`}>
                <span className="flex-1">{tThemes(`names.${key}`)}</span>
                <Menu.ItemIndicator><Check aria-hidden="true" className="size-4" /></Menu.ItemIndicator>
              </Menu.RadioItem>
            ))}
          </Menu.RadioGroup>
          <Menu.Separator className="my-1 h-px bg-line" />
          {modeItems}
          <Menu.Separator className="my-1 h-px bg-line" />
          <SignOutForm csrfToken={csrfToken} locale={locale}>
            <Menu.Item asChild className={itemClass} onSelect={(event) => event.preventDefault()}>
              <button type="submit" className="w-full text-start"><LogOut aria-hidden="true" className="size-4 rtl:-scale-x-100" />{tAuth("signOut")}</button>
            </Menu.Item>
          </SignOutForm>
        </Menu.Content>
      </Menu.Portal>
    </Menu.Root>
  );
}
