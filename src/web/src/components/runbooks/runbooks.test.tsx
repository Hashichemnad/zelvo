import type { ReactElement } from "react";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { ConfirmProvider } from "@/components/ui/useConfirm";
import { moveStep, newStep, placeholdersFor, typedInput, type Run, type Runbook, type RunbookChoice, type RunbookParts, type RunbookStep } from "@/lib/runbooks";
import { RunbookEditor } from "./RunbookEditor";
import { RunbookPanel } from "./RunbookPanel";
import { RunbookRecord } from "./RunbookRecord";
import { RunView } from "./RunView";

vi.mock("@/i18n/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), refresh: vi.fn() }),
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

// No live channel here: the view reads the run again by itself.
vi.mock("@/lib/live", () => ({ useLive: () => "off" }));

function renderWithIntl(ui: ReactElement, { locale = "en" }: { locale?: "en" | "ar" } = {}) {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai"><ConfirmProvider>{ui}</ConfirmProvider></NextIntlClientProvider>);
}

const display = { locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" } as const;
const parts: RunbookParts = {
  scripts: [{ id: "s1", key: "clear", name: { en: "Clear files", ar: "مسح الملفات" }, version: 2, inputs: [{ key: "host", type: "Text", required: true, label: { en: "Host", ar: null } }], outputs: [{ key: "freed", type: "Number", required: false, label: { en: "Freed", ar: null } }] }],
  connectors: [{ id: "c1", name: "Automation", operations: [{ key: "launch", name: { en: "Launch", ar: null }, method: "POST", inputs: ["host"], results: ["state"], givesReference: true }, { key: "status", name: { en: "Status", ar: null }, method: "GET", inputs: ["jobId"], results: ["state"], givesReference: false }] }],
  mcpServers: [], changeTemplates: [],
};
const clear: RunbookStep = { key: "clear", type: "Script", name: { en: "Clear", ar: "مسح" }, script: { scriptId: "s1" }, inputs: { host: "{{item.name}}" } };
const wait: RunbookStep = { key: "settle", type: "Wait", name: { en: "Settle", ar: "انتظار" }, waitSeconds: 30 };

function runbook(steps: RunbookStep[] = [clear, wait]): Runbook {
  const version = {
    id: "v1", number: 1, state: "Draft", source: "Manual", classes: [], configurationItems: [], groups: [], inputs: [], steps, stepTargets: [], changesSystems: false, changeTemplate: null, proposedRisk: "Low", risk: null,
    contentHash: "h", problems: [], dryRun: null, canApprove: false, createdBy: null, createdAt: "2026-12-01T08:00:00Z", updatedBy: null, updatedAt: "2026-12-01T08:00:00Z", approvedBy: null, approvedAt: null,
  } as const;
  return { id: "r1", number: "RBK-000001", key: "clear", name: { en: "Clear", ar: "مسح" }, description: { en: null, ar: null }, active: true, lastRunAt: null, current: null, draft: version as unknown as Runbook["draft"], versions: [], createdAt: "", updatedAt: "", etag: '"1"' };
}

function run(change: Partial<Run> = {}): Run {
  return {
    run: { id: "run1", number: "RUN-000001", runbook: { id: "r1", name: { en: "Clear files", ar: "مسح الملفات" } }, version: 1, risk: "Low", trigger: "Manual", dryRun: false, status: "WaitingForPerson", ticket: null, alertGroup: null, configurationItem: null, change: null, requestedBy: { id: "u", displayName: "Aisha" }, code: null, error: null, createdAt: "2026-12-01T08:00:00Z", startedAt: null, finishedAt: null },
    input: {}, inputs: [], stopRequestedBy: null, canStop: true, canConfirm: true,
    steps: [{ id: "x", phase: "Forward", position: 0, key: "ask", name: { en: "Ask", ar: "سؤال" }, type: "Confirm", status: "WaitingForPerson", attempts: 1, request: "Restart web-01?", output: {}, externalReference: null, message: null, decidedBy: null, code: null, error: null, startedAt: null, finishedAt: null }],
    ...change,
  };
}

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });
afterEach(() => vi.unstubAllGlobals());

describe("runbook helpers", () => {
  it("offers earlier steps' outputs only", () => {
    const steps = [clear, wait];
    expect(placeholdersFor(steps, 0, [], parts)).not.toContain("step.clear.freed");
    expect(placeholdersFor(steps, 1, [{ key: "path", label: {}, type: "Text", required: true }], parts)).toEqual(expect.arrayContaining(["step.clear.freed", "input.path"]));
  });
  it("moves steps within the list and gives new ones a free key", () => {
    expect(moveStep(["a", "b"], 1, -1)).toEqual(["b", "a"]);
    const list = ["a", "b"];
    expect(moveStep(list, 1, 1)).toBe(list);
    expect(newStep("Wait", [{ ...wait, key: "step2" }]).key).toBe("step3");
  });
  it("turns texts into the input's type", () => {
    expect(typedInput("Number", "5")).toBe(5);
    expect(typedInput("Text", " ")).toBeUndefined();
    expect(typedInput("Boolean", "true")).toBe(true);
  });
});

describe("RunbookEditor", () => {
  it("moves a step by keyboard-friendly buttons, announces it and saves the order", async () => {
    const fetched = vi.fn<typeof fetch>(async () => json(runbook([wait, clear])));
    vi.stubGlobal("fetch", fetched);
    const onSaved = vi.fn();
    renderWithIntl(<RunbookEditor runbook={runbook()} parts={parts} classes={[]} groups={[]} csrfToken="t" onSaved={onSaved} />);
    fireEvent.click(screen.getByRole("button", { name: "Move Settle up" }));
    expect(screen.getByText("Settle is now step 1 of 2")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Save draft" }));
    await waitFor(() => expect(onSaved).toHaveBeenCalled());
    const body = JSON.parse(String(fetched.mock.calls[0]![1]!.body)) as { steps: RunbookStep[] };
    expect(body.steps.map((s) => s.key)).toEqual(["settle", "clear"]);
  });
  it("offers what the chosen script takes", () => {
    renderWithIntl(<RunbookEditor runbook={runbook([clear])} parts={parts} classes={[]} groups={[]} csrfToken="t" onSaved={() => {}} />);
    expect(within(screen.getByTestId("step-clear")).getByLabelText("host")).toHaveValue("{{item.name}}");
  });
});

describe("RunView", () => {
  it.each([["en", "Confirm and go on"], ["ar", "تأكيد ومتابعة"]] as const)("answers a step that waits for a person (%s)", async (locale, button) => {
    const fetched = vi.fn<typeof fetch>(async () => json(run({ run: { ...run().run, status: "Succeeded" }, canConfirm: false, canStop: false })));
    vi.stubGlobal("fetch", fetched);
    renderWithIntl(<RunView initial={run()} csrfToken="t" display={{ ...display, locale }} />, { locale });
    fireEvent.click(screen.getByRole("button", { name: button }));
    await waitFor(() => expect(screen.queryByTestId("runbook-confirm")).not.toBeInTheDocument());
    expect(fetched.mock.calls.some(([url]) => String(url).endsWith("/runbook-runs/run1/confirm"))).toBe(true);
  });
});

describe("RunbookPanel", () => {
  it("fills the inputs in, starts the runbook and shows why it was refused", async () => {
    const choice: RunbookChoice = { id: "r1", number: "RBK-000001", name: { en: "Clear files", ar: null }, description: { en: "Frees space.", ar: null }, risk: "Low", changesSystems: true, steps: 2, inputs: [{ key: "path", label: { en: "Path", ar: null }, type: "Text", required: true }], values: { path: "/tmp" }, configurationItems: [], configurationItemId: null, needsItem: false };
    const fetched = vi.fn<typeof fetch>(async (url, init) => init?.method === "POST" ? json({ code: "blackout", title: "x" }, 409) : String(url).includes("choices") ? json([choice]) : String(url).includes("suggestions") ? json([]) : json({ items: [], page: 1, pageSize: 20, totalCount: 0 }));
    vi.stubGlobal("fetch", fetched);
    renderWithIntl(<RunbookPanel target={{ ticketId: "t1" }} csrfToken="t" display={display} />);
    fireEvent.change(await screen.findByTestId("runbook-choice"), { target: { value: "r1" } });
    expect(screen.getByLabelText(/Path/)).toHaveValue("/tmp");
    fireEvent.click(screen.getByTestId("runbook-start"));
    expect(await screen.findByRole("alert")).toHaveTextContent("blackout period");
    expect(screen.getByLabelText("Number of the approved emergency change")).toBeInTheDocument();
  });
});

describe("a draft's dry run", () => {
  it.each([["en", "Start a dry run", "Server", "Free space"], ["ar", "بدء تنفيذ تجريبي", "الخادم", "المساحة"]] as const)("asks for the runbook's values and sends them (%s)", async (locale, button, server, space) => {
    const fetched = vi.fn<(url: string, init?: RequestInit) => Promise<Response>>(async () => json(run()));
    vi.stubGlobal("fetch", fetched);
    const draft = runbook();
    draft.draft!.inputs = [
      { key: "host", type: "Text", required: true, label: { en: "Server", ar: "الخادم" }, default: "{{item.hostName}}" },
      { key: "minimumFree", type: "Number", required: true, label: { en: "Free space", ar: "المساحة" }, default: "20" },
    ];
    window.history.replaceState(null, "", "#tab-versions");
    renderWithIntl(<RunbookRecord initial={draft} parts={null} classes={[]} groups={[]} canManage canApprove={false} csrfToken="c" display={display} runs={null} runCount={0} history={null} />, { locale });
    const section = await screen.findByTestId("runbook-draft");
    // What comes from the item a run is for has no default here; a plain one is filled in.
    const host = within(section).getByRole("textbox", { name: new RegExp(`^${server}`) });
    expect(host).toHaveValue("");
    expect(host).toBeRequired();
    expect(within(section).getByRole("textbox", { name: new RegExp(`^${space}`) })).toHaveValue("20");
    fireEvent.change(host, { target: { value: "web-01" } });
    fireEvent.click(within(section).getByRole("button", { name: button }));
    await waitFor(() => expect(fetched).toHaveBeenCalled());
    const [url, init] = fetched.mock.calls[0]!;
    expect(url).toContain("/v1/runbooks/r1/dry-run");
    expect(JSON.parse(init!.body as string)).toEqual({ versionId: "v1", inputs: { host: "web-01", minimumFree: 20 } });
    window.history.replaceState(null, "", "#");
  });
});
