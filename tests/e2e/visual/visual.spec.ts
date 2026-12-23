import { expect, test, type Locator, type Page } from "@playwright/test";
import { axeFromTop } from "../support/axe";
import { choosePreferences, chooseVisitorMode, modes, themes, type Mode, type Theme } from "../support/theme";

/**
 * UI redesign task U6 (UI-3, WCAG 2.2 AA): visual-regression screenshots of the redesigned pages in
 * every theme (Zelvo Classic, Enterprise, Modern), light and dark, English and Arabic, on a desktop
 * and a phone, against a freshly seeded demo installation (`make demo`, then `make e2e-visual`).
 * Compare against a freshly installed demo, as CI does: a used or reset demo has other work on its
 * people's homes.
 *
 * - **What:** the shell and each role's home (requester, agent, team lead, administrator), one list
 *   (incidents), one record page (an incident), forms (Report a problem, a service's request form)
 *   and one Settings page per Settings category; on a phone the homes, the list, the record page,
 *   the form and the navigation drawer.
 * - **Stable pictures:** the browser's clock is frozen (`page.clock`), animations and the caret are
 *   off, the page is shown from its top, dates, times and the installation's identifiers are
 *   replaced with a fixed placeholder (`normalise`) and the live SLA clocks and "today" boxes are
 *   masked (`volatile`). The demo's sample data is seeded the same way on every installation.
 * - **Baselines** are made in the Playwright container (`mcr.microsoft.com/playwright`, the same
 *   version as `@playwright/test`), where browser and system fonts are pinned, and committed under
 *   `tests/e2e/visual/__screenshots__` (no personal data: the demo's fictional people only). CI's job
 *   "Visual regression" runs the same container and fails on differences above the threshold in
 *   playwright.config.ts, uploading the expected, actual and diff images. New baselines only come
 *   with a pull request that shows them (decision 8 of the plan): `make e2e-visual-update`.
 * - **WCAG in every theme:** each page is also checked with axe in its theme, mode and language.
 */

const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";
const wcag = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
/** Between two page visits, so a test stays under the API's per-person limit (600 calls a minute). */
const interval = Number(process.env.E2E_PAGE_INTERVAL_MS ?? 1200);
/** The frozen time of the browser (the demo's dates come from its seeding; they are replaced). */
const frozen = new Date("2026-12-01T06:30:00Z");
const desktop = { width: 1280, height: 800 };
const phone = { width: 390, height: 844 };

type Persona = "visitor" | "requester" | "agent" | "lead" | "admin";

interface Shot {
  /** File name part: `<key>-<theme>-<mode>-<language>.png`. */
  key: string;
  persona: Persona;
  /** A path, or how to find it from a list page. */
  path: string | { from: string; link: RegExp };
  /** Also on a phone. */
  phone?: boolean;
  /** Opens something first (the navigation drawer). */
  prepare?: (page: Page) => Promise<void>;
}

const shots: Shot[] = [
  // The shell and each role's home.
  { key: "home-visitor", persona: "visitor", path: "" },
  { key: "home-requester", persona: "requester", path: "", phone: true },
  { key: "home-agent", persona: "agent", path: "", phone: true },
  { key: "home-lead", persona: "lead", path: "" },
  { key: "home-admin", persona: "admin", path: "/admin" },
  // One list and one record page.
  { key: "list-incidents", persona: "agent", path: "/incidents?sort=number", phone: true },
  { key: "record-incident", persona: "agent", path: { from: "/incidents?sort=number", link: /\/incidents\/[0-9a-f-]{36}$/ }, phone: true },
  // Task R1: the runbooks' list, one runbook and their settings page.
  { key: "list-runbooks", persona: "agent", path: "/runbooks" },
  { key: "record-runbook", persona: "agent", path: { from: "/runbooks", link: /\/runbooks\/[0-9a-f-]{36}$/ } },
  { key: "settings-operations-automation", persona: "admin", path: "/settings/automation" },
  // Forms.
  { key: "form-report-problem", persona: "requester", path: "/my-incidents/new", phone: true },
  { key: "form-catalog", persona: "requester", path: "/catalog" },
  // One Settings page per Settings category (task U4).
  { key: "settings-index", persona: "admin", path: "/settings" },
  { key: "settings-organisation-branding", persona: "admin", path: "/settings/branding" },
  { key: "settings-people-roles", persona: "admin", path: "/settings/roles" },
  { key: "settings-service-desk-incidents", persona: "admin", path: "/settings/incidents" },
  { key: "settings-catalog-forms", persona: "admin", path: "/settings/forms" },
  { key: "settings-channels-notifications", persona: "admin", path: "/settings/notifications" },
  { key: "settings-operations-cmdb", persona: "admin", path: "/settings/cmdb" },
  { key: "settings-experience-voice", persona: "admin", path: "/settings/customer-voice" },
  { key: "settings-platform-record-types", persona: "admin", path: "/settings/record-types" },
  { key: "settings-installation-license", persona: "admin", path: "/settings/license" },
];

/** The phone's navigation drawer, opened from the top bar's Menu button. */
const drawer: Shot = {
  key: "shell-drawer",
  persona: "agent",
  path: "/incidents?sort=number",
  phone: true,
  prepare: async (page) => {
    await page.getByRole("button", { name: /^(Menu|القائمة)$/ }).first().click();
    await expect(page.getByRole("dialog")).toBeVisible();
  },
};

/**
 * What changes from run to run, because the demo is seeded at the time it is installed and the
 * server's clock keeps going: dates and times ("Updated 7 December 2026 at 10:02 PM", Hijri dates,
 * "2 hours ago"), the installation's own identifiers and the live SLA clocks. Text is made the same
 * on every run before the shot (`normalise`), so the layout does not move; boxes whose size is
 * fixed by the layout are masked.
 */
function volatile(page: Page): Locator[] {
  return [page.locator('[data-testid="live-sla"]'), page.locator('[data-testid="sla-clocks"]'), page.locator('[data-testid^="today-"]')];
}

/** Replaces dates, times and installation identifiers with a fixed placeholder in the page. */
async function normalise(page: Page) {
  await page.evaluate(() => {
    const placeholder = "‒‒";
    const d = "[0-9\u0660-\u0669]";
    const months = [
      "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December",
      "Jan", "Feb", "Mar", "Apr", "Jun", "Jul", "Aug", "Sep", "Sept", "Oct", "Nov", "Dec",
      "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر",
      "محرم", "صفر", "ربيع الأول", "ربيع الآخر", "جمادى الأولى", "جمادى الآخرة", "رجب", "شعبان", "رمضان", "شوال", "ذو القعدة", "ذو الحجة",
    ].join("|");
    const patterns = [
      // 7 December 2026 at 10:02 PM, ٧ ديسمبر ٢٠٢٦، ١٠:٠٢ م, December 7, 2026
      new RegExp(`${d}{1,2}\\s+(?:${months})(?:\\s+${d}{4})?(?:\\s*هـ)?(?:[,،]?\\s*(?:at|في|الساعة)?\\s*${d}{1,2}:${d}{2}(?:\\s*(?:AM|PM|ص|م)(?![\\p{L}]))?)?`, "gu"),
      new RegExp(`(?:${months})\\s+${d}{1,2},?\\s+${d}{4}`, "gu"),
      // 2026-12-07, 07/12/2026
      new RegExp(`${d}{4}-${d}{2}-${d}{2}(?:[T ]${d}{2}:${d}{2}(?::${d}{2})?(?:\\.\\d+)?Z?)?`, "gu"),
      new RegExp(`${d}{1,2}/${d}{1,2}/${d}{2,4}`, "gu"),
      // 10:02 PM, ١٠:٠٢ م
      new RegExp(`${d}{1,2}:${d}{2}(?::${d}{2})?(?:\\s*(?:AM|PM|ص|م)(?![\\p{L}]))?`, "gu"),
      // 2 hours ago, in 3 days, منذ ساعتين
      new RegExp(`(?:in\\s+)?${d}+\\s+(?:second|minute|hour|day|week|month|year)s?(?:\\s+ago)?`, "gu"),
      /منذ\s+\S+(?:\s+\S+)?/gu,
    ];
    // Dates and SLA states, and what is counted or listed by SLA state: the API works these out
    // against the real time on business calendars, so they change with the day the demo runs.
    // The demo's sample history (F2) is seeded back from the install day, skipping weekends, so
    // which tickets are still open, who has them and the unread count change with the weekday
    // the demo was installed: the homes' figures, the person's own work list, the team's figures
    // and the notification count are made the same too.
    const changing = [
      "time", "[data-volatile]",
      '[data-testid^="tile-"] > span:first-child',
      '[data-testid^="home-sla-list"]', '[data-col="atRisk"] a', '[data-col="incidents"] a', 'td[data-col="requests"]',
      '[data-testid="home-team"] td[data-col]:not([data-col="name"])', '[data-testid="home-wellbeing"] dd',
      '[data-testid="notification-count"] > span',
    ].join(", ");
    for (const el of Array.from(document.querySelectorAll(changing))) el.textContent = placeholder;
    // The Settings index warns while the malware definitions ClamAV loaded are older than the
    // warning period, which depends on the day the ClamAV image was built: left out of the picture.
    for (const el of Array.from(document.querySelectorAll('[data-testid="definitions-banner"]'))) el.remove();
    // A list of a different length would move everything below it: keep the section's heading
    // and put one placeholder line in place of its lists.
    for (const section of Array.from(document.querySelectorAll('[data-testid="home-my-work"]'))) {
      for (const child of Array.from(section.children).slice(1)) child.remove();
      const line = document.createElement("p");
      line.className = "text-sm text-ink-muted";
      line.textContent = placeholder;
      section.append(line);
    }
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    const nodes: Text[] = [];
    for (let n = walker.nextNode(); n; n = walker.nextNode()) nodes.push(n as Text);
    for (const node of nodes) {
      const parent = node.parentElement;
      if (!parent || parent.closest("script, style, textarea, input, [contenteditable]")) continue;
      let text = node.data;
      for (const pattern of patterns) text = text.replace(pattern, placeholder);
      if (text !== node.data) node.data = text;
    }
  });
}

const lastVisit = new WeakMap<Page, number>();

async function visit(page: Page, url: string) {
  const wait = (lastVisit.get(page) ?? 0) + interval - Date.now();
  if (wait > 0) await page.waitForTimeout(wait);
  lastVisit.set(page, Date.now());
  const response = await page.goto(url);
  expect(response?.status() ?? 0, `${url} answered`).toBeLessThan(400);
}

async function settle(page: Page) {
  await page.waitForLoadState("load");
  await page.locator("main").first().waitFor({ state: "visible" });
  // Lists and panels that load in the browser, web fonts and images.
  await page.waitForLoadState("networkidle", { timeout: 5_000 }).catch(() => undefined);
  await page.evaluate(() => document.fonts.ready);
  // Lazy images below the first screen never load, so waiting is limited.
  await page
    .waitForFunction(() => Array.from(document.images).every((i) => i.complete || i.loading === "lazy"), undefined, { timeout: 10_000 })
    .catch(() => undefined);
  await page.evaluate(() => window.scrollTo(0, 0));
}

async function signIn(page: Page, baseURL: string, persona: Persona, theme: Theme, mode: Mode) {
  await page.context().clearCookies();
  if (persona === "visitor") {
    await chooseVisitorMode(page, baseURL, mode);
    return;
  }
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona }, headers: { Origin: baseURL } });
  expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
  await visit(page, "/en");
  await settle(page);
  await choosePreferences(page, theme, mode);
}

async function resolvePath(page: Page, language: string, shot: Shot): Promise<string> {
  if (typeof shot.path === "string") return `/${language}${shot.path}`;
  await visit(page, `/${language}${shot.path.from}`);
  await settle(page);
  const link = shot.path.link;
  const href = await page.locator("main a[href]").evaluateAll(
    (links, source) => links.map((a) => a.getAttribute("href") ?? "").find((h) => new RegExp(source).test(h.split(/[?#]/)[0] ?? "")) ?? null,
    link.source,
  );
  expect(href, `${shot.key}: a link on ${shot.path.from}`).not.toBeNull();
  return href!;
}

async function capture(page: Page, shot: Shot, theme: Theme, mode: Mode, language: "en" | "ar", device: "desktop" | "phone") {
  const name = `${device}-${shot.key}-${theme}-${mode}-${language}.png`;
  const url = await resolvePath(page, language, shot);
  await visit(page, url);
  await settle(page);
  if (shot.persona !== "visitor") await expect(page.locator("html")).toHaveAttribute("data-theme", theme);
  await expect(page.locator("html")).toHaveAttribute("dir", language === "ar" ? "rtl" : "ltr");
  const results = await (await axeFromTop(page)).withTags(wcag).analyze();
  expect.soft(
    results.violations.map((v) => `${theme} ${mode} ${language} ${device} ${shot.key}: ${v.id} ${v.nodes.slice(0, 3).map((n) => n.target.join(" ")).join(", ")}`),
  ).toEqual([]);
  if (shot.prepare) await shot.prepare(page);
  await normalise(page);
  await expect.soft(page).toHaveScreenshot(name, { mask: volatile(page), animations: "disabled", caret: "hide" });
  // A shot that opened a dialog (the drawer) closes it, so the next click reaches the page.
  if (shot.prepare) {
    await page.keyboard.press("Escape");
    await expect(page.getByRole("dialog")).toHaveCount(0);
  }
}

test.describe.configure({ mode: "serial" });

for (const theme of themes) {
  for (const mode of modes) {
    test(`${theme} ${mode}: the shell, homes, a list, a record, forms and Settings look as approved`, async ({ page, baseURL }) => {
      test.setTimeout(30 * 60_000);
      await page.clock.setFixedTime(frozen);
      // Pages that keep animating (spinners) or announcing would never match; reduced motion stops them.
      await page.emulateMedia({ reducedMotion: "reduce", colorScheme: mode });
      const personas: Persona[] = ["visitor", "requester", "agent", "lead", "admin"];
      for (const persona of personas) {
        const mine = shots.filter((s) => s.persona === persona);
        const mobile = [...mine.filter((s) => s.phone), ...(drawer.persona === persona ? [drawer] : [])];
        await page.setViewportSize(desktop);
        await signIn(page, baseURL!, persona, theme, mode);
        for (const language of ["en", "ar"] as const) {
          for (const shot of mine) await capture(page, shot, theme, mode, language, "desktop");
          await page.setViewportSize(phone);
          for (const shot of mobile) await capture(page, shot, theme, mode, language, "phone");
          await page.setViewportSize(desktop);
        }
        if (persona !== "visitor") await choosePreferences(page, null, null);
      }
    });
  }
}
