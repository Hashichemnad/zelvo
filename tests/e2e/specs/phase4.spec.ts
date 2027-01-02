import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { expect, test, type Browser, type Page } from "@playwright/test";
import { axeFromTop } from "../support/axe";
import { csrfToken } from "../support/theme";

/**
 * The journeys of Phase 4 against the demo installation (`make demo`, then `make e2e-demo`), in the
 * government entity, signed in through the demo panel and in English. Task S1: Settings → Recording
 * and co-browse, an agent asking for a screen recording, and the requester recording their screen,
 * watching the recording and attaching it. Headless browsers have no screen to share, so the page's
 * `getDisplayMedia` returns a canvas's stream: everything after it (the recorder, the size and
 * length limits, the preview, the upload with the API's checks) is the real thing.
 * Runs after the other demo projects (project demo-phase4): it changes sample data they read.
 */

const wcag = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";

type Persona = "requester" | "agent" | "lead" | "admin" | "executive";

async function signInAs(page: Page, persona: Persona, baseURL: string | undefined) {
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona }, headers: { Origin: baseURL ?? "http://localhost:3000" } });
  expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
}

/**
 * A page in its own context: axe cannot analyse pages made with `browser.newPage()`. Closing it closes the context;
 * when the browser itself closes at the end of the run, the context is already gone, so that refusal is ignored.
 */
async function newPage(browser: Browser): Promise<Page> {
  const context = await browser.newContext();
  const page = await context.newPage();
  page.on("close", () => {
    context.close().catch(() => undefined);
  });
  return page;
}

async function noViolations(page: Page) {
  expect((await (await axeFromTop(page)).withTags(wcag).analyze()).violations).toEqual([]);
}

/** Calls the API through the web app's proxy as the signed-in person. */
async function api(page: Page, method: string, path: string, body?: unknown): Promise<{ status: number; json: any }> {
  const csrf = await csrfToken(page);
  return page.evaluate(async ({ method, path, body, csrf }) => {
    const response = await fetch(`/bff/api/v1${path}`, {
      method, headers: { "Content-Type": "application/json", "X-CSRF-Token": csrf }, body: body === undefined ? undefined : JSON.stringify(body),
    });
    const text = await response.text();
    return { status: response.status, json: text ? JSON.parse(text) : null };
  }, { method, path, body, csrf });
}

/** A screen to share: a canvas that keeps drawing, captured as a stream. */
async function fakeScreen(page: Page) {
  await page.addInitScript(() => {
    const devices = navigator.mediaDevices;
    if (!devices) return;
    Object.defineProperty(devices, "getDisplayMedia", {
      configurable: true,
      value: async () => {
        const canvas = document.createElement("canvas");
        canvas.width = 320;
        canvas.height = 180;
        const context = canvas.getContext("2d")!;
        let frame = 0;
        setInterval(() => {
          context.fillStyle = `hsl(${(frame++ * 7) % 360} 60% 50%)`;
          context.fillRect(0, 0, 320, 180);
        }, 50);
        return canvas.captureStream(15);
      },
    });
  });
}

// Both groups use the same sample requester, whose portal tabs show co-browse requests: one at a time.
test.describe.configure({ mode: "serial" });

test.describe("Phase 4: screen recording (S1)", () => {
  test.describe.configure({ mode: "serial" });

  test("the administrator sets recording up in Settings", async ({ page, baseURL }) => {
    await signInAs(page, "admin", baseURL);
    await page.goto("/en/settings/recording");
    await expect(page.getByRole("heading", { level: 1, name: "Recording and co-browse" })).toBeVisible();
    const form = page.getByTestId("recording-settings");
    await expect(form.getByLabel("Let requesters record their screen")).toBeChecked();
    await form.getByLabel("Longest recording").selectOption("600");
    await form.getByRole("button", { name: "Save" }).click();
    await expect(page.getByTestId("save-bar")).toContainText("Settings saved.");
    await noViolations(page);
    const saved = await api(page, "GET", "/settings/recording");
    expect(saved.json).toMatchObject({ recordingEnabled: true, maxSeconds: 600, microphone: true });
    await form.getByLabel("Longest recording").selectOption("300");
    await form.getByRole("button", { name: "Save" }).click();
    await expect(page.getByTestId("save-bar")).toContainText("Settings saved.");
  });

  test("an agent asks for a recording and the requester records, watches and attaches it", async ({ browser, baseURL }) => {
    test.setTimeout(90_000);
    // The requester's newest open incident.
    const requester = await newPage(browser);
    await fakeScreen(requester);
    await signInAs(requester, "requester", baseURL);
    await requester.goto("/en/my-incidents");
    const mine = await api(requester, "GET", "/incidents?pageSize=50");
    const open = (mine.json.items as { id: string; state: string }[]).find((i) => i.state !== "Closed" && i.state !== "Resolved");
    expect(open, "an open incident of the sample requester").toBeTruthy();

    const agent = await newPage(browser);
    await signInAs(agent, "agent", baseURL);
    await agent.goto(`/en/incidents/${open!.id}#tab-conversation`);
    await agent.getByTestId("ask-recording").getByRole("button", { name: "Ask for a screen recording" }).click();
    await expect(agent.getByTestId("ask-recording")).toContainText("A reply asking for a recording was added");
    await noViolations(agent);
    await agent.close();

    // The agent's link opens the recorder's notice at once.
    await requester.goto(`/en/my-incidents/${open!.id}?record=1#record`);
    const notice = requester.getByRole("dialog", { name: "Record your screen" });
    await expect(notice).toContainText("Your screen may show personal information");
    await noViolations(requester);
    await notice.getByTestId("screen-recorder-start").click();
    const bar = requester.getByRole("region", { name: "Screen recording" });
    await expect(bar).toBeVisible();
    await expect(bar.getByRole("timer")).toContainText("0:02", { timeout: 10_000 });
    await bar.getByRole("button", { name: "Stop" }).click();
    const preview = requester.getByRole("dialog", { name: "Your recording" });
    await expect(preview.getByTestId("screen-recorder-preview")).toBeVisible();
    await noViolations(requester);
    await preview.getByTestId("screen-recorder-keep").click();
    await expect(requester.getByTestId("screen-recorder")).toContainText("Recording attached.");
    // The incident's own address: reloading the link with ?record=1 would open the recorder again.
    await requester.goto(`/en/my-incidents/${open!.id}`);
    await expect(requester.getByTestId("attachment-recording").first()).toContainText("Screen recording");
    const attachments = await api(requester, "GET", `/incidents/${open!.id}/attachments`);
    expect((attachments.json as { recordingSeconds: number | null }[]).some((a) => (a.recordingSeconds ?? 0) >= 2)).toBeTruthy();
    await requester.close();
  });

  test("Report an incident offers the recorder from the Create menu", async ({ page, baseURL }) => {
    await fakeScreen(page);
    await signInAs(page, "requester", baseURL);
    await page.goto("/en");
    await page.getByRole("button", { name: "Create" }).click();
    await page.getByRole("menuitem", { name: "Record my screen" }).click();
    await expect(page).toHaveURL(/\/en\/my-incidents\/new\?record=1/);
    await expect(page.getByRole("dialog", { name: "Record your screen" })).toBeVisible();
    await page.getByRole("button", { name: "Cancel" }).click();
    await expect(page.getByTestId("screen-recorder-open")).toBeVisible();
    await noViolations(page);
  });
});

/**
 * Task S2: co-browse. The agent asks from the requester's incident, the requester allows viewing in
 * their own browser, the agent sees the requester's page rebuilt from its document and outlines an
 * element on it; control needs a second consent and is taken back; the session ends with a note,
 * and nothing of the page is kept. Then "Get help": the requester's code, joined by the agent.
 */
test.describe("Phase 4: co-browse (S2)", () => {
  test.describe.configure({ mode: "serial" });

  test("the agent co-browses the requester's tab with their consent", async ({ browser, baseURL }) => {
    const requester = await newPage(browser);
    await signInAs(requester, "requester", baseURL);
    await requester.goto("/en/catalog");
    const mine = await api(requester, "GET", "/incidents?pageSize=50");
    const open = (mine.json.items as { id: string; state: string }[]).find((i) => i.state !== "Closed" && i.state !== "Resolved");
    expect(open, "an open incident of the sample requester").toBeTruthy();

    const agent = await newPage(browser);
    await signInAs(agent, "agent", baseURL);
    await agent.goto(`/en/incidents/${open!.id}#tab-conversation`);
    await agent.getByTestId("start-cobrowse").getByRole("button", { name: "Co-browse" }).click();
    await expect(agent).toHaveURL(/\/en\/cobrowse\/[0-9a-f-]+$/);
    await expect(agent.getByTestId("cobrowse-state")).toContainText("Waiting for the requester");

    // The requester is asked first, with what stays hidden.
    const consent = requester.getByRole("dialog", { name: /asks to see this tab/ });
    await expect(consent).toBeVisible({ timeout: 40_000 });
    await expect(consent).toContainText("Passwords, personal details in forms");
    await noViolations(requester);
    await consent.getByRole("button", { name: "Allow viewing" }).click();
    const bar = requester.getByTestId("cobrowse-bar");
    await expect(bar).toContainText("is viewing this tab");

    // The agent sees the page rebuilt and points at something on it.
    await expect(agent.getByTestId("cobrowse-state")).toContainText("Running", { timeout: 20_000 });
    const stage = agent.getByTestId("cobrowse-stage");
    await expect(stage).toBeVisible();
    await expect(agent.locator("[data-replay] iframe")).toBeAttached({ timeout: 20_000 });
    await expect(agent.getByText("/catalog", { exact: false }).first()).toBeVisible({ timeout: 20_000 });
    await stage.focus();
    await agent.keyboard.press("Enter");
    await expect(agent.getByTestId("cobrowse-status")).toContainText(/Outlined|Pointer shown/);
    await expect(requester.getByTestId("cobrowse-highlight")).toBeVisible({ timeout: 20_000 });
    await noViolations(agent);

    // Control needs a second consent and is taken back.
    await agent.getByTestId("cobrowse-ask-control").click();
    const control = requester.getByRole("dialog", { name: /asks to click and type for you/ });
    await expect(control).toBeVisible({ timeout: 20_000 });
    await control.getByRole("button", { name: "Allow control" }).click();
    await expect(bar).toContainText("may click and type");
    await expect(agent.getByTestId("cobrowse-control")).toContainText("Control allowed", { timeout: 20_000 });
    await bar.getByRole("button", { name: "Take back control" }).click();
    await expect(agent.getByTestId("cobrowse-control")).toContainText("Viewing only", { timeout: 20_000 });

    // A private page is never shown.
    await requester.goto("/en/account");
    await expect(agent.getByTestId("cobrowse-private")).toBeVisible({ timeout: 30_000 });

    // The agent ends it and adds a note.
    await agent.getByTestId("cobrowse-end").click();
    await agent.getByRole("dialog", { name: "End this co-browse session?" }).getByRole("button", { name: "End session" }).click();
    await expect(agent.getByTestId("cobrowse-state")).toContainText("Ended");
    await agent.getByTestId("cobrowse-note").fill("Showed where to find the laptop request.");
    await agent.getByTestId("cobrowse-note-save").click();
    await expect(agent.getByTestId("cobrowse-status")).toContainText("Note saved.");
    await expect(requester.getByTestId("cobrowse-bar")).toHaveCount(0, { timeout: 40_000 });
    await requester.close();

    // The team lead sees every session with the agent's note.
    const lead = await newPage(browser);
    await signInAs(lead, "lead", baseURL);
    await lead.goto("/en/cobrowse?show=all");
    await expect(lead.getByTestId("cobrowse-table")).toContainText("Showed where to find the laptop request.");
    await noViolations(lead);
    await lead.close();
    await agent.close();
  });

  test("the requester makes a Get help code and the agent joins with it", async ({ browser, baseURL }) => {
    const requester = await newPage(browser);
    await signInAs(requester, "requester", baseURL);
    await requester.goto("/en/help");
    await requester.getByTestId("get-help-link").click();
    await expect(requester.getByRole("heading", { level: 1, name: "Get help" })).toBeVisible();
    await requester.getByTestId("get-help-code-make").click();
    const code = (await requester.getByTestId("get-help-code-value").textContent())!.trim();
    expect(code).toMatch(/^\d{6}$/);
    await noViolations(requester);

    const agent = await newPage(browser);
    await signInAs(agent, "agent", baseURL);
    await agent.goto("/en/cobrowse");
    await noViolations(agent);
    await agent.getByTestId("cobrowse-code").fill(code);
    await agent.getByTestId("cobrowse-join").click();
    await expect(agent).toHaveURL(/\/en\/cobrowse\/[0-9a-f-]+$/);

    const consent = requester.getByRole("dialog", { name: /asks to see this tab/ });
    await expect(consent).toBeVisible({ timeout: 40_000 });
    await consent.getByRole("button", { name: "Not now" }).click();
    await expect(agent.getByTestId("cobrowse-status")).toContainText("The requester declined.", { timeout: 20_000 });
    await requester.close();
    await agent.close();
  });
});

/**
 * Module 30 in the sample service provider (`demo-msp`): two clients that never see each other, each
 * with its own look and administrator, and the provider's staff who serve both.
 */
test.describe("a service provider's clients (tasks T1 and T2)", () => {
  const provider = "demo-msp";
  async function signInAtProvider(page: Page, persona: string, baseURL: string | undefined, locale = "en") {
    const response = await page.request.post("/auth/demo", { form: { tenant: provider, locale, persona }, headers: { Origin: baseURL ?? "http://localhost:3000" } });
    expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
    // A page to call the API from (it holds the session's CSRF token).
    await page.goto(`/${locale}`);
  }

  test("a client's administrator has their client's home, look and people only", async ({ browser, baseURL }) => {
    const page = await newPage(browser);
    await signInAtProvider(page, "logistics-admin", baseURL);
    await page.goto("/en");
    await expect(page.getByTestId("client-home")).toBeVisible();
    await expect(page.getByRole("banner")).toContainText("Marina IT Help");
    await noViolations(page);
    await page.goto("/en/settings/users");
    await expect(page.getByTestId("users-table")).toContainText("Anita Joseph");
    await expect(page.getByTestId("users-table")).not.toContainText("Khalid");
    await expect(page.getByTestId("users-table")).not.toContainText("Omar Farouk");
    await noViolations(page);
    await page.goto("/en/reports");
    await expect(page.getByRole("link", { name: "Agent performance" })).toHaveCount(0);
    expect((await api(page, "GET", "/clients")).status).toBe(403);
    await page.close();
  });

  test("the clinic's administrator works in Arabic", async ({ browser, baseURL }) => {
    const page = await newPage(browser);
    await signInAtProvider(page, "clinic-admin", baseURL, "ar");
    await page.goto("/ar");
    await expect(page.getByTestId("client-home")).toBeVisible();
    await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
    await noViolations(page);
    await page.close();
  });

  test("the provider's administrator narrows lists to one client and changes its look", async ({ browser, baseURL }) => {
    const page = await newPage(browser);
    await signInAtProvider(page, "admin", baseURL);
    const clients = (await api(page, "GET", "/clients")).json as { id: string; key: string }[];
    const clinic = clients.find((c) => c.key === "palm-clinic")!.id;
    await page.goto(`/en/clients/${clinic}`);
    await expect(page.getByTestId("client-portal")).toBeVisible();
    await noViolations(page);
    await page.goto(`/en/settings/branding?client=${clinic}`);
    await expect(page.getByTestId("client-settings-picker").getByRole("combobox")).toHaveValue(clinic);
    await noViolations(page);
    const all = (await api(page, "GET", "/incidents")).json.totalCount as number;
    const one = (await api(page, "GET", `/incidents?client=${clinic}`)).json.totalCount as number;
    expect(one).toBeGreaterThan(0);
    expect(one).toBeLessThan(all);
    await page.close();
  });

  // Task T3: time on a ticket with the timer, the client's report, its contract and the settings.
  test("an agent logs time, and the client's service report counts it", async ({ browser, baseURL }) => {
    const agent = await newPage(browser);
    await signInAtProvider(agent, "agent", baseURL);
    // A timer of an earlier run would be in the way.
    await api(agent, "DELETE", "/me/timer");
    const incidents = (await api(agent, "GET", "/incidents?state=Assigned&pageSize=1")).json.items as { id: string }[];
    const incident = incidents[0] ?? ((await api(agent, "GET", "/incidents?pageSize=1")).json.items as { id: string }[])[0]!;
    await agent.goto(`/en/incidents/${incident.id}`);
    await agent.getByTestId("timer-start").click();
    await expect(agent.getByRole("timer")).toBeVisible();
    await noViolations(agent);
    // It is kept on the server: the Time page shows it too.
    await agent.goto("/en/time");
    await expect(agent.getByTestId("timer").getByRole("link")).toBeVisible();
    await noViolations(agent);
    await agent.getByTestId("timer-stop").click();
    await agent.getByTestId("time-form-stop").getByLabel("Note").fill("Checked the printer queue");
    await noViolations(agent);
    await agent.getByTestId("time-form-stop").getByRole("button", { name: "Log time" }).click();
    await expect(agent.getByTestId("time-list")).toContainText("Checked the printer queue");
    await agent.goto(`/en/incidents/${incident.id}#tab-time`);
    const form = agent.getByTestId("time-form-add");
    await form.getByLabel("Minutes").fill("20");
    await form.getByRole("button", { name: "Log time" }).click();
    await expect(agent.getByTestId("ticket-time")).toContainText("20 min");
    await noViolations(agent);
    await agent.close();

    const admin = await newPage(browser);
    await signInAtProvider(admin, "admin", baseURL);
    const clients = (await api(admin, "GET", "/clients")).json as { id: string; key: string }[];
    const clinic = clients.find((c) => c.key === "palm-clinic")!.id;
    await admin.goto(`/en/clients/${clinic}`);
    await expect(admin.getByTestId("client-contract")).toContainText("30 hours");
    await admin.getByTestId("client-report").click();
    await expect(admin.getByTestId("billing-report")).toContainText("Palm Family Clinic");
    await expect(admin.getByTestId("billing-by-person")).toBeVisible();
    await noViolations(admin);
    await admin.goto("/en/settings/time");
    await expect(admin.getByTestId("work-type").first()).toBeVisible();
    await noViolations(admin);
    await admin.close();

    // The client's own administrator reads the same report in Arabic, without names of staff.
    const client = await newPage(browser);
    await signInAtProvider(client, "clinic-admin", baseURL, "ar");
    await client.goto("/ar/reports/billing");
    await expect(client.getByTestId("billing-report")).toBeVisible();
    await expect(client.getByTestId("billing-by-person")).toHaveCount(0);
    await noViolations(client);
    expect((await api(client, "GET", "/time-entries")).status).toBe(403);
    await client.close();
  });
});

test.describe("runbooks (R1)", () => {
  test("an agent runs an approved runbook on an incident and follows it step by step", async ({ browser, baseURL }) => {
    test.setTimeout(90_000);
    const agent = await newPage(browser);
    await signInAs(agent, "agent", baseURL);
    await agent.goto("/en/runbooks");
    await expect(agent.getByTestId("runbook-row")).toHaveCount(2);
    await noViolations(agent);

    // The sample alert's incident, which already has one run.
    const runs = await api(agent, "GET", "/runbook-runs?dryRun=false");
    const ticketId = runs.json.items.find((r: { ticket: { id: string } | null }) => r.ticket).ticket.id as string;
    await agent.goto(`/en/incidents/${ticketId}#tab-runbook`);
    await agent.getByTestId("runbook-choice").selectOption({ label: "RBK-000001 · Clear temporary files" });
    await expect(agent.getByLabel(/^Server/)).not.toHaveValue("");
    await agent.getByTestId("runbook-start").click();
    const run = agent.getByTestId("runbook-run");
    await expect(run.getByRole("status").first()).toContainText("Succeeded", { timeout: 40_000 });
    await expect(run.getByTestId("run-step-enough")).toContainText("Succeeded");
    await noViolations(agent);

    // What it did is an internal note of the incident.
    const comments = await api(agent, "GET", `/incidents/${ticketId}/comments`);
    expect(JSON.stringify(comments.json)).toContain("RBK-000001/");
    await agent.close();
  });

  test("an administrator changes a runbook: draft, dry run, approval", async ({ browser, baseURL }) => {
    test.setTimeout(90_000);
    const admin = await newPage(browser);
    await signInAs(admin, "admin", baseURL);
    await admin.goto("/en/settings/automation");
    await noViolations(admin);
    // One sample administrator: self-approval for the length of the test.
    await admin.getByLabel("People may approve runbooks they wrote").check();
    await admin.getByRole("button", { name: "Save", exact: true }).click();
    await expect(admin.getByText("Saved.")).toBeVisible();

    await admin.goto("/en/runbooks");
    // A draft an earlier try left behind would keep its steps.
    const list = await api(admin, "GET", "/runbooks");
    const clear = list.json.items.find((r: { key: string }) => r.key === "clear-temporary-files");
    await api(admin, "DELETE", `/runbooks/${clear.id}/draft`);
    await admin.getByRole("link", { name: "Clear temporary files" }).first().click();
    await admin.getByRole("tab", { name: /^Steps/ }).click();
    const editor = admin.getByTestId("runbook-editor");
    await editor.getByRole("combobox", { name: /^Kind of step/ }).selectOption({ label: "Wait" });
    await editor.getByRole("button", { name: "Add step" }).click();
    const added = editor.getByTestId("step-step3");
    await added.getByLabel(/English/).first().fill("Let the disk settle");
    await added.getByLabel(/Arabic/).first().fill("انتظار استقرار القرص");
    await added.getByLabel("Seconds to wait").fill("5");
    await noViolations(admin);
    await editor.getByRole("button", { name: "Save draft" }).click();
    await expect(editor.getByText(/Draft saved/)).toBeVisible();

    await admin.getByRole("tab", { name: /^Versions/ }).click();
    const draft = admin.getByTestId("runbook-draft");
    // The server comes from the item a run is for, so a dry run of the draft asks for it.
    await draft.getByRole("textbox", { name: /^Server/ }).fill("web-01");
    await draft.getByRole("button", { name: "Start a dry run" }).click();
    await expect(draft.getByTestId("runbook-run").getByRole("status").first()).toContainText("Succeeded", { timeout: 40_000 });
    await draft.getByLabel("Risk level").selectOption({ label: "Low risk" });
    await draft.getByRole("button", { name: "Approve", exact: true }).click();
    await expect(admin.getByText("Version 2")).toBeVisible();
    await expect(draft).toHaveCount(0);
    await api(admin, "PUT", "/settings/runbooks", { selfApproval: false });
    await admin.close();
  });
});

test.describe("automatic runs (R2)", () => {
  test("a team lead sees what a high-risk restart would do and gives the first approval", async ({ browser, baseURL }) => {
    const lead = await newPage(browser);
    await signInAs(lead, "lead", baseURL);
    await lead.goto("/en/ai-approvals");
    await expect(lead.getByRole("heading", { level: 1 })).toHaveText("Approvals for automation");
    const list = await api(lead, "GET", "/ai/approvals?kind=runbook");
    const mine = list.json.items.find((a: { permission: string }) => a.permission === "runbooks.run");
    expect(mine).toBeTruthy();
    await lead.getByRole("button", { name: "Show what it would do" }).first().click();
    await expect(lead.getByTestId("runbook-approval")).toContainText("nginx");
    await noViolations(lead);

    // Only the first of two: nothing starts yet.
    expect((await api(lead, "POST", `/ai/approvals/${mine.id}/approve`, {})).status).toBe(200);
    const run = await api(lead, "GET", `/runbook-runs/${mine.runbookRunId}`);
    expect(run.json.run.status).toBe("WaitingApproval");
    await lead.close();
  });

  test("an administrator pauses all automatic runs and resumes them", async ({ browser, baseURL }) => {
    const admin = await newPage(browser);
    await signInAs(admin, "admin", baseURL);
    await admin.goto("/en/settings/automation");
    await admin.getByRole("button", { name: "Pause all automatic runs" }).click();
    const dialog = admin.getByRole("alertdialog").or(admin.getByRole("dialog"));
    await noViolations(admin);
    await dialog.getByRole("button", { name: "Pause all automatic runs" }).click();
    await expect(admin.getByText("All automatic runs are paused")).toBeVisible();

    await admin.goto("/en/admin");
    await expect(admin.getByTestId("admin-automation")).toContainText("All paused");
    await admin.goto("/en/settings/automation");
    await admin.getByRole("button", { name: "Resume automatic runs" }).click();
    await expect(admin.getByText("Automatic runs are on")).toBeVisible();
    await admin.close();
  });
});

test.describe("runbooks in packages (R3)", () => {
  test("a package's runbooks are shown before approval and installed as drafts", async ({ browser, baseURL }) => {
    const jira = process.env.E2E_CONNECTOR_PACKAGE;
    test.skip(!jira, "Set E2E_CONNECTOR_PACKAGE (scripts/e2e-connector-package.sh) before the demo starts.");
    const admin = await newPage(browser);
    await signInAs(admin, "admin", baseURL);
    await admin.goto("/en/settings/integrations/library");
    await admin.getByTestId("library-file").setInputFiles({
      name: "ansible-automation.connector", mimeType: "application/octet-stream", buffer: readFileSync(join(dirname(jira!), "ansible-automation.connector")),
    });
    await admin.getByRole("button", { name: "Upload and check" }).click();
    const runbooks = admin.getByTestId("package-runbooks");
    await expect(runbooks).toContainText("Restart a service with Ansible");
    await expect(runbooks).toContainText("approval of a second person");
    await noViolations(admin);
    if (process.env.E2E_SCREENSHOTS === "1") {
      await admin.screenshot({ path: "../../docs/screenshots/r3-package-preview-en.png", fullPage: true });
      await admin.goto(admin.url().replace("/en/", "/ar/"));
      await expect(runbooks).toContainText("إعادة تشغيل خدمة عبر أنسيبل");
      await noViolations(admin);
      await admin.screenshot({ path: "../../docs/screenshots/r3-package-preview-ar.png", fullPage: true });
      await admin.goto(admin.url().replace("/ar/", "/en/"));
    }

    await admin.getByTestId("approve-package").click();
    await expect(admin).toHaveURL(/\/en\/settings\/integrations\/library\/ansible-automation$/);
    await admin.getByLabel(/Address of the controller/).fill("https://awx.municipality.example.ae/api");
    await admin.getByLabel(/Template that restarts a service/).fill("7");
    await admin.getByLabel("Access token").fill(crypto.randomUUID());
    await admin.getByTestId("configure-package").click();
    await expect(admin.getByText(/Saved/).first()).toBeVisible();
    await expect(admin.getByText("Connector: Ansible Automation Platform · on")).toBeVisible();
    await expect(admin.getByText(/not approved yet/).first()).toBeVisible();
    await noViolations(admin);

    // Only a draft: the package never approves what its runbooks do.
    await admin.getByRole("link", { name: "Restart a service with Ansible" }).click();
    await expect(admin.getByRole("heading", { level: 1 })).toContainText("Restart a service with Ansible");
    await admin.getByRole("tab", { name: /^Versions/ }).click();
    await expect(admin.getByTestId("runbook-draft")).toBeVisible();
    await admin.close();
  });
});

test.describe("ISO/IEC 20000 evidence (Q2)", () => {
  test("an executive reads the evidence, verifies the audit log and downloads the packs", async ({ browser, baseURL }) => {
    test.setTimeout(120_000);
    const executive = await newPage(browser);
    await signInAs(executive, "executive", baseURL);
    await executive.goto("/en?home=agent");
    await expect(executive.getByTestId("home-evidence")).toContainText("Packs are scheduled");
    await executive.getByTestId("nav-evidence").click();
    await expect(executive.getByRole("heading", { level: 1, name: "ISO/IEC 20000 evidence" })).toBeVisible();
    await executive.getByTestId("verify-audit").click();
    await expect(executive.getByTestId("evidence-audit")).toHaveAttribute("data-state", "valid");
    await expect(executive.getByTestId("evidence-audit")).toContainText("Verified by");

    // The current quarter, which the demo's records are in; a sample opens its record.
    const now = new Date();
    await executive.getByLabel("Quarter").selectOption({ index: 0 });
    await executive.getByTestId("evidence-filter").getByRole("button").click();
    await expect(executive).toHaveURL(new RegExp(`from=${now.getUTCFullYear()}-`));
    await noViolations(executive);
    if (process.env.E2E_SCREENSHOTS === "1") await executive.screenshot({ path: "../../docs/screenshots/q2-evidence-en.png", fullPage: true });
    const csrf = await csrfToken(executive);
    const query = executive.url().split("?")[1];
    const workbook = await executive.request.get(`/bff/api/v1/reports/evidence/table?${query}&format=xlsx&language=ar`);
    expect(workbook.status()).toBe(200);
    expect(workbook.headers()["content-type"]).toContain("spreadsheetml");
    const pdf = await executive.request.post(`/bff/api/v1/reports/evidence/exports?${query}&language=ar`, { headers: { "X-CSRF-Token": csrf, Origin: baseURL ?? "http://localhost:3000" }, data: {} });
    expect(pdf.status()).toBe(202);

    await executive.goto(`/ar/reports/evidence?${query}`);
    await expect(executive.getByTestId("evidence-section-changes")).toBeVisible();
    await noViolations(executive);
    if (process.env.E2E_SCREENSHOTS === "1") await executive.screenshot({ path: "../../docs/screenshots/q2-evidence-ar.png", fullPage: true });
    await executive.close();

    // Agents do not see it.
    const agent = await newPage(browser);
    await signInAs(agent, "agent", baseURL);
    await agent.goto("/en/reports/evidence");
    await expect(agent.getByTestId("reports-no-access")).toBeVisible();
    await expect(agent.getByTestId("nav-evidence")).toHaveCount(0);
    await agent.close();
  });
});
