import { expect, test, type Page } from "@playwright/test";
import { axeFromTop } from "../support/axe";

/**
 * Demo mode (task D), against the demo installation (`make demo`, then `make e2e-demo`): the demo
 * panel, one-click switching between demo users and sample organisations, and "Reset demo".
 * Runs as its own Playwright project (E2E_DEMO=1), one test after another, because it resets the demo.
 */

const apiUrl = process.env.API_URL ?? "http://localhost:8080";

async function openPanel(page: Page) {
  const summary = page.locator("summary", { has: page.locator("#demo-panel-heading") });
  await summary.click();
  return page.getByRole("region", { name: /Demo|العرض التوضيحي/ });
}

async function lastResetAt(tenant: string): Promise<string | null> {
  const response = await fetch(`${apiUrl}/api/v1/demo`, { headers: { "X-Zelvo-Tenant": tenant } });
  return ((await response.json()) as { lastResetAt: string | null }).lastResetAt;
}

/** The demo reset job's state (a background job since the L1 fix). */
async function resetState(tenant: string): Promise<string> {
  const response = await fetch(`${apiUrl}/api/v1/demo/reset`, { headers: { "X-Zelvo-Tenant": tenant } });
  return ((await response.json()) as { state: string }).state;
}

test.describe.configure({ mode: "serial" });

test.describe("demo mode", () => {
  test("visitors see the demo panel with one demo user per persona, accessible in both languages", async ({ page }) => {
    await page.goto("/en");

    const panel = await openPanel(page);
    await expect(panel.getByRole("button", { name: /Agent\s*Hamad Al Ketbi/ })).toBeVisible();
    await expect(panel.getByRole("button")).toHaveCount(8); // six personas and the two other organisations
    expect((await (await axeFromTop(page)).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"]).analyze()).violations).toEqual([]);

    await page.goto("/ar");
    const arabic = await openPanel(page);
    await expect(arabic.getByRole("button", { name: /موظف الدعم/ })).toBeVisible();
    await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
    expect((await (await axeFromTop(page)).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"]).analyze()).violations).toEqual([]);
  });

  // Task N3: the sample organisation's public status page, open to visitors, in both languages.
  test("visitors read the public status page with its services, the resolved outage and planned maintenance", async ({ page }) => {
    await page.goto("/en/status");
    await expect(page.getByTestId("overall-status")).toBeVisible();
    expect(await page.getByTestId("status-component").count()).toBeGreaterThan(0);
    await expect(page.getByRole("heading", { name: "Planned maintenance", exact: true })).toBeVisible();
    await expect(page.getByRole("heading", { name: "Past 90 days", exact: true })).toBeVisible();
    // Task N4: the subscription form.
    await expect(page.getByRole("heading", { name: "Get updates", exact: true })).toBeVisible();
    await expect(page.getByLabel("Email address")).toBeVisible();
    await page.getByRole("link", { name: "Show Hijri dates" }).click();
    await expect(page).toHaveURL(/calendar=hijri/);
    await page.goto("/ar/status");
    await expect(page.getByRole("heading", { name: "الصيانة المجدولة", exact: true })).toBeVisible();
    const feed = await page.request.get("/status.atom?lang=ar");
    expect(feed.ok()).toBe(true);
    expect(await feed.text()).toContain("<feed");
  });

  test("one click signs in as a demo agent, second factor included, and another click switches to the admin", async ({ page }) => {
    await page.goto("/en");
    await (await openPanel(page)).getByRole("button", { name: /Agent\s*Hamad Al Ketbi/ }).click();

    // No sign-in form: back on Zelvo, signed in, in the organisation's default language (Arabic).
    await expect(page).toHaveURL(/localhost:3000\/ar$/);
    await expect(page.getByTestId("profile-menu")).toHaveAccessibleName(/Hamad Al Ketbi/);
    await page.goto("/en/account");
    await expect(page.getByText("agent@municipality.example")).toBeVisible();

    await (await openPanel(page)).getByRole("button", { name: /Tenant administrator\s*Fatima Al Hammadi/ }).click();
    await expect(page.getByTestId("profile-menu")).toHaveAccessibleName(/Fatima Al Hammadi/);
    // Staff roles need a second factor; the demo sign-in counts as one, so Settings opens.
    await page.goto("/en/settings/language");
    await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
    await expect(page).toHaveURL(/\/en\/settings\/language$/);
  });

  test("the admin resets the demo after confirming", async ({ page }) => {
    // Resetting empties and reseeds both sample organisations (six months of sample data since F2).
    test.setTimeout(240_000);
    await page.goto("/en");
    await (await openPanel(page)).getByRole("button", { name: /Tenant administrator\s*Fatima Al Hammadi/ }).click();
    await expect(page.getByTestId("profile-menu")).toHaveAccessibleName(/Fatima Al Hammadi/);
    const before = await lastResetAt("demo-company");

    await page.goto("/en");
    const panel = await openPanel(page);
    await panel.getByRole("button", { name: "Reset demo" }).click();
    await expect(panel.getByText(/The audit log is kept/)).toBeVisible();
    await panel.getByRole("button", { name: "Reset now" }).click();

    // The reset runs as a background job; the panel shows its progress until it ends, then reloads.
    await expect(panel.getByRole("progressbar", { name: "Progress of the reset" })).toBeVisible();
    await expect.poll(() => resetState("demo-municipality"), { timeout: 180_000 }).toBe("Succeeded");
    expect(await lastResetAt("demo-company")).not.toBe(before);
    // Still signed in after the reset, and told it finished.
    await expect(page.getByTestId("profile-menu")).toHaveAccessibleName(/Fatima Al Hammadi/, { timeout: 30_000 });
  });

  test("requesters do not see the reset, and the panel opens the other sample organisation", async ({ page }) => {
    await page.goto("/en");
    await (await openPanel(page)).getByRole("button", { name: /Requester\s*Mariam Al Suwaidi/ }).click();
    await expect(page.getByTestId("profile-menu")).toHaveAccessibleName(/Mariam Al Suwaidi/);
    await page.goto("/en");
    let panel = await openPanel(page);
    await expect(panel.getByRole("button", { name: "Reset demo" })).toHaveCount(0);

    await panel.getByRole("button", { name: /Gulf Horizon Trading/ }).click();
    await expect(page).toHaveURL(/localhost:3000\/en$/);
    // A visitor of the company now: its own demo users.
    await expect(page.getByTestId("profile-menu")).toHaveCount(0);
    panel = await openPanel(page);
    await panel.getByRole("button", { name: /Agent\s*Daniel Mathew/ }).click();
    await expect(page.getByTestId("profile-menu")).toHaveAccessibleName(/Daniel Mathew/);
    await expect(page).toHaveURL(/\/en$/);
  });
});
