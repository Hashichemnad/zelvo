import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import path from "node:path";
import { axeFromTop } from "../support/axe";

/**
 * UI redesign task U2 (UI-2, UI-4), against the demo installation: the agent's and the team
 * lead's homes with the switch between homes, the list pattern (filter panel, sortable headers,
 * column choice kept on the device), the record page pattern (summary header, tabs kept in the
 * address, side panel) and the workspace's resizable panes; then the homes, the incident list,
 * an incident's page and the workspace in the three themes, light and dark, English and Arabic,
 * each checked with axe (WCAG 2.2 AA). With E2E_SCREENSHOTS=1 it writes the pull request's
 * screenshots into docs/screenshots (`u2-*`).
 */

const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";
const wcag = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"];
const screenshots = process.env.E2E_SCREENSHOTS === "1";
const screenshotDir = path.resolve(__dirname, "../../../docs/screenshots");
const themes = ["classic", "enterprise", "modern"] as const;
const modes = ["Light", "Dark"] as const;

async function signInAs(page: Page, persona: "agent" | "lead", baseURL: string) {
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona }, headers: { Origin: baseURL } });
  expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
}

/** The person's own theme and mode, through the same API as Account → Language and region. */
async function choose(page: Page, theme: string | null, colourScheme: string | null) {
  await page.getByTestId("profile-menu").click();
  const csrf = await page.locator('form[action="/auth/logout"] input[name="csrf"]').first().inputValue();
  await page.keyboard.press("Escape");
  // Other demo projects sign in as the same sample people at the same time, so the API's
  // per-person limit can answer 429: wait as its Retry-After says and try again.
  for (let attempt = 1; ; attempt++) {
    const { status, retryAfter } = await page.evaluate(async ({ csrf, theme, colourScheme }) => {
      const current = await fetch("/bff/api/v1/me/preferences");
      if (current.status === 429) return { status: 429, retryAfter: current.headers.get("Retry-After") };
      const me = await current.json();
      const response = await fetch("/bff/api/v1/me/preferences", {
        method: "PUT",
        headers: { "Content-Type": "application/json", "X-CSRF-Token": csrf },
        body: JSON.stringify({ language: me.language, calendar: me.calendar, digits: me.digits, theme, colourScheme }),
      });
      return { status: response.status, retryAfter: response.headers.get("Retry-After") };
    }, { csrf, theme, colourScheme });
    if (status !== 429 || attempt === 5) {
      expect(status).toBe(200);
      return;
    }
    await page.waitForTimeout(Math.min(60, Math.max(5, Number(retryAfter) || 10)) * 1000);
  }
}

/**
 * The pages here make many API calls each (homes, record pages); as in the WCAG audit, visits are
 * paced so the API's per-person limit (600 calls a minute) is never reached.
 */
const pageIntervalMs = Number(process.env.E2E_PAGE_INTERVAL_MS ?? 3000);
const lastVisit = new WeakMap<Page, number>();

async function visit(page: Page, url: string) {
  const wait = (lastVisit.get(page) ?? 0) + pageIntervalMs - Date.now();
  if (wait > 0) await page.waitForTimeout(wait);
  lastVisit.set(page, Date.now());
  await page.goto(url);
}

async function settle(page: Page) {
  await page.waitForLoadState("networkidle", { timeout: 15_000 }).catch(() => undefined);
  await page.evaluate(() => document.fonts.ready);
}

async function axe(page: Page, what: string) {
  const results = await (await axeFromTop(page)).withTags(wcag).analyze();
  expect(results.violations.map((v) => `${what}: ${v.id} ${v.nodes.slice(0, 3).map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);
}

async function shoot(page: Page, name: string) {
  if (!screenshots) return;
  mkdirSync(screenshotDir, { recursive: true });
  await page.screenshot({ path: path.join(screenshotDir, `${name}.png`) });
}

/**
 * The first incident of the staff list, newest first. When the API's per-person limit was reached
 * (other demo projects use the same sample people), the list renders without rows: the page is
 * loaded again after a pause instead of waiting for rows that never come.
 */
async function firstIncident(page: Page, language: string): Promise<string> {
  const link = page.getByTestId("data-table").locator('tbody a[href*="/incidents/"]').first();
  for (let attempt = 1; ; attempt++) {
    await visit(page, `/${language}/incidents?open=true`);
    try {
      await link.waitFor({ timeout: 15_000 });
      break;
    } catch (error) {
      if (attempt === 5) throw error;
      await page.waitForTimeout(15_000);
    }
  }
  return (await link.getAttribute("href"))!.split("/").pop()!;
}

test.describe("workspace and lists (U2)", () => {
  test.describe.configure({ mode: "serial" });

  test("the agent's home links their work, queues, SLA alerts and approvals", async ({ page, baseURL }) => {
    await signInAs(page, "agent", baseURL!);
    await page.goto("/en");
    const home = page.getByTestId("agent-home");
    await expect(home.getByRole("heading", { level: 1 })).toContainText("My work");
    await expect(home.getByTestId("tile-mine")).toHaveAttribute("href", /assignee=me/);
    await expect(home.getByRole("heading", { name: "SLA alerts in my groups" })).toBeVisible();
    await expect(home.getByRole("heading", { name: "My approvals" })).toBeVisible();
    // Decision 7: a switch to the other homes the person's roles allow.
    const homes = page.getByRole("navigation", { name: "Home pages" });
    await expect(homes.getByRole("link", { name: "My work" })).toHaveAttribute("aria-current", "page");
    await homes.getByRole("link", { name: "Self-service" }).click();
    await expect(page.getByRole("heading", { level: 1, name: "How can we help?" })).toBeVisible();
    await axe(page, "portal home for staff");
  });

  test("the team lead's home shows the team by name, not as a ranking", async ({ page, baseURL }) => {
    await signInAs(page, "lead", baseURL!);
    await page.goto("/en");
    const home = page.getByTestId("lead-home");
    await expect(home).toBeVisible();
    await expect(home.getByText("This is not a ranking.")).toBeVisible();
    await expect(home.getByRole("heading", { name: "Breaches and tickets at risk" })).toBeVisible();
    await expect(home.getByRole("heading", { name: "Approvals waiting" })).toBeVisible();
    const names = await home.getByTestId("home-team").locator("tbody th").allTextContents();
    expect(names).toEqual([...names].sort((a, b) => a.localeCompare(b, "en")));
    await page.getByRole("navigation", { name: "Home pages" }).getByRole("link", { name: "My work" }).click();
    await expect(page.getByTestId("agent-home")).toBeVisible();
  });

  test("lists filter, sort on the server and keep the chosen columns on the device", async ({ page, baseURL }) => {
    await signInAs(page, "agent", baseURL!);
    await page.goto("/en/incidents");
    const filters = page.getByRole("form", { name: /Filter/ });
    await filters.getByLabel("State").selectOption("New");
    await filters.getByRole("button", { name: "Apply" }).click();
    await expect(page).toHaveURL(/state=New/);
    await expect(page.getByTestId("filter-panel")).toContainText("1 in use");

    await page.getByTestId("sort-number").click();
    await expect(page).toHaveURL(/state=New.*sort=number|sort=number.*state=New/);
    await expect(page.locator('thead th[data-col="number"]')).toHaveAttribute("aria-sort", "ascending");
    await page.getByTestId("sort-number").click();
    await expect(page.locator('thead th[data-col="number"]')).toHaveAttribute("aria-sort", "descending");

    await page.getByTestId("column-choice").click();
    await page.getByTestId("column-requester").click();
    await page.keyboard.press("Escape");
    await expect(page.locator('thead th[data-col="requester"]')).toBeHidden();
    await page.reload();
    await expect(page.locator('thead th[data-col="requester"]')).toBeHidden();
    await page.getByTestId("column-choice").click();
    await page.getByRole("menuitem", { name: "Show every column" }).click();
    await expect(page.locator('thead th[data-col="requester"]')).toBeVisible();
  });

  test("record pages open a tab from the address and the workspace panes resize by keyboard", async ({ page, baseURL }) => {
    await signInAs(page, "agent", baseURL!);
    const id = await firstIncident(page, "en");
    await page.goto(`/en/incidents/${id}#tab-history`);
    await expect(page.getByRole("tab", { name: "History" })).toHaveAttribute("aria-selected", "true");
    await expect(page.getByTestId("record-header").getByRole("heading", { level: 1 })).toBeVisible();
    await expect(page.getByRole("complementary", { name: "About this record" })).toBeVisible();
    await page.getByRole("tab", { name: "Details" }).click();
    await expect(page).toHaveURL(/#tab-details$/);

    await page.setViewportSize({ width: 1600, height: 900 });
    await page.goto(`/en/workspace/${id}`);
    await expect(page.getByTestId("workspace-detail").getByRole("tab", { name: /Conversation/ })).toHaveAttribute("aria-selected", "true");
    const separator = page.getByRole("separator", { name: "Width of the incident list" });
    const before = Number(await separator.getAttribute("aria-valuenow"));
    await separator.focus();
    await page.keyboard.press("ArrowRight");
    await expect(separator).toHaveAttribute("aria-valuenow", String(before + 16));
    await page.reload();
    await expect(page.getByRole("separator", { name: "Width of the incident list" })).toHaveAttribute("aria-valuenow", String(before + 16));
    await page.getByRole("separator", { name: "Width of the incident list" }).focus();
    await page.keyboard.press("ArrowLeft");
  });

  for (const theme of themes) {
    for (const mode of modes) {
      const m = mode.toLowerCase();
      test(`${theme} ${m}: homes, list, record page and workspace pass axe in English and Arabic`, async ({ page, baseURL }) => {
        test.setTimeout(240_000);
        await page.setViewportSize({ width: 1366, height: 900 });
        await signInAs(page, "agent", baseURL!);
        await visit(page, "/en");
        await choose(page, theme, mode);
        for (const language of ["en", "ar"] as const) {
          await visit(page, `/${language}`);
          await settle(page);
          await expect(page.locator("html")).toHaveAttribute("data-theme", theme);
          await expect(page.getByTestId("agent-home")).toBeVisible();
          await axe(page, `${theme} ${mode} ${language} agent home`);
          await shoot(page, `u2-agent-home-${theme}-${m}-${language}`);

          // Opens the list (again, only if the API's limit emptied it) and reads its first incident.
          const id = await firstIncident(page, language);
          await settle(page);
          await axe(page, `${theme} ${mode} ${language} incident list`);
          await shoot(page, `u2-incidents-${theme}-${m}-${language}`);

          await visit(page, `/${language}/incidents/${id}`);
          await settle(page);
          await axe(page, `${theme} ${mode} ${language} incident page`);
          await shoot(page, `u2-incident-${theme}-${m}-${language}`);

          await visit(page, `/${language}/workspace/${id}`);
          await settle(page);
          await axe(page, `${theme} ${mode} ${language} workspace`);
          await shoot(page, `u2-workspace-${theme}-${m}-${language}`);
        }
        await choose(page, null, null);

        await page.context().clearCookies();
        await signInAs(page, "lead", baseURL!);
        await visit(page, "/en");
        await choose(page, theme, mode);
        for (const language of ["en", "ar"] as const) {
          await visit(page, `/${language}`);
          await settle(page);
          await expect(page.getByTestId("lead-home")).toBeVisible();
          await axe(page, `${theme} ${mode} ${language} team lead home`);
          await shoot(page, `u2-lead-home-${theme}-${m}-${language}`);
        }
        await choose(page, null, null);
      });
    }
  }
});
