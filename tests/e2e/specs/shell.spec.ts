import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import path from "node:path";
import { axeFromTop } from "../support/axe";

/**
 * UI redesign task U1 (UI-1, UI-3), against the demo installation: the app shell (side navigation,
 * breadcrumbs, the Ctrl+K command palette, the Create menu, favourites, the phone drawer) and the
 * three themes in light and dark mode, in English and Arabic, each checked with axe (WCAG 2.2 AA).
 * With E2E_SCREENSHOTS=1 it also writes the screenshots of the pull request into docs/screenshots.
 */

const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";
const wcag = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"];
const screenshots = process.env.E2E_SCREENSHOTS === "1";
const screenshotDir = path.resolve(__dirname, "../../../docs/screenshots");
const themes = ["classic", "enterprise", "modern"] as const;
const modes = ["Light", "Dark"] as const;

async function signInAs(page: Page, persona: "requester" | "agent" | "admin", baseURL: string) {
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona }, headers: { Origin: baseURL } });
  expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
}

/** The person's own theme and mode, through the same API as Account → Language and region. */
async function choose(page: Page, theme: string | null, colourScheme: string | null) {
  // The sign-out form (with the session's CSRF token) is in the profile menu.
  await page.getByTestId("profile-menu").click();
  const csrf = await page.locator('form[action="/auth/logout"] input[name="csrf"]').first().inputValue();
  await page.keyboard.press("Escape");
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

test.describe("app shell and themes (U1)", () => {
  test.describe.configure({ mode: "serial" });

  test("the agent's side navigation, breadcrumbs, palette, Create menu and favourites", async ({ page, baseURL }) => {
    await signInAs(page, "agent", baseURL!);
    await page.goto("/en/changes");
    const nav = page.getByRole("navigation", { name: "Main" });
    await expect(nav.getByRole("link", { name: "Changes" })).toHaveAttribute("aria-current", "page");
    await expect(nav.getByRole("list", { name: "Service desk" })).toBeVisible();
    // Areas the agent may not use are not offered.
    await expect(nav.getByRole("link", { name: "Wellbeing" })).toHaveCount(0);

    await page.goto("/en/changes/calendar");
    const crumbs = page.getByRole("navigation", { name: "Breadcrumb" });
    await expect(crumbs.getByRole("link", { name: "Changes" })).toHaveAttribute("href", /\/en\/changes$/);

    // Favourites on this device.
    await page.getByRole("button", { name: "Favourite" }).click();
    await expect(page.getByRole("button", { name: "Favourite" })).toHaveAttribute("aria-pressed", "true");
    await expect(page.getByTestId("nav-favourites")).toBeVisible();

    // Ctrl+K opens the palette; typing finds pages; Enter goes there.
    await page.keyboard.press("Control+k");
    const input = page.getByTestId("palette-input");
    await expect(input).toBeFocused();
    await input.fill("work");
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL(/\/en\/workspace/);

    await page.getByTestId("create-button").click();
    await page.getByRole("menuitem", { name: "Log an incident" }).click();
    await expect(page).toHaveURL(/\/en\/incidents\/new$/);

    // Collapsing keeps the entries reachable by name.
    await page.getByTestId("nav-collapse").click();
    await expect(page.getByTestId("nav-collapse")).toHaveAttribute("aria-expanded", "false");
    await expect(nav.getByRole("link", { name: "Incidents" })).toBeVisible();
    await page.getByTestId("nav-collapse").click();
  });

  test("Arabic mirrors the shell to the right", async ({ page, baseURL }) => {
    await signInAs(page, "agent", baseURL!);
    await page.goto("/ar/incidents");
    await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
    const nav = page.getByTestId("side-nav");
    const box = await nav.boundingBox();
    const width = page.viewportSize()!.width;
    expect(box!.x + box!.width).toBeGreaterThan(width - 2);
    await expect(nav.getByRole("link", { name: "البلاغات" })).toHaveAttribute("aria-current", "page");
  });

  for (const theme of themes) {
    for (const mode of modes) {
      test(`${theme} ${mode.toLowerCase()}: agent and requester pages pass axe in English and Arabic`, async ({ page, baseURL }) => {
        test.setTimeout(180_000);
        await page.setViewportSize({ width: 1366, height: 900 });
        await signInAs(page, "agent", baseURL!);
        await page.goto("/en/incidents");
        await choose(page, theme, mode);
        for (const language of ["en", "ar"] as const) {
          await page.goto(`/${language}/incidents`);
          await settle(page);
          await expect(page.locator("html")).toHaveAttribute("data-theme", theme);
          await expect(page.locator("html")).toHaveAttribute("data-mode", mode.toLowerCase());
          await axe(page, `${theme} ${mode} ${language} incidents`);
          if (screenshots) {
            mkdirSync(screenshotDir, { recursive: true });
            await page.screenshot({ path: path.join(screenshotDir, `u1-agent-${theme}-${mode.toLowerCase()}-${language}.png`) });
            await page.getByTestId("side-nav").screenshot({ path: path.join(screenshotDir, `u1-side-menu-${theme}-${mode.toLowerCase()}-${language}.png`) });
          }
        }
        await choose(page, null, null);

        await page.context().clearCookies();
        await signInAs(page, "requester", baseURL!);
        await page.goto("/en");
        await choose(page, theme, mode);
        for (const language of ["en", "ar"] as const) {
          await page.goto(`/${language}`);
          await settle(page);
          await expect(page.locator("html")).toHaveAttribute("data-theme", theme);
          await axe(page, `${theme} ${mode} ${language} portal home`);
          if (screenshots) {
            await page.screenshot({ path: path.join(screenshotDir, `u1-portal-${theme}-${mode.toLowerCase()}-${language}.png`) });
          }
        }
        await choose(page, null, null);
      });
    }
  }

  test("on a phone the navigation is a drawer behind the Menu button", async ({ browser, baseURL }) => {
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
    const page = await context.newPage();
    await signInAs(page, "agent", baseURL!);
    await page.goto("/en/incidents");
    await expect(page.getByTestId("side-nav")).toBeHidden();
    const menu = page.locator("header").getByRole("button", { name: "Menu", exact: true });
    await expect(menu).toHaveAttribute("aria-expanded", "false");
    await menu.click();
    const drawer = page.getByTestId("nav-drawer");
    await expect(drawer).toBeVisible();
    await axe(page, "drawer");
    await drawer.getByRole("link", { name: "Workspace" }).click();
    await expect(page).toHaveURL(/\/en\/workspace/);
    await expect(drawer).toBeHidden();
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(1);
    await context.close();
  });
});
