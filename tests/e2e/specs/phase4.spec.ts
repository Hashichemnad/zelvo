import { expect, test, type Page } from "@playwright/test";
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

type Persona = "requester" | "agent" | "lead" | "admin";

async function signInAs(page: Page, persona: Persona, baseURL: string | undefined) {
  const response = await page.request.post("/auth/demo", { form: { tenant, locale: "en", persona }, headers: { Origin: baseURL ?? "http://localhost:3000" } });
  expect(response.ok(), `demo sign-in as ${persona}`).toBeTruthy();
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
    // The requester's newest open incident.
    const requester = await browser.newPage();
    await fakeScreen(requester);
    await signInAs(requester, "requester", baseURL);
    await requester.goto("/en/my-incidents");
    const mine = await api(requester, "GET", "/incidents?pageSize=50");
    const open = (mine.json.items as { id: string; state: string }[]).find((i) => i.state !== "Closed" && i.state !== "Resolved");
    expect(open, "an open incident of the sample requester").toBeTruthy();

    const agent = await browser.newPage();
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
    await requester.reload();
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
