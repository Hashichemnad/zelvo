import { useState, type ReactElement } from "react";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { AiApprovalsList } from "@/components/ai/AiApprovalsList";
import { AutomationSwitch } from "@/components/settings/AutomationSwitch";
import { ConfirmProvider } from "@/components/ui/useConfirm";
import type { McpAction } from "@/lib/mcp";
import { automaticDefault, isOver, runStatuses, runTones, type RunbookAutomatic, type RunbookChoice, type RunbookSuggestion } from "@/lib/runbooks";
import { AutomaticEditor } from "./AutomaticEditor";
import { RunbookPanel } from "./RunbookPanel";

vi.mock("@/i18n/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), refresh: vi.fn() }),
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));
vi.mock("@/lib/live", () => ({ useLive: () => "off" }));

const wrap = (ui: ReactElement, locale: "en" | "ar" = "en") =>
  render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai"><ConfirmProvider>{ui}</ConfirmProvider></NextIntlClientProvider>);
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });
const display = { locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" } as const;
afterEach(() => vi.unstubAllGlobals());

const summary = {
  id: "run1", number: "RBK-000002/7", runbook: { id: "r2", name: { en: "Restart the web service", ar: "إعادة تشغيل خدمة الويب" } }, version: 1, risk: "High", trigger: "Manual", dryRun: false, status: "WaitingApproval",
  ticket: null, alertGroup: null, configurationItem: null, change: null, requestedBy: { id: "u", displayName: "Aisha" }, code: null, error: null, createdAt: "2026-12-01T08:00:00Z", startedAt: null, finishedAt: null,
};
const run = { run: summary, input: { host: "web-01" }, inputs: [{ key: "host", label: { en: "Server", ar: "الخادم" }, type: "Text", required: true }], steps: [], stopRequestedBy: null, canStop: false, canConfirm: false };

describe("run statuses and triggers", () => {
  it("each have a tone and words in both languages", () => {
    for (const status of runStatuses) {
      expect(runTones[status]).toBeTruthy();
      expect(en.runbooks.runStatus[status]).toBeTruthy();
      expect(ar.runbooks.runStatus[status]).toBeTruthy();
    }
    expect(runStatuses.filter(isOver)).toEqual(["Succeeded", "Failed", "RolledBack", "Stopped", "Rejected", "Expired"]);
    expect(Object.keys(ar.runbooks.triggers)).toEqual(Object.keys(en.runbooks.triggers));
  });
});

describe("AutomaticEditor", () => {
  it("builds triggers for alerts and incidents and sets the limits", () => {
    let last: RunbookAutomatic = automaticDefault;
    function Harness() {
      const [value, setValue] = useState(automaticDefault);
      last = value;
      return <AutomaticEditor value={value} onChange={setValue} choices={{ sources: [], services: [], classes: [{ id: "c1", path: { en: "Server", ar: "خادم" } }], categories: [{ id: "k1", name: { en: "Web", ar: "الويب" } }] }} />;
    }
    wrap(<Harness />);
    fireEvent.click(screen.getByRole("button", { name: "Add a trigger for alerts" }));
    fireEvent.click(screen.getByRole("button", { name: "Add a trigger for incidents" }));
    const incident = screen.getByRole("group", { name: "Trigger 2: a new incident" });
    fireEvent.change(within(incident).getByLabelText("Priority"), { target: { value: "2" } });
    fireEvent.click(screen.getByLabelText(/Start by itself when a trigger matches/));
    fireEvent.change(screen.getByLabelText(/Most runs on one item in an hour/), { target: { value: "5" } });
    expect(last).toMatchObject({
      startItself: true, perItemPerHour: 5,
      triggers: [{ kind: "Alert", conditions: [{ field: "severity", op: "gte", value: "High" }] }, { kind: "Incident", conditions: [{ field: "priority", op: "lte", value: 2 }] }],
    });
    fireEvent.click(screen.getByRole("button", { name: "Remove trigger 1" }));
    expect(last.triggers).toHaveLength(1);
  });
});

describe("RunbookPanel with approvals and suggestions", () => {
  const choice: RunbookChoice = {
    id: "r2", number: "RBK-000002", name: { en: "Restart the web service", ar: null }, description: { en: "Restarts it.", ar: null }, risk: "High", changesSystems: true, steps: 3, inputs: [], values: {}, configurationItems: [],
    configurationItemId: null, needsItem: false,
  };
  const suggestion: RunbookSuggestion = {
    id: "s1", runbook: { id: "r1", name: { en: "Clear temporary files", ar: null } }, runbookNumber: "RBK-000001", risk: "Low", changesSystems: false, inputs: [{ key: "host", label: { en: "Server", ar: null }, type: "Text", required: true }],
    values: { host: "web-01" }, reason: "The disk is full.", confidence: 88, createdAt: "2026-12-01T08:00:00Z",
  };

  function stub() {
    const mock = vi.fn(async (url: string, init?: RequestInit) => {
      if (init?.method === "POST") return url.endsWith("/dismiss") ? new Response(null, { status: 204 }) : json(run, 202);
      if (url.includes("runbook-choices")) return json([choice]);
      if (url.includes("runbook-suggestions")) return json([suggestion]);
      return json({ items: [], page: 1, pageSize: 20, totalCount: 0 });
    });
    vi.stubGlobal("fetch", mock);
    return mock;
  }

  it("asks for approval of a high-risk runbook instead of starting it", async () => {
    const mock = stub();
    wrap(<RunbookPanel target={{ ticketId: "t1" }} csrfToken="c" display={display} />);
    fireEvent.change(await screen.findByTestId("runbook-choice"), { target: { value: "r2" } });
    fireEvent.click(screen.getByRole("button", { name: "Ask for approval" }));
    expect((await screen.findAllByText("Waiting for approval")).length).toBeGreaterThan(0);
    const post = mock.mock.calls.find(([, init]) => init?.method === "POST")!;
    expect(JSON.parse(String(post[1]!.body))).toMatchObject({ ticketId: "t1", askApproval: true });
  });

  it("shows the AI's suggestion with its values, and runs or dismisses it", async () => {
    const mock = stub();
    wrap(<RunbookPanel target={{ ticketId: "t1" }} csrfToken="c" display={display} />);
    const shown = await screen.findByTestId("runbook-suggestion");
    expect(shown).toHaveTextContent("The disk is full.");
    expect(shown).toHaveTextContent("web-01");
    fireEvent.click(within(shown).getByRole("button", { name: "Dismiss" }));
    await waitFor(() => expect(screen.queryByTestId("runbook-suggestion")).toBeNull());
    expect(mock.mock.calls.some(([url]) => url.endsWith("/v1/runbook-suggestions/s1/dismiss"))).toBe(true);
  });
});

describe("approvals of runs", () => {
  const action: McpAction = {
    id: "a1", agent: { id: "00000000-0000-0000-0000-000000000000", name: null } as unknown as McpAction["agent"], tool: "run_runbook", summary: "RBK-000002/7 Restart the web service — web-01", arguments: {}, status: "Pending", approvalRequired: true,
    requestedAt: "2026-12-01T08:00:00Z", expiresAt: "2026-12-02T08:00:00Z", decidedBy: null, decidedAt: null, note: null, ticket: null, completedAt: null, errorCode: null, error: null, onBehalfOf: { id: "u", name: "Aisha" }, runbookRunId: "run1", permission: "changes.manage",
  };

  it("shows what the run would do and says why it cannot start now", async () => {
    vi.stubGlobal("fetch", vi.fn(async (url: string) => url.endsWith("/runbook") ? json({
      run, preview: null, description: { en: "Restarts it.", ar: null }, alerts: [{ id: 1, summary: "Site down", severity: "Critical", state: "Firing", host: "web-01", firstSeenAt: "" }],
      impact: { impact: { items: [{ node: { id: "i1", number: "CI-000001", name: "E-services" } }] }, assetUsers: 0, peopleCount: 12 }, otherApprovals: [{ permission: "runbooks.run", status: "Pending", decidedBy: null }],
    }) : url.endsWith("/approve") ? json({ code: "automation-paused" }, 409) : json({ items: [action], page: 1, pageSize: 50, totalCount: 1 })));
    wrap(<AiApprovalsList initial={{ items: [action], page: 1, pageSize: 50, totalCount: 1 }} csrfToken="c" display={display} />);
    expect(screen.getByText("You decide as change manager")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Show what it would do" }));
    const details = await screen.findByTestId("runbook-approval");
    for (const text of ["web-01", "Site down", "E-services", "1 item, 12 people affected", "Someone from the team must also approve."]) expect(details).toHaveTextContent(text);
    fireEvent.click(screen.getByRole("button", { name: /^Approve/ }));
    await waitFor(() => expect(screen.getByRole("alert")).toHaveTextContent("Automatic runs are paused for the whole organisation."));
  });
});

describe("AutomationSwitch", () => {
  it("asks before pausing everything, in Arabic too", async () => {
    const mock = vi.fn(async () => json({ selfApproval: false, pauseAll: true, runsPerHour: 100, aiMayStartLowRisk: false }));
    vi.stubGlobal("fetch", mock);
    wrap(<AutomationSwitch initial={false} csrfToken="c" />, "ar");
    fireEvent.click(screen.getByRole("button", { name: "إيقاف جميع عمليات التنفيذ التلقائي مؤقتاً" }));
    expect(mock).not.toHaveBeenCalled();
    const dialog = await screen.findByRole("alertdialog").catch(() => screen.getByRole("dialog"));
    fireEvent.click(within(dialog).getByRole("button", { name: "إيقاف جميع عمليات التنفيذ التلقائي مؤقتاً" }));
    await waitFor(() => expect(screen.getByText("جميع عمليات التنفيذ التلقائي متوقفة مؤقتاً")).toBeInTheDocument());
  });
});
