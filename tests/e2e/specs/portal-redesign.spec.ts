import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import path from "node:path";
import { axeFromTop } from "../support/axe";

/**
 * UI redesign task U3 (UI-2, UI-4), against the demo installation: the requester's pages in the new
 * style (the search-first home, catalog and service cards, the request form with the service beside
 * it, My tickets, a request's own page, help, contact us, approvals, the public status page and the
 * chat) in the three themes, light and dark, English and Arabic, each checked with axe (WCAG 2.2
 * AA). With E2E_SCREENSHOTS=1 it also writes the screenshots of the pull request into docs/screenshots.
 */

const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";
const wcag = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"];
const screenshots = process.env.E2E_SCREENSHOTS === "1";
const screenshotDir = path.resolve(__dirname, "../../../docs/screenshots");
const themes = ["classic", "enterprise", "modern"] as const;
const modes = ["Light", "Dark"] as const;
const chat = { en: { open: "Chat with us", dialog: "Live chat" }, ar: { open: "تحدّث معنا", dialog: "المحادثة المباشرة" } } as const;

async function signInAsRequester(page: Page, baseURL: string) {
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona: "requester" }, headers: { Origin: baseURL } });
  expect(response.ok(), "demo sign-in as the requester").toBeTruthy();
}

async function csrfToken(page: Page): Promise<string> {
  // The sign-out form (with the session's CSRF token) is in the profile menu.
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

/** A service the requester may request and one of their own service requests, from the demo's sample data. */
async function sampleIds(page: Page): Promise<{ service: string; request: string | null }> {
  return page.evaluate(async () => {
    const catalog = await (await fetch("/bff/api/v1/catalog/published?topLevel=true")).json();
    const service = (catalog.services as { id: string; type: string; kind?: string; state: string }[])
      .find((s) => s.type === "Internal" && s.state === "Active" && s.kind !== "Bundle") ?? catalog.services[0];
    const mine = await (await fetch("/bff/api/v1/me/tickets?type=ServiceRequest&open=false&pageSize=5")).json();
    const request = (mine.items as { path: string }[])[0]?.path.split("/").pop() ?? null;
    return { service: service.id, request };
  });
}

test.describe("portal and requester pages (U3)", () => {
  test.describe.configure({ mode: "serial" });

  test("requesters get their few entries, and My tickets covers their own pages (decision 6)", async ({ page, baseURL }) => {
    await page.setViewportSize({ width: 1366, height: 900 });
    await signInAsRequester(page, baseURL!);
    await page.goto("/en");
    const nav = page.getByRole("navigation", { name: "Main" });
    for (const name of ["Home", "Services", "Report a problem", "My tickets", "Contact us", "Help"]) {
      await expect(nav.getByRole("link", { name, exact: true }).first()).toBeVisible();
    }
    // No staff areas.
    await expect(nav.getByRole("link", { name: "Workspace" })).toHaveCount(0);
    await expect(page.getByTestId("portal-hero").getByRole("heading", { level: 1 })).toBeVisible();
    await expect(page.getByTestId("portal-report")).toBeVisible();

    await page.goto("/en/my-requests");
    await expect(nav.getByRole("link", { name: "My tickets" })).toHaveAttribute("aria-current", "page");
    await expect(page.getByRole("navigation", { name: "Breadcrumb" })).toContainText("My tickets");
  });

  test("visitors get the shell without staff areas", async ({ page }) => {
    await page.goto("/en/catalog");
    const nav = page.getByRole("navigation", { name: "Main" });
    await expect(nav.getByRole("link", { name: "Services" })).toHaveAttribute("aria-current", "page");
    await expect(nav.getByRole("link", { name: "My tickets" })).toHaveCount(0);
    await expect(nav.getByRole("link", { name: "Incidents" })).toHaveCount(0);
    await expect(page.getByTestId("catalog-service").first()).toBeVisible();
    await axe(page, "visitor catalog");
  });

  for (const theme of themes) {
    for (const mode of modes) {
      test(`${theme} ${mode.toLowerCase()}: requester pages pass axe in English and Arabic`, async ({ page, baseURL }) => {
        test.setTimeout(360_000);
        await page.setViewportSize({ width: 1366, height: 900 });
        await signInAsRequester(page, baseURL!);
        await page.goto("/en");
        await choose(page, theme, mode);
        const ids = await sampleIds(page);
        const pages: { key: string; path: string; ready: (p: Page) => Promise<void>; shot: boolean }[] = [
          { key: "home", path: "", ready: (p) => expect(p.getByTestId("portal-hero")).toBeVisible(), shot: true },
          { key: "catalog", path: "/catalog", ready: (p) => expect(p.getByTestId("catalog-service").first()).toBeVisible(), shot: true },
          { key: "service", path: `/catalog/${ids.service}`, ready: (p) => expect(p.getByTestId("service-view")).toBeVisible(), shot: false },
          { key: "request", path: `/catalog/${ids.service}/request`, ready: (p) => expect(p.getByTestId("service-summary")).toBeVisible(), shot: true },
          { key: "my-tickets", path: "/my-tickets", ready: (p) => expect(p.getByTestId("my-tickets-page")).toBeVisible(), shot: true },
          ...(ids.request ? [{ key: "my-request", path: `/my-requests/${ids.request}`, ready: (p: Page) => expect(p.getByTestId("record-header")).toBeVisible(), shot: true }] : []),
          { key: "help", path: "/help", ready: (p) => expect(p.getByTestId("help-center")).toBeVisible(), shot: false },
          { key: "contact", path: "/contact", ready: (p) => expect(p.getByTestId("contact-complaint")).toBeVisible(), shot: false },
          { key: "approvals", path: "/approvals", ready: (p) => expect(p.getByRole("heading", { level: 1 })).toBeVisible(), shot: false },
          { key: "status", path: "/status", ready: (p) => expect(p.getByTestId("overall-status")).toBeVisible(), shot: true },
        ];
        for (const language of ["en", "ar"] as const) {
          for (const entry of pages) {
            await page.goto(`/${language}${entry.path}`);
            await entry.ready(page);
            await settle(page);
            await expect(page.locator("html")).toHaveAttribute("data-theme", theme);
            await expect(page.locator("html")).toHaveAttribute("data-mode", mode.toLowerCase());
            await axe(page, `${theme} ${mode} ${language} ${entry.key}`);
            if (screenshots && entry.shot) {
              mkdirSync(screenshotDir, { recursive: true });
              await page.screenshot({ path: path.join(screenshotDir, `u3-${entry.key}-${theme}-${mode.toLowerCase()}-${language}.png`) });
            }
          }
          // The chat's look (the portal's chat window, the same one the widget shows on other websites).
          await page.goto(`/${language}`);
          const launcher = page.getByRole("button", { name: chat[language].open });
          // The launcher appears once the portal's chat widget has loaded (the demo turns one on).
          if (await launcher.waitFor({ timeout: 10_000 }).then(() => true, () => false)) {
            await launcher.click();
            await expect(page.getByRole("dialog", { name: chat[language].dialog })).toBeVisible();
            await settle(page);
            await axe(page, `${theme} ${mode} ${language} chat`);
            if (screenshots) await page.screenshot({ path: path.join(screenshotDir, `u3-chat-${theme}-${mode.toLowerCase()}-${language}.png`) });
          }
        }
        await choose(page, null, null);
      });
    }
  }
});
