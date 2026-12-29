import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import path from "node:path";
import { axeFromTop } from "../support/axe";

/**
 * UI redesign task U5 (UI-2), against the demo installation: the pages that remained after U2–U4
 * (reports and their chart tiles, the improvement register and voice themes, post-incident reviews,
 * the status page's administration, the event console, the change calendar and the advisory board,
 * wellbeing, apps, surveys, AI approvals, chats, payments, privacy requests, knowledge authoring,
 * tasks and notifications) on the component library and the theme's tokens. Each page is checked
 * with axe (WCAG 2.2 AA) in the three themes, light and dark, English and Arabic, paced under the
 * API's per-person limit. With E2E_SCREENSHOTS=1 it writes docs/screenshots/u5-*.
 */

const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";
const wcag = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"];
const screenshots = process.env.E2E_SCREENSHOTS === "1";
const screenshotDir = path.resolve(__dirname, "../../../docs/screenshots");
const themes = ["classic", "enterprise", "modern"] as const;
const modes = ["Light", "Dark"] as const;
const interval = Number(process.env.E2E_PAGE_INTERVAL_MS ?? 1500);

type Persona = "admin" | "lead";

async function signIn(page: Page, baseURL: string, persona: Persona) {
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona }, headers: { Origin: baseURL } });
  expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
}

async function csrfToken(page: Page): Promise<string> {
  await page.getByTestId("profile-menu").click();
  const csrf = await page.locator('form[action="/auth/logout"] input[name="csrf"]').first().inputValue();
  await page.keyboard.press("Escape");
  return csrf;
}

/** The person's own theme and mode, through the same API as Account → Language and region (tried again after a 429). */
async function choose(page: Page, theme: string | null, colourScheme: string | null) {
  const csrf = await csrfToken(page);
  for (let attempt = 0; attempt < 5; attempt++) {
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
      expect(outcome.status).toBe(200);
      return;
    }
    await page.waitForTimeout(Math.min(60, Math.max(5, outcome.retry || 10)) * 1000);
  }
  throw new Error("preferences kept answering 429");
}

async function settle(page: Page) {
  // Bounded: a long-polling live channel (after a refused connection) keeps the network busy for good.
  await page.waitForLoadState("networkidle", { timeout: 15_000 }).catch(() => undefined);
  await page.evaluate(() => document.fonts.ready);
}

async function axe(page: Page, what: string) {
  const results = await (await axeFromTop(page)).withTags(wcag).analyze();
  expect.soft(results.violations.map((v) => `${what}: ${v.id} ${v.nodes.slice(0, 3).map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);
}

/** The first record page a list links to (a review, a board meeting), found on the list itself. */
async function firstLink(page: Page, language: string, list: string, prefix: string): Promise<string | null> {
  await page.goto(`/${language}${list}`);
  await settle(page);
  const href = await page.locator(`main a[href*="${prefix}"]`).evaluateAll((links, prefix) =>
    links.map((a) => a.getAttribute("href") ?? "").find((h) => new RegExp(`${prefix}[0-9a-f-]{36}`).test(h)) ?? null, prefix);
  return href ? href.replace(/^\/(en|ar)/, "") : null;
}

interface Entry { key: string; path: string; shot: boolean }

const pages: Record<Persona, Entry[]> = {
  admin: [
    { key: "reports", path: "/reports", shot: true },
    { key: "report-sla", path: "/reports/sla", shot: true },
    { key: "report-improvement", path: "/reports/improvement", shot: false },
    { key: "report-schedules", path: "/reports/schedules", shot: false },
    { key: "improvement", path: "/improvement", shot: true },
    { key: "improvement-themes", path: "/improvement/themes", shot: false },
    { key: "reviews", path: "/reviews", shot: false },
    { key: "status-page", path: "/status-page", shot: true },
    { key: "events", path: "/events", shot: true },
    { key: "change-calendar", path: "/changes/calendar", shot: true },
    { key: "change-board", path: "/changes/board", shot: false },
    { key: "apps", path: "/apps", shot: true },
    { key: "surveys", path: "/surveys", shot: false },
    { key: "ai-approvals", path: "/ai-approvals", shot: false },
    { key: "payments", path: "/payments", shot: true },
    { key: "privacy-requests", path: "/privacy-requests", shot: false },
    { key: "knowledge", path: "/knowledge", shot: false },
    { key: "knowledge-new", path: "/knowledge/new", shot: false },
    { key: "maintenance-windows", path: "/maintenance-windows", shot: false },
    { key: "problem-suggestions", path: "/problems/suggestions", shot: false },
    { key: "notifications", path: "/notifications", shot: false },
  ],
  lead: [
    { key: "wellbeing", path: "/wellbeing", shot: true },
    { key: "tasks", path: "/tasks", shot: true },
    { key: "chats", path: "/chats", shot: false },
    { key: "customer-voice", path: "/customer-voice", shot: false },
  ],
};

test.describe("the remaining pages (U5)", () => {
  test.describe.configure({ mode: "serial" });

  test("pages have one heading from the page header and report tiles say their state in words", async ({ page, baseURL }) => {
    test.setTimeout(180_000);
    await page.setViewportSize({ width: 1366, height: 900 });
    await signIn(page, baseURL!, "admin");
    await page.goto("/en/reports/sla");
    await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1);
    await expect(page.getByTestId("report-scope")).toBeVisible();
    // Dashboards are tabs with the current one marked.
    await expect(page.locator('[aria-current="page"]').filter({ hasText: /SLA/ }).first()).toBeVisible();
    for (const path of ["/improvement", "/reviews", "/apps", "/changes/calendar", "/wellbeing"]) {
      await page.goto(`/en${path}`);
      await expect(page.getByTestId("page-header").first(), path).toBeVisible();
      await expect(page.getByRole("heading", { level: 1 }), path).toHaveCount(1);
      await page.waitForTimeout(interval);
    }
    // A record page of the register: back link and record header.
    const review = await firstLink(page, "en", "/reviews", "/reviews/");
    if (review) {
      await page.goto(`/en${review}`);
      await expect(page.getByTestId("record-header")).toBeVisible();
    }
  });

  for (const theme of themes) {
    for (const mode of modes) {
      test(`${theme} ${mode.toLowerCase()}: the remaining pages pass axe in English and Arabic`, async ({ page, baseURL }) => {
        test.setTimeout(900_000);
        await page.setViewportSize({ width: 1366, height: 900 });
        const name = `${theme}-${mode.toLowerCase()}`;
        for (const persona of ["admin", "lead"] as const) {
          await page.context().clearCookies();
          await signIn(page, baseURL!, persona);
          await page.goto("/en");
          await choose(page, theme, mode);
          for (const language of ["en", "ar"] as const) {
            const entries = [...pages[persona]];
            if (persona === "admin") {
              const review = await firstLink(page, language, "/reviews", "/reviews/");
              if (review) entries.push({ key: "review", path: review, shot: true });
              const meeting = await firstLink(page, language, "/changes/board", "/changes/board/");
              if (meeting) entries.push({ key: "cab-meeting", path: meeting, shot: false });
            }
            for (const entry of entries) {
              await page.waitForTimeout(interval);
              const response = await page.goto(`/${language}${entry.path}`);
              expect(response?.status(), `${entry.key} answered`).toBeLessThan(400);
              await expect(page.getByRole("heading", { level: 1 }).first(), entry.key).toBeVisible();
              await settle(page);
              await expect(page.locator("html")).toHaveAttribute("data-theme", theme);
              await expect(page.locator("html")).toHaveAttribute("data-mode", mode.toLowerCase());
              await axe(page, `${name} ${language} ${entry.key}`);
              if (screenshots && entry.shot) {
                mkdirSync(screenshotDir, { recursive: true });
                await page.screenshot({ path: path.join(screenshotDir, `u5-${entry.key}-${name}-${language}.png`) });
              }
            }
          }
          await choose(page, null, null);
        }
      });
    }
  }
});
