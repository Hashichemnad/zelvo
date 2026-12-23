import { readFileSync } from "node:fs";
import { basename } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { axeFromTop } from "../support/axe";
import { mailpitUrl } from "../support/identity";
import { csrfToken } from "../support/theme";

/**
 * Task M4: the journeys of Phase 3 against the demo installation (`make demo`, then `make e2e-demo`),
 * in the government entity, signed in through the demo panel and in English:
 * the event console and maintenance windows (N1, N2), the public status page and a subscription by
 * email (N3, N4), a post-incident review's action item raised as a task (P1), an improvement item
 * made from a customer voice theme (P2), a survey answered (P3), a service request made by
 * conversation with the virtual agent and its approved action (V1, V2), a script version approved
 * and run by its workflow rule (X1), and a connector package imported, approved and configured (X3;
 * only with E2E_CONNECTOR_PACKAGE, made by scripts/e2e-connector-package.sh before the demo starts).
 * Runs after the other demo projects (project demo-phase3): it changes sample data they read.
 */

const wcag = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const tenant = process.env.E2E_DEMO_TENANT ?? "demo-municipality";
const stamp = Date.now().toString(36);

type Persona = "requester" | "agent" | "lead" | "admin";

async function signInAs(page: Page, persona: Persona, baseURL: string | undefined) {
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona }, headers: { Origin: baseURL ?? "http://localhost:3000" } });
  expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
}

async function noViolations(page: Page) {
  expect((await (await axeFromTop(page)).withTags(wcag).analyze()).violations).toEqual([]);
}

/** A message Mailpit received for the address whose text or HTML matches, with both. */
async function emailTo(address: string, matching: RegExp, timeoutMs = 90_000): Promise<string> {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    const search = await fetch(`${mailpitUrl}/api/v1/search?query=${encodeURIComponent(`to:"${address}"`)}`);
    if (search.ok) {
      const found = (await search.json()) as { messages: { ID: string; Subject: string }[] };
      for (const message of found.messages) {
        const full = (await (await fetch(`${mailpitUrl}/api/v1/message/${message.ID}`)).json()) as { Text: string; HTML: string };
        const text = `${full.Text}\n${full.HTML}`;
        if (matching.test(text)) return text;
      }
    }
    await new Promise((r) => setTimeout(r, 2_000));
  }
  throw new Error(`no email to ${address} matching ${matching}`);
}

/** The path of the first link in the email that goes to the page named. */
function linkIn(text: string, page: RegExp): string {
  const link = [...text.matchAll(/https?:\/\/[^\s"'<>]+/g)].map((m) => m[0].replaceAll("&amp;", "&")).find((url) => page.test(url));
  if (!link) throw new Error(`no link to ${page} in the email`);
  const url = new URL(link);
  return url.pathname + url.search + url.hash;
}

/** Calls the API through the web app's proxy as the signed-in person (CSRF token from the profile menu). */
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

/** The demo seeds AI turned off: the development ai-mock as provider of one feature, for one journey. */
async function useAiMock(page: Page, feature: string, enabled: boolean) {
  if (!enabled) {
    expect((await api(page, "PUT", `/ai/features/${feature}`, { enabled: false })).status).toBe(200);
    return;
  }
  const providers = await api(page, "GET", "/ai/providers");
  const existing = (providers.json?.items ?? providers.json ?? []).find((p: { name: string }) => p.name === "Development mock");
  const providerId = existing?.id ?? (await api(page, "POST", "/ai/providers", { name: "Development mock", kind: "OpenAICompatible", endpoint: "http://ai-mock:8097/v1" })).json.id;
  expect((await api(page, "PUT", `/ai/features/${feature}`, { enabled: true, providerId, model: "mock" })).status).toBe(200);
}

/** Sends a chat message and waits for the virtual agent's answer containing the text. */
async function say(page: Page, text: string, answer: RegExp, timeout = 30_000) {
  const chat = page.getByTestId("chat-window");
  await chat.getByPlaceholder("Write a message").fill(text);
  await chat.getByRole("button", { name: "Send" }).click();
  await expect(chat.getByText(answer).last()).toBeVisible({ timeout });
}

// Journeys across several people and background jobs take longer than one page.
test.describe.configure({ timeout: 180_000 });

test.describe("Phase 3 journeys", () => {
  test.skip(tenant !== "demo-municipality", "The journeys use the government entity's sample data.");

  test("the team lead acknowledges an alert group and finds the maintenance windows (N1, N2)", async ({ page, baseURL }) => {
    await signInAs(page, "lead", baseURL);
    await page.goto("/en/events");
    const console = page.getByTestId("event-console");
    await expect(console).toBeVisible();
    // The database server's alerts from Prometheus and email: one group with its incident.
    const group = page.getByTestId("alert-group").filter({ hasText: "INC-" }).first();
    await expect(group).toBeVisible();
    await group.getByRole("button", { name: "Show alerts" }).click();
    const detail = page.getByTestId("alert-group-detail");
    await expect(detail.getByTestId("alert-row").first()).toBeVisible();
    // A retry finds the group already acknowledged.
    if ((await detail.getByLabel("Note (what is being done)").count()) > 0) {
      await detail.getByLabel("Note (what is being done)").fill(`Database team is restarting the service ${stamp}`);
      await detail.getByRole("button", { name: "Acknowledge" }).click();
      await expect(detail).toContainText(`Database team is restarting the service ${stamp}`);
    }
    await expect(detail).toContainText("Acknowledged by");
    await noViolations(page);

    await page.goto("/en/maintenance-windows");
    const windows = page.getByTestId("maintenance-windows");
    await expect(windows.getByTestId("maintenance-window").filter({ hasText: "Supplier maintenance of the hosting platform" })).toBeVisible();
    await noViolations(page);
  });

  test("a visitor subscribes to the status page by email, gets an update and unsubscribes (N3, N4)", async ({ page, browser, baseURL }) => {
    const address = `status-${stamp}@visitors.example.org`;
    await page.goto("/en/status");
    await expect(page.getByTestId("overall-status")).toBeVisible();
    const form = page.getByTestId("status-subscribe");
    await form.getByLabel("Email address").fill(address);
    await form.getByRole("checkbox", { name: /privacy notice/ }).check();
    await form.getByRole("button", { name: "Subscribe" }).click();
    await expect(form.getByText("Check your email and open the link to confirm your subscription.")).toBeVisible();
    await noViolations(page);

    await page.goto(linkIn(await emailTo(address, /\/status\/confirm/), /\/status\/confirm/));
    await page.getByTestId("status-confirm").click();
    await expect(page.getByText("Your subscription is confirmed. You will get updates.")).toBeVisible();

    // The team lead posts an update of the planned maintenance; the subscriber is told.
    const staff = await browser.newPage();
    await signInAs(staff, "lead", baseURL);
    await staff.goto("/en/status-page");
    const notice = staff.getByTestId("status-admin-notice").filter({ hasText: "Planned maintenance of the hosting platform" });
    await expect(notice).toBeVisible();
    await notice.getByLabel("Update in English").fill(`The supplier confirmed the time ${stamp}.`);
    await notice.getByRole("button", { name: "Post update" }).click();
    await notice.getByText(/\d+ updates?/).click();
    await expect(notice).toContainText(`The supplier confirmed the time ${stamp}.`);
    await staff.close();

    const update = await emailTo(address, new RegExp(`The supplier confirmed the time ${stamp}`));
    await page.goto(linkIn(update, /\/status\/unsubscribe/));
    await page.getByTestId("status-unsubscribe").click();
    await expect(page.getByText("You are unsubscribed and will get no more updates.")).toBeVisible();
  });

  test("an incident manager adds an action item to a post-incident review and raises it as a task (P1)", async ({ page, baseURL }) => {
    await signInAs(page, "lead", baseURL);
    await page.goto("/en/reviews");
    await page.getByRole("link").filter({ hasText: /PIR-\d+/ }).first().click();
    await expect(page).toHaveURL(/\/en\/reviews\/[0-9a-f-]{36}$/);
    await expect(page.getByTestId("impact-facts")).toBeVisible();
    await expect(page.getByTestId("review-timeline")).toBeVisible();
    await noViolations(page);

    const title = `Add a second payment gateway route ${stamp}`;
    const follow = page.locator("section").filter({ has: page.getByRole("heading", { name: "Raise the action items" }) });
    await follow.getByRole("group", { name: "New action item" }).getByLabel("In English").fill(title);
    await follow.getByRole("button", { name: "Add the action item" }).click();
    const action = follow.getByRole("group", { name: title });
    await expect(action).toBeVisible();
    await action.getByLabel("Becomes").selectOption({ label: "Task" });
    await action.getByLabel("Owner group").selectOption({ index: 1 });
    await action.getByLabel("Due date").fill(new Date(Date.now() + 14 * 86_400_000).toISOString().slice(0, 10));
    await action.getByRole("button", { name: "Raise as a task" }).click();
    await expect(page.getByTestId("review-actions").getByRole("listitem").filter({ hasText: title })).toContainText("Task · Raised");
  });

  test("a team lead turns a customer voice theme into an improvement item (P2)", async ({ page, baseURL }) => {
    await signInAs(page, "lead", baseURL);
    await page.goto("/en/improvement/themes");
    await page.getByTestId("voice-theme").first().getByRole("link").first().click();
    await expect(page).toHaveURL(/\/en\/improvement\/themes\/[0-9a-f-]{36}$/);
    await noViolations(page);
    await page.getByTestId("theme-to-register").click();
    await expect(page).toHaveURL(/\/en\/improvement\/(new|[0-9a-f-]{36})/);
    if (page.url().includes("/new")) {
      await page.getByRole("button", { name: "Add to the register" }).click();
      await expect(page).toHaveURL(/\/en\/improvement\/[0-9a-f-]{36}$/);
    }
    await expect(page.locator("main")).toContainText(/CSI-\d+/);
    await noViolations(page);
  });

  test("the requester answers a survey (P3)", async ({ page, baseURL }) => {
    await signInAs(page, "requester", baseURL);
    await page.goto("/en/surveys");
    const list = page.getByTestId("my-surveys");
    await list.getByRole("link").first().click();
    await expect(page).toHaveURL(/\/en\/surveys\/[0-9a-f-]{36}$/);
    await expect(page.getByTestId("survey-privacy")).toBeVisible();
    await noViolations(page);
    // The scale's radio buttons sit inside their visible labels.
    const score = page.getByRole("group", { name: /recommend our service/ });
    await score.locator("label").filter({ hasText: /^9$/ }).click();
    await expect(score.getByRole("radio", { name: "9", exact: true })).toBeChecked();
    const effort = page.getByRole("group", { name: /How easy was it/ });
    await effort.locator("label").filter({ hasText: /^2$/ }).click();
    await expect(effort.getByRole("radio", { name: "2", exact: true })).toBeChecked();
    await page.getByLabel("Is there anything we could do better?").fill(`Quick help, thank you ${stamp}.`);
    await page.getByRole("button", { name: "Send my answers" }).click();
    await expect(page.getByText("Thank you. Your answers were sent.")).toBeVisible();
  });

  test("the requester asks the virtual agent for a laptop and a password reset (V1, V2)", async ({ page, browser, baseURL }) => {
    const admin = await browser.newPage();
    await signInAs(admin, "admin", baseURL);
    await admin.goto("/en");
    await useAiMock(admin, "virtualAgent", true);
    try {
      await converse(page, baseURL);
    } finally {
      await useAiMock(admin, "virtualAgent", false);
      await admin.close();
    }
  });

  async function converse(page: Page, baseURL: string | undefined) {
    await signInAs(page, "requester", baseURL);
    await page.goto("/en");
    await page.getByRole("button", { name: "Chat with us" }).click();
    const chat = page.getByTestId("chat-window");
    await chat.getByLabel("How can we help?").fill("I need a new laptop");
    await chat.getByRole("button", { name: "Start chat" }).click();
    await expect(chat.getByText(/Reply with the number of your choice/).last()).toBeVisible({ timeout: 30_000 });
    await say(page, "1", /Why do you need it\?/);
    await say(page, `My current laptop is five years old ${stamp}.`, /Please attach .* here in the chat/);
    // The service's required document, sent as a file in the chat (checked and scanned like every upload).
    const pdf = Buffer.from("%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[]/Count 0>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n");
    await chat.locator('input[type="file"]').first().setInputFiles({ name: "manager-approval.pdf", mimeType: "application/pdf", buffer: pdf });
    await expect(chat.getByText(/Reply "yes" to send it/).last()).toBeVisible({ timeout: 60_000 });
    // Sending the request waits for the document's malware scan, slower while other journeys run.
    await say(page, "yes", /REQ-\d+/, 60_000);
    await noViolations(page);

    // The approved action: signing in is the proof here, the person confirms.
    await say(page, "I forgot my password", /Reply "yes" to go ahead/);
    await say(page, "yes", /Reset link/);
  }

  test("an administrator approves a script version and its rule runs it for a new incident (X1)", async ({ page, browser, baseURL }) => {
    await signInAs(page, "admin", baseURL);
    await page.goto("/en/settings/scripts");
    await page.getByRole("link", { name: "Employee directory lookup" }).click();
    await expect(page).toHaveURL(/\/en\/settings\/scripts\/[0-9a-f-]{36}$/);
    await expect(page.getByText(/Version \d+ approved/)).toBeVisible();
    await noViolations(page);

    // A new draft by the administrator: the four-eyes rule keeps them from approving it.
    const code = page.getByLabel("Code");
    await code.fill(`${await code.inputValue()}\n// Checked ${stamp}\n`);
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByText(/Draft version \d+/).first()).toBeVisible();
    await expect(page.getByText("Someone other than the author and last editor of this version approves it.")).toBeVisible();
    await expect(page.getByRole("button", { name: "Approve this version" })).toHaveCount(0);

    // The demo has one administrator, so self-approval is turned on for this step and off again.
    const setSelfApproval = async (on: boolean) => {
      const csrf = await csrfToken(page);
      const status = await page.evaluate(async ({ csrf, on }) => {
        const current = await (await fetch("/bff/api/v1/settings/scripts")).json();
        const response = await fetch("/bff/api/v1/settings/scripts", {
          method: "PUT", headers: { "Content-Type": "application/json", "X-CSRF-Token": csrf }, body: JSON.stringify({ ...current, selfApproval: on }),
        });
        return response.status;
      }, { csrf, on });
      expect(status, "script settings saved").toBe(200);
    };
    await setSelfApproval(true);
    try {
      await page.reload();
      await page.getByRole("button", { name: "Approve this version" }).click();
      await expect(page.getByText(/Approved by/).first()).toBeVisible();
    } finally {
      await setSelfApproval(false);
    }

    // The requester reports an incident; the rule runs the approved script in the background.
    const requester = await browser.newPage();
    await signInAs(requester, "requester", baseURL);
    await requester.goto("/en/my-incidents/new");
    const title = `Printer on floor 3 is offline ${stamp}`;
    await requester.getByLabel("Title", { exact: true }).fill(title);
    // The demo's default incident form asks who is affected.
    await requester.getByRole("group", { name: /Who is affected/ }).getByRole("radio", { name: "Only me" }).check();
    await requester.getByRole("button", { name: "Report incident" }).click();
    await expect(requester.getByRole("heading", { level: 1, name: title })).toBeVisible();
    const incidentId = requester.url().split("/").pop() ?? "";
    await requester.close();

    await expect(async () => {
      await page.goto(`/en/incidents/${incidentId}`);
      await page.getByTestId("tab-conversation").click();
      // The script's internal note with what the directory knows (the demo directory's employee numbers are E-12345).
      await expect(page.getByRole("tabpanel", { name: /Conversation/ }).getByText(/E-\d{5}/).first()).toBeVisible({ timeout: 2_000 });
    }).toPass({ timeout: 90_000, intervals: [3_000] });
  });

  test("an administrator imports, approves and configures a connector package (X3)", async ({ page, baseURL }) => {
    const file = process.env.E2E_CONNECTOR_PACKAGE;
    test.skip(!file, "Set E2E_CONNECTOR_PACKAGE (scripts/e2e-connector-package.sh) before the demo starts.");
    await signInAs(page, "admin", baseURL);
    await page.goto("/en/settings/integrations/library");
    await page.getByTestId("library-file").setInputFiles({ name: basename(file!), mimeType: "application/octet-stream", buffer: readFileSync(file!) });
    await page.getByRole("button", { name: "Upload and check" }).click();
    await expect(page).toHaveURL(/\/en\/settings\/integrations\/library\/imports\/[0-9a-f-]{36}$/);
    await expect(page.locator("main")).toContainText("*.atlassian.net");
    await noViolations(page);
    await page.getByTestId("approve-package").click();
    await expect(page).toHaveURL(/\/en\/settings\/integrations\/library\/jira$/);

    await page.getByLabel(/Jira site address/).fill("https://zelvo-demo.atlassian.net");
    await page.getByLabel(/Jira account email/).fill("service-desk@municipality.example.ae");
    await page.getByLabel(/Project key for new issues/).fill("ITSM");
    // Made at run time, never a secret-looking literal.
    await page.getByLabel("Jira API token").fill(crypto.randomUUID());
    await page.getByTestId("configure-package").click();
    await expect(page.getByText(/Saved/).first()).toBeVisible();
    // Configured, so it is switched on (the demo has no internet: its lookup reports the host as unreachable).
    await expect(page.getByText("Connector: Jira · on")).toBeVisible();
    await noViolations(page);
    await page.getByRole("link", { name: "Back to the library" }).click();
    await expect(page.getByTestId("library-installed")).toContainText("Jira");
  });
});
