import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import path from "node:path";
import { axeFromTop } from "../support/axe";
import { chooseVisitorMode, choosePreferences, modes, themes } from "../support/theme";

/**
 * Task M4: screenshots of the Phase 3 pages (events, the status page, post-incident reviews,
 * continual improvement, surveys and experience targets, the virtual agent, scripts and the
 * integration library) in the three themes, light and dark, English and Arabic, written to
 * docs/screenshots as n1-, n3-, p1-, p2-, p3-, v1-, v2-, x1- and x3-*. Each page is also checked
 * with axe. Only with E2E_SCREENSHOTS=1; runs after demo-phase3, so the Jira package it installed
 * and the answers it sent show.
 */

const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";
const wcag = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"];
const screenshotDir = path.resolve(__dirname, "../../../docs/screenshots");
const interval = Number(process.env.E2E_PAGE_INTERVAL_MS ?? 1500);

type Persona = "admin" | "lead" | "visitor";

interface Entry { key: string; path: string | ((page: Page, language: string) => Promise<string | null>) }

async function settle(page: Page) {
  // Bounded: a long-polling live channel (after a refused connection) keeps the network busy for good.
  await page.waitForLoadState("networkidle", { timeout: 15_000 }).catch(() => undefined);
  await page.evaluate(() => document.fonts.ready);
}

/** The first record page a list links to, found on the list itself. */
function firstLink(list: string, prefix: string, except = "/imports/") {
  return async (page: Page, language: string): Promise<string | null> => {
    await page.goto(`/${language}${list}`);
    await settle(page);
    const href = await page.locator(`main a[href*="${prefix}"]`).evaluateAll((links, { prefix, except }) =>
      links.map((a) => a.getAttribute("href") ?? "").find((h) => h.includes(prefix) && h.split(prefix)[1]?.length > 0 && !h.includes(except) && !h.endsWith("/new")) ?? null, { prefix, except });
    return href ? href.replace(/^\/(en|ar)/, "") : null;
  };
}

const pages: Record<Persona, Entry[]> = {
  admin: [
    { key: "n1-event-console", path: "/events" },
    { key: "n1-event-rules", path: "/settings/event-rules" },
    { key: "n3-status-page-admin", path: "/status-page" },
    { key: "p1-review", path: firstLink("/reviews", "/reviews/") },
    { key: "p2-improvement-register", path: "/improvement" },
    { key: "p2-voice-themes", path: "/improvement/themes" },
    { key: "p3-survey-results", path: firstLink("/settings/surveys", "/settings/surveys/") },
    { key: "p3-experience-report", path: "/reports/experience" },
    { key: "v2-virtual-agent-actions", path: "/settings/ai/virtual-agent-actions" },
    { key: "x1-script", path: firstLink("/settings/scripts", "/settings/scripts/") },
    { key: "x3-library", path: "/settings/integrations/library" },
    { key: "x3-package", path: firstLink("/settings/integrations/library", "/settings/integrations/library/") },
  ],
  lead: [{ key: "v1-chats", path: "/chats" }],
  visitor: [{ key: "n3-status-page", path: "/status" }],
};

test.describe("Phase 3 screenshots (task M4)", () => {
  test.skip(process.env.E2E_SCREENSHOTS !== "1", "Set E2E_SCREENSHOTS=1 to write the Phase 3 screenshots.");
  // One after another: each changes the same sample people's own theme and mode.
  test.describe.configure({ mode: "serial" });

  for (const theme of themes) {
    for (const mode of modes) {
      test(`${theme} ${mode}: the Phase 3 pages`, async ({ page, baseURL }) => {
        test.setTimeout(900_000);
        await page.setViewportSize({ width: 1366, height: 900 });
        mkdirSync(screenshotDir, { recursive: true });
        const name = `${theme}-${mode}`;
        // Visitors always see the tenant's theme (Zelvo Classic in the demo), so only that theme has their shots.
        const personas = theme === "classic" ? (["admin", "lead", "visitor"] as const) : (["admin", "lead"] as const);
        for (const persona of personas) {
          await page.context().clearCookies();
          if (persona === "visitor") {
            await chooseVisitorMode(page, baseURL!, mode);
          } else {
            const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona }, headers: { Origin: baseURL! } });
            expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
            await page.goto("/en");
            await choosePreferences(page, theme, mode);
          }
          for (const language of ["en", "ar"] as const) {
            for (const entry of pages[persona]) {
              const target = typeof entry.path === "string" ? entry.path : await entry.path(page, language);
              if (!target) continue;
              await page.waitForTimeout(interval);
              const response = await page.goto(`/${language}${target}`);
              expect(response?.status(), `${entry.key} answered`).toBeLessThan(400);
              await expect(page.getByRole("heading", { level: 1 }).first(), entry.key).toBeVisible();
              await settle(page);
              await expect(page.locator("html")).toHaveAttribute("data-mode", mode);
              if (persona !== "visitor") await expect(page.locator("html")).toHaveAttribute("data-theme", theme);
              const results = await (await axeFromTop(page)).withTags(wcag).analyze();
              expect.soft(results.violations.map((v) => `${name} ${language} ${entry.key}: ${v.id} ${v.nodes.slice(0, 3).map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);
              await page.screenshot({ path: path.join(screenshotDir, `${entry.key}-${name}-${language}.png`) });
            }
          }
          if (persona !== "visitor") await choosePreferences(page, null, null);
        }
      });
    }
  }
});
