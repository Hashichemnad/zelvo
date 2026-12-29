import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import path from "node:path";
import { axeFromTop } from "../support/axe";

/**
 * UI redesign task U4 (UI-1, UI-2, UI-4), against the demo installation: Settings in the side
 * navigation's Administration area, the searchable settings index (also in the command palette),
 * the Settings page pattern (one heading, the sticky save bar, Zelvo's dialog before destructive
 * actions), the admin home, and the branding preview in the three themes; each page checked with
 * axe in every theme, light and dark, English and Arabic. With E2E_SCREENSHOTS=1 it also writes
 * the pull request's screenshots into docs/screenshots.
 */

const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";
const wcag = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"];
const screenshots = process.env.E2E_SCREENSHOTS === "1";
const screenshotDir = path.resolve(__dirname, "../../../docs/screenshots");
const themes = ["classic", "enterprise", "modern"] as const;
const modes = ["Light", "Dark"] as const;

async function signInAsAdmin(page: Page, baseURL: string) {
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona: "admin" }, headers: { Origin: baseURL } });
  expect(response.ok(), "demo sign-in as admin").toBeTruthy();
}

async function csrfToken(page: Page): Promise<string> {
  await page.getByTestId("profile-menu").click();
  const csrf = await page.locator('form[action="/auth/logout"] input[name="csrf"]').first().inputValue();
  await page.keyboard.press("Escape");
  return csrf;
}

/** The person's own theme and mode, through the same API as Account → Language and region. */
async function choose(page: Page, theme: string | null, colourScheme: string | null) {
  const csrf = await csrfToken(page);
  const status = await page.evaluate(async ({ csrf, theme, colourScheme }) => {
    const me = await (await fetch("/bff/api/v1/me/preferences")).json();
    const response = await fetch("/bff/api/v1/me/preferences", {
      method: "PUT",
      headers: { "Content-Type": "application/json", "X-CSRF-Token": csrf },
      body: JSON.stringify({ language: me.language, calendar: me.calendar, digits: me.digits, theme, colourScheme }),
    });
    return response.status;
  }, { csrf, theme, colourScheme });
  expect(status).toBe(200);
}

async function settle(page: Page) {
  // Bounded: a long-polling live channel (after a refused connection) keeps the network busy for good.
  await page.waitForLoadState("networkidle", { timeout: 15_000 }).catch(() => undefined);
  await page.evaluate(() => document.fonts.ready);
}

async function axe(page: Page, what: string) {
  const results = await (await axeFromTop(page)).withTags(wcag).analyze();
  expect(results.violations.map((v) => `${what}: ${v.id} ${v.nodes.slice(0, 3).map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);
}

test.describe("Settings and administration (U4)", () => {
  test.describe.configure({ mode: "serial" });

  test("Settings sections sit in the Administration area, with breadcrumbs and the palette", async ({ page, baseURL }) => {
    await signInAsAdmin(page, baseURL!);
    await page.goto("/en/settings");
    const nav = page.getByRole("navigation", { name: "Main" });
    await expect(nav.getByTestId("nav-admin-home")).toBeVisible();
    await expect(nav.getByRole("link", { name: "Settings", exact: true })).toHaveAttribute("aria-current", "page");
    await expect(page.getByRole("heading", { level: 1, name: "Settings" })).toBeVisible();

    // A category opens to its sections.
    const desk = nav.getByTestId("nav-settings-serviceDesk");
    await expect(desk).toHaveAttribute("aria-expanded", "false");
    await desk.click();
    await expect(desk).toHaveAttribute("aria-expanded", "true");
    await nav.getByTestId("nav-section-attachments").click();
    await expect(page).toHaveURL(/\/en\/settings\/attachments$/);
    await expect(page.getByRole("heading", { level: 1, name: "Attachments" })).toBeVisible();
    await expect(nav.getByTestId("nav-section-attachments")).toHaveAttribute("aria-current", "page");
    const crumbs = page.getByRole("navigation", { name: "Breadcrumb" });
    await expect(crumbs.getByText("Administration")).toBeVisible();
    await expect(crumbs.getByRole("link", { name: "Service desk" })).toHaveAttribute("href", /\/en\/settings#settings-serviceDesk$/);

    // The palette finds a section by its other language's name.
    await page.keyboard.press("Control+k");
    const input = page.getByTestId("palette-input");
    await input.fill("الهوية");
    await expect(page.getByRole("option", { name: /Branding/ })).toBeVisible();
    await page.keyboard.press("Escape");
  });

  test("an administrator's home is the admin home, with a switch to their other homes (UI-4, decision 7)", async ({ page, baseURL }) => {
    await signInAsAdmin(page, baseURL!);
    await page.goto("/en");
    await expect(page.getByTestId("admin-home")).toBeVisible();
    const homes = page.getByRole("navigation", { name: "Home pages" });
    await expect(homes.getByRole("link", { name: "Administration" })).toHaveAttribute("aria-current", "page");
    await homes.getByRole("link", { name: "Self-service" }).click();
    await expect(page.getByRole("heading", { level: 1, name: "How can we help?" })).toBeVisible();
    await page.goto("/ar");
    await expect(page.getByTestId("admin-home")).toBeVisible();
    await axe(page, "admin home on / ar");
  });

  test("the settings index is searchable in English and Arabic", async ({ page, baseURL }) => {
    await signInAsAdmin(page, baseURL!);
    await page.goto("/en/settings");
    const search = page.getByTestId("settings-search");
    await search.fill("calendar");
    await expect(page.getByTestId("settings-link-businessCalendars")).toBeVisible();
    await expect(page.getByTestId("settings-link-users")).toHaveCount(0);
    await expect(page.getByTestId("settings-search-count")).toContainText(/match/);
    await page.goto("/ar/settings");
    await page.getByTestId("settings-search").fill("المستخدم");
    await expect(page.getByTestId("settings-link-users")).toBeVisible();
    await axe(page, "settings index ar");
  });

  test("a Settings form has the sticky save bar, and deleting asks in Zelvo's dialog", async ({ page, baseURL }) => {
    await signInAsAdmin(page, baseURL!);
    await page.goto("/en/settings/attachments");
    const bar = page.getByTestId("save-bar");
    await expect(bar).toBeVisible();
    const size = page.getByLabel("Largest file");
    const before = await size.inputValue();
    await size.fill(String(Number(before) === 10 ? 11 : 10));
    await expect(bar.getByRole("status")).toHaveText("You have unsaved changes.");
    await bar.getByRole("button", { name: "Discard changes" }).click();
    await expect(size).toHaveValue(before);

    // A department made for the test, then deleted after the dialog.
    await page.goto("/en/settings/departments");
    const name = `U4 test ${Date.now()}`;
    await page.getByRole("form", { name: "Add department" }).getByLabel("In English").fill(name);
    await page.getByRole("button", { name: "Add department" }).click();
    const remove = page.getByRole("button", { name: `Delete ${name}` });
    await remove.click();
    const dialog = page.getByRole("dialog", { name: `Delete ${name}` });
    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole("button", { name: "Cancel" })).toBeFocused();
    await axe(page, "confirm dialog");
    await dialog.getByRole("button", { name: "Cancel" }).click();
    await expect(remove).toBeVisible();
    await remove.click();
    await page.getByRole("dialog").getByRole("button", { name: `Delete ${name}` }).click();
    await expect(page.getByRole("button", { name: `Delete ${name}` })).toHaveCount(0);
  });

  for (const theme of themes) {
    for (const mode of modes) {
      test(`${theme} ${mode.toLowerCase()}: admin home, settings index and the branding preview pass axe in English and Arabic`, async ({ page, baseURL }) => {
        test.setTimeout(240_000);
        await page.setViewportSize({ width: 1366, height: 900 });
        await signInAsAdmin(page, baseURL!);
        await page.goto("/en/admin");
        await choose(page, theme, mode);
        const name = `${theme}-${mode.toLowerCase()}`;
        for (const language of ["en", "ar"] as const) {
          await page.goto(`/${language}/admin`);
          await settle(page);
          await expect(page.locator("html")).toHaveAttribute("data-theme", theme);
          await expect(page.getByTestId("admin-home")).toBeVisible();
          await expect(page.getByTestId("admin-setup")).toBeVisible();
          await expect(page.getByTestId("admin-health")).toBeVisible();
          await axe(page, `${name} ${language} admin home`);
          if (screenshots) {
            mkdirSync(screenshotDir, { recursive: true });
            await page.screenshot({ path: path.join(screenshotDir, `u4-admin-home-${name}-${language}.png`), fullPage: true });
          }

          await page.goto(`/${language}/settings`);
          await settle(page);
          // Open a category so the side menu shows its sections.
          await page.getByRole("navigation", { name: language === "ar" ? "القائمة الرئيسية" : "Main" }).getByTestId("nav-settings-organisation").click();
          await axe(page, `${name} ${language} settings index`);
          if (screenshots) await page.screenshot({ path: path.join(screenshotDir, `u4-settings-${name}-${language}.png`) });

          await page.goto(`/${language}/settings/branding`);
          await settle(page);
          await axe(page, `${name} ${language} branding`);
          if (screenshots) {
            const preview = page.getByRole("group", { name: language === "ar" ? /معاينة/ : /preview/i }).first();
            await preview.getByRole("tab").nth(themes.indexOf(theme)).click();
            await preview.scrollIntoViewIfNeeded();
            await preview.screenshot({ path: path.join(screenshotDir, `u4-branding-preview-${name}-${language}.png`) });
          }
        }
        await choose(page, null, null);
      });
    }
  }
});
