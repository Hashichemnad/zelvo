import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes, ReactNode } from "react";
import ar from "../../../../messages/ar.json";
import en from "../../../../messages/en.json";
import { canDecideAiActions, type McpAction } from "@/lib/mcp";
import type { VirtualAgentAction, VirtualAgentActionChoices } from "@/lib/virtual-agent";
import { AiApprovalsList } from "../../ai/AiApprovalsList";
import { VirtualAgentActionsPanel } from "./VirtualAgentActionsPanel";

vi.mock("@/i18n/navigation", () => ({
  usePathname: () => "/settings/ai/virtual-agent-actions",
  useRouter: () => ({ push: vi.fn() }),
  Link: ({ href, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement>) => <a href={`/en${href}`} {...rest} />,
}));

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

function wrap(children: ReactNode, locale: "en" | "ar" = "en") {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "en" ? en : ar}>
      <div dir={locale === "ar" ? "rtl" : "ltr"}>{children}</div>
    </NextIntlClientProvider>,
  );
}

const choices: VirtualAgentActionChoices = {
  agents: [{ clientId: "c1", name: "Service desk agent", tools: ["change_incident_state"] }],
  servers: [],
  connectors: [{ id: "k1", name: "Directory", active: true, operations: [{ key: "password-reset", name: { en: "Reset password", ar: "إعادة تعيين كلمة المرور" } }] }],
  scripts: [],
  roles: [{ key: "requester", name: { en: "Requester", ar: "مقدّم الطلب" } }],
  customerGroups: [],
};

const reset: VirtualAgentAction = {
  id: "va1", key: "password_reset", name: { en: "reset your password", ar: "إعادة تعيين كلمة المرور" }, description: { en: "Sends a reset link.", ar: null },
  kind: "Connector", tool: null, agentClientId: null, mcpServerId: null, connectorId: "k1", operation: "password-reset", scriptId: null, inputs: [],
  roleKeys: [], customerGroupIds: [], signedInOnly: true, sensitive: true, approval: "PersonConfirms", active: true, approverPermission: "virtualagent.approve",
  updatedAt: "2026-11-30T08:00:00Z",
};

afterEach(() => vi.unstubAllGlobals());

describe("Settings → AI → Virtual agent actions (task V2)", () => {
  it("lists actions and adds a connector action with a question, only for known people when sensitive", async () => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => (init?.method === "POST" ? json(reset, 201) : json([reset])));
    vi.stubGlobal("fetch", fetchMock);
    wrap(<VirtualAgentActionsPanel initial={[]} choices={choices} csrfToken="csrf" locale="en" />);
    expect(screen.getByText("No actions yet.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Add an action" }));
    const form = screen.getByTestId("va-action-form");
    fireEvent.change(within(form).getByLabelText("Key"), { target: { value: "password_reset" } });
    fireEvent.change(within(form).getByLabelText("Name in English"), { target: { value: "reset your password" } });
    fireEvent.change(within(form).getByLabelText("REST connector"), { target: { value: "k1" } });
    fireEvent.change(within(form).getByLabelText("Operation"), { target: { value: "password-reset" } });
    fireEvent.click(within(form).getByRole("button", { name: "Add a question" }));
    fireEvent.change(within(form).getByLabelText("Argument name"), { target: { value: "system" } });
    fireEvent.change(within(form).getByLabelText("Question in English"), { target: { value: "Which system?" } });
    fireEvent.click(within(form).getByLabelText(/Sensitive/));
    expect(within(form).getByLabelText(/Known people only/)).toBeChecked();
    fireEvent.click(within(form).getByLabelText(/a member of staff approves it/));
    fireEvent.click(within(form).getByRole("button", { name: "Save" }));
    await waitFor(() => expect(screen.getAllByTestId("va-action")).toHaveLength(1));
    const post = fetchMock.mock.calls.find(([, init]) => init?.method === "POST")!;
    expect(post[0]).toBe("/bff/api/v1/ai/virtual-agent/actions");
    const body = JSON.parse(String(post[1]!.body));
    expect(body).toMatchObject({
      key: "password_reset", kind: "Connector", connectorId: "k1", operation: "password-reset", sensitive: true, signedInOnly: true, approval: "StaffApproves",
      inputs: [{ key: "system", label: { en: "Which system?", ar: null }, required: true }],
    });
    // Only the connector's keys go with a connector action.
    expect(body).not.toHaveProperty("scriptId");
  });

  it("shows actions in Arabic", () => {
    wrap(<VirtualAgentActionsPanel initial={[reset]} choices={choices} csrfToken="csrf" locale="ar" />, "ar");
    const row = screen.getByTestId("va-action");
    expect(within(row).getByText("إعادة تعيين كلمة المرور")).toBeInTheDocument();
    expect(within(row).getByText("عملية موصل REST")).toBeInTheDocument();
    expect(within(row).getByText("يؤكد المتعامل الملخص أولًا")).toBeInTheDocument();
  });
});

describe("AI approvals with the virtual agent's actions", () => {
  const action: McpAction = {
    id: "m1", agent: { id: "00000000-0000-0000-0000-000000000000", name: null }, tool: "va_unlock_account", summary: "unlock your account for Layla (Which system? SAP)",
    arguments: { system: "SAP" }, status: "Pending", approvalRequired: true, requestedAt: "2026-11-30T08:00:00Z", expiresAt: "2026-12-01T08:00:00Z",
    decidedBy: null, decidedAt: null, note: null, ticket: null, completedAt: null, errorCode: null, error: null,
    virtualAgent: true, onBehalfOf: { id: "u1", name: "Layla Ahmed" },
  };

  it("names the virtual agent and the person it acts for, and team leads see the page", () => {
    wrap(<AiApprovalsList initial={{ items: [action], page: 1, pageSize: 50, totalCount: 1 }} csrfToken="x" display={{ locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" }} />);
    const item = screen.getByTestId("ai-approval");
    expect(within(item).getByText("Virtual agent")).toBeInTheDocument();
    expect(within(item).getByText("Layla Ahmed")).toBeInTheDocument();
    expect(within(item).getByText("unlock_account")).toBeInTheDocument();
    expect(canDecideAiActions(["virtualagent.approve"])).toBe(true);
  });
});
