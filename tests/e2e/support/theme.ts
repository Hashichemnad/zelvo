import { expect, type Page } from "@playwright/test";

/**
 * The person's own theme and light or dark mode (UI redesign tasks U1 and U6), through the same
 * API as Account → Language and region. Tried again after a 429, as the per-person API limit is
 * shared with the pages the test opens. `null` follows the tenant and the device.
 */

export const themes = ["classic", "enterprise", "modern"] as const;
export const modes = ["light", "dark"] as const;
export type Theme = (typeof themes)[number];
export type Mode = (typeof modes)[number];

/** The CSRF token of the session, from the sign-out form in the profile menu. */
export async function csrfToken(page: Page): Promise<string> {
  await page.getByTestId("profile-menu").click();
  const csrf = await page.locator('form[action="/auth/logout"] input[name="csrf"]').first().inputValue();
  await page.keyboard.press("Escape");
  return csrf;
}

export async function choosePreferences(page: Page, theme: Theme | null, mode: Mode | null) {
  await savePreferences(page, theme, mode === null ? null : mode === "dark" ? "Dark" : "Light");
}

/**
 * The same with the API's own values. Other projects sign in as the same sample people at the same
 * time, so the API's per-person limit can answer 429: wait as its Retry-After says and try again.
 */
export async function savePreferences(page: Page, theme: string | null, colourScheme: string | null) {
  const csrf = await csrfToken(page);
  for (let attempt = 0; attempt < 6; attempt++) {
    const outcome = await page.evaluate(async ({ csrf, theme, colourScheme }) => {
      const read = await fetch("/bff/api/v1/me/preferences");
      if (read.status === 429) return { status: 429, retry: Number(read.headers.get("Retry-After") ?? 10) };
      const me = await read.json();
      const response = await fetch("/bff/api/v1/me/preferences", {
        method: "PUT",
        headers: { "Content-Type": "application/json", "X-CSRF-Token": csrf },
        body: JSON.stringify({ language: me.language, calendar: me.calendar, digits: me.digits, theme, colourScheme }),
      });
      return { status: response.status, retry: Number(response.headers.get("Retry-After") ?? 10) };
    }, { csrf, theme, colourScheme });
    if (outcome.status !== 429) {
      expect(outcome.status, "preferences saved").toBe(200);
      return;
    }
    await page.waitForTimeout(Math.min(60, Math.max(5, outcome.retry || 10)) * 1000);
  }
  throw new Error("preferences kept answering 429");
}

/**
 * Waits for the page's own reads to have been answered: when the API's per-person limit (600 calls
 * a minute, shared by every page and test of the same sample person) was used up while the page was
 * made, the page came back without the person's data and theme. Then waits as Retry-After says and
 * opens the page again.
 */
export async function openWithinLimit(page: Page, open: () => Promise<void>) {
  for (let attempt = 0; attempt < 6; attempt++) {
    await open();
    const retry = await page.evaluate(async () => {
      const response = await fetch("/bff/api/v1/me/preferences");
      return response.status === 429 ? Number(response.headers.get("Retry-After") ?? 10) || 10 : null;
    });
    if (retry === null) return;
    await page.waitForTimeout(Math.min(60, Math.max(5, retry)) * 1000);
  }
  throw new Error("the API kept answering 429");
}

/** Visitors cannot choose a theme (the tenant's applies); their light or dark choice is a cookie. */
export async function chooseVisitorMode(page: Page, baseURL: string, mode: Mode) {
  await page.context().addCookies([{ name: "zelvo-mode", value: mode, url: baseURL }]);
}

/** E2E_THEME and E2E_MODE: the theme and mode a whole run uses (the WCAG audit per theme, U6). */
export function runTheme(): { theme: Theme; mode: Mode } | null {
  const theme = process.env.E2E_THEME as Theme | undefined;
  const mode = (process.env.E2E_MODE as Mode | undefined) ?? "light";
  if (!theme) return null;
  if (!themes.includes(theme) || !modes.includes(mode)) {
    throw new Error(`E2E_THEME must be one of ${themes.join(", ")} and E2E_MODE one of ${modes.join(", ")}`);
  }
  return { theme, mode };
}
