import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { fieldsProblem, parseHosts, parseInput, type Script, type ScriptOptions, type ScriptRun } from "@/lib/scripts";
import { ScriptEditor } from "./ScriptEditor";
import { ScriptsPanel } from "./ScriptsPanel";

const push = vi.fn();
vi.mock("@/i18n/navigation", () => ({
  useRouter: () => ({ push, refresh: vi.fn() }),
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

afterEach(() => {
  vi.unstubAllGlobals();
  push.mockReset();
});

function withIntl(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">
      {node}
    </NextIntlClientProvider>,
  );
}

const ok = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });
const display = { locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" } as const;

const options: ScriptOptions = {
  roles: [
    { id: "r-agent", key: "agent", name: { en: "Agent", ar: "موظف الدعم", missing: [] }, permissions: ["incidents.read", "incidents.edit"] },
    { id: "r-admin", key: "tenant-admin", name: { en: "Tenant administrator", ar: "مسؤول الجهة", missing: [] }, permissions: ["incidents.read"] },
  ],
  scopes: ["incidents.read", "incidents.edit", "knowledge.read"],
  maxTimeoutSeconds: 30,
  maxHosts: 20,
  maxSecrets: 20,
};

function script(change: Partial<Script> = {}): Script {
  const draft = {
    id: "v2", number: 2, state: "Draft" as const, source: "Manual" as const, code: "function run() { return {}; }", inputs: [], outputs: [], hosts: [],
    roleId: "r-agent", roleKey: "agent", roleName: { en: "Agent", ar: "موظف الدعم", missing: [] }, scopes: ["incidents.read"], timeoutSeconds: 5,
    createdBy: "Sara", createdAt: "2026-11-29T08:00:00Z", updatedBy: "Sara", updatedAt: "2026-11-29T08:00:00Z", approvedBy: null, approvedAt: null, problems: [], canApprove: false,
  };
  return {
    id: "s1", key: "lookup", name: { en: "Lookup", ar: "بحث", missing: [] }, description: { en: null, ar: null, missing: ["en", "ar"] }, active: true, apiClientId: "c1",
    schedule: { kind: "None", every: null, time: null, day: null, input: {}, nextRunAt: null }, lastRunAt: null, appId: null,
    current: null, draft, versions: [], secrets: [{ name: "API_TOKEN", updatedAt: "2026-11-29T08:00:00Z" }], etag: "\"5\"", ...change,
  } as Script;
}

describe("script helpers", () => {
  it("accepts exact host names and JSON objects only", () => {
    expect(parseHosts("directory.example.ae\nAPI.example.ae:8443, directory.example.ae")).toEqual(["directory.example.ae", "api.example.ae:8443"]);
    expect(parseHosts("*.example.ae")).toBeNull();
    expect(parseHosts("10.0.0.1")).toBeNull();
    expect(parseHosts("https://example.ae/path")).toBeNull();
    expect(parseInput("")).toEqual({});
    expect(parseInput('{"a":1}')).toEqual({ a: 1 });
    expect(parseInput("[1]")).toBeNull();
    expect(parseInput("not json")).toBeNull();
    expect(fieldsProblem([{ key: "a", label: { en: null, ar: null }, type: "Text", required: false }, { key: "a", label: { en: null, ar: null }, type: "Text", required: false }])).toBe("duplicate");
    expect(fieldsProblem([{ key: "1a", label: { en: null, ar: null }, type: "Text", required: false }])).toBe("key");
  });
});

describe("Settings → Scripts", () => {
  it("creates a script with the starter code and opens it", async () => {
    const fetchMock = vi.fn().mockResolvedValue(ok({ id: "new-id" }, 201));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ScriptsPanel scripts={[]} options={options} settings={{ selfApproval: false, runsPerMinute: 60 }} canApprove csrfToken="csrf" display={display} />);
    expect(screen.getByText("No scripts yet.")).toBeInTheDocument();
    // The tenant administrator role is never offered.
    expect(screen.queryByRole("option", { name: "Tenant administrator" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Create script" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Give a key");
    fireEvent.change(screen.getByLabelText("Key"), { target: { value: "lookup" } });
    fireEvent.change(screen.getByLabelText("In English"), { target: { value: "Lookup" } });
    fireEvent.click(screen.getByRole("button", { name: "Create script" }));
    await waitFor(() => expect(push).toHaveBeenCalledWith("/settings/scripts/new-id"));
    const body = JSON.parse(fetchMock.mock.calls[0]![1].body as string);
    expect(body.key).toBe("lookup");
    expect(body.draft.roleId).toBe("r-agent");
    expect(body.draft.code).toContain("function run(input)");
  });

  it("explains the four-eyes rule to the author and runs a test that shows the output and log", async () => {
    const run: ScriptRun = {
      id: "run1", scriptId: "s1", versionId: "v2", versionNumber: 2, trigger: "Test", dryRun: true, status: "Succeeded", code: null, error: null,
      input: {}, output: { costCentre: "CC-1" }, log: [{ level: "info", message: "looked up", atMs: 3 }], durationMs: 12, memoryBytes: 1000, hostCalls: 1, ticketId: null,
      createdAt: "2026-11-29T08:01:00Z", startedAt: "2026-11-29T08:01:00Z", finishedAt: "2026-11-29T08:01:00Z",
    };
    const fetchMock = vi.fn().mockResolvedValue(ok(run));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ScriptEditor initial={script()} options={options} canApprove csrfToken="csrf" display={display} />);
    expect(screen.getByText("Someone other than the author and last editor of this version approves it.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Approve this version" })).toBeNull();
    // Only the role's own permissions are offered as scopes.
    expect(screen.getByRole("checkbox", { name: "incidents.read" })).toBeChecked();
    expect(screen.queryByRole("checkbox", { name: "knowledge.read" })).toBeNull();
    // Secret values are never shown.
    expect(screen.getByText("API_TOKEN")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Run test" }));
    expect(await screen.findByText(/CC-1/)).toBeInTheDocument();
    expect(screen.getByText(/looked up/)).toBeInTheDocument();
    expect(screen.getByText(/Test run: changes were refused/)).toBeInTheDocument();
    expect(fetchMock.mock.calls[0]![0]).toBe("/bff/api/v1/scripts/s1/test");
  });

  it("refuses wildcard hosts before saving a draft", async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ScriptEditor initial={script()} options={options} canApprove csrfToken="csrf" display={display} />);
    fireEvent.change(screen.getByLabelText("Approved hosts"), { target: { value: "*.example.ae" } });
    fireEvent.click(screen.getByRole("button", { name: "Save draft" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("exact host names");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("offers approval to someone else, in Arabic too", () => {
    withIntl(<ScriptEditor initial={script({ draft: { ...script().draft!, canApprove: true } })} options={options} canApprove csrfToken="csrf" display={{ ...display, locale: "ar" }} />, "ar");
    expect(screen.getByRole("button", { name: "اعتماد هذا الإصدار" })).toBeEnabled();
    expect(screen.getByLabelText("الشيفرة")).toHaveAttribute("dir", "ltr");
  });
});
