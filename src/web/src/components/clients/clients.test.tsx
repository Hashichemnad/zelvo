import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import type { ClientAssignment, ClientDetail, ClientKind, ServedClient } from "@/lib/clients";
import { ClientChip } from "./ClientChip";
import { ClientFilter } from "./ClientFilter";
import { ClientAccessForm, ClientModeForm, NewClientForm } from "./ClientForms";
import { ClientsProvider } from "./ClientsProvider";
import { ClientSwitcher } from "./ClientSwitcher";

const push = vi.fn();
const refresh = vi.fn();
const router = { push, refresh };
let search = new URLSearchParams();
vi.mock("next/navigation", () => ({ useSearchParams: () => search }));
vi.mock("@/i18n/navigation", () => ({
  useRouter: () => router,
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

const alpha: ServedClient = { id: "0190aaaa-0000-7000-8000-000000000001", key: "alpha", name: { en: "Alpha Trading", ar: "ألفا للتجارة", missing: [] } };
const beta: ServedClient = { id: "0190aaaa-0000-7000-8000-000000000002", key: "beta", name: { en: "Beta Clinic", ar: null, missing: ["ar"] } };
const calls: { url: string; method: string; body: unknown }[] = [];
let answers: (url: string, method: string) => { status: number; body: unknown };

beforeEach(() => {
  calls.length = 0;
  search = new URLSearchParams();
  document.cookie = "zelvo-client=; path=/; max-age=0";
  vi.stubGlobal("fetch", vi.fn(async (url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined });
    const { status, body } = answers(url, method);
    return new Response(status === 204 ? null : JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
  }));
});
afterEach(() => {
  vi.unstubAllGlobals();
  push.mockReset();
  refresh.mockReset();
});

function show(ui: React.ReactNode, { locale = "en", clients = [alpha, beta], choice = null, permissions = [] }: { locale?: "en" | "ar"; clients?: ServedClient[]; choice?: string | null; permissions?: string[] } = {}) {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">
      <ClientsProvider clients={clients} choice={choice} permissions={permissions} csrfToken="csrf">{ui}</ClientsProvider>
    </NextIntlClientProvider>,
  );
}
const row = (id: string, change: Partial<ClientAssignment> = {}): ClientAssignment => ({ id, clientId: null, offeredTo: null, access: null, clientIds: null, ...change });

describe("client switcher (task T1)", () => {
  it("keeps the choice for the browser session and reloads the page's records", () => {
    show(<ClientSwitcher />);
    const select = screen.getByRole("combobox", { name: "Client shown" });
    expect(within(select).getAllByRole("option").map((o) => o.textContent)).toEqual(["All clients", "Our own records", "Alpha Trading", "Beta Clinic"]);
    fireEvent.change(select, { target: { value: alpha.id } });
    expect(document.cookie).toContain(`zelvo-client=${alpha.id}`);
    expect(refresh).toHaveBeenCalled();
  });

  it("is not there without clients, and names clients in Arabic, else in the other language", () => {
    const { unmount } = show(<><ClientSwitcher /><ClientFilter /></>, { clients: [] });
    expect(screen.queryByRole("combobox")).toBeNull();
    unmount();
    show(<ClientSwitcher />, { locale: "ar" });
    expect(screen.getByRole("option", { name: "ألفا للتجارة" })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: "Beta Clinic" })).toBeInTheDocument();
  });

  it("forgets a client the person no longer serves instead of showing empty lists", () => {
    document.cookie = "zelvo-client=0190aaaa-0000-7000-8000-000000000009; path=/";
    show(<ClientSwitcher />, { choice: "0190aaaa-0000-7000-8000-000000000009" });
    expect(document.cookie).not.toContain("zelvo-client=0190");
    expect(refresh).toHaveBeenCalled();
  });

  it("a list's filter starts from the switcher and wins over it", () => {
    const { unmount } = show(<ClientFilter />, { choice: alpha.id });
    expect(screen.getByRole("combobox", { name: "Client" })).toHaveValue(alpha.id);
    unmount();
    search = new URLSearchParams("client=all");
    show(<ClientFilter />, { choice: alpha.id });
    expect(screen.getByRole("combobox", { name: "Client" })).toHaveValue("all");
  });
});

describe("whose a record is", () => {
  it("asks once for all the page's records and shows each client's name", async () => {
    answers = () => ({ status: 200, body: [row("t1", { clientId: alpha.id }), row("t2")] });
    show(<><ClientChip kind="ticket" id="t1" /><ClientChip kind="ticket" id="t2" /><ClientChip kind="ticket" id="t3" /></>);
    await waitFor(() => expect(screen.getAllByTestId("client-chip")).toHaveLength(2));
    expect(screen.getAllByTestId("client-chip").map((c) => c.textContent)).toEqual(["Client: Alpha Trading", "Client: Our own"]);
    expect(calls.map((c) => c.url)).toEqual(["/bff/api/v1/client-assignments/ticket?ids=t1,t2,t3"]);
    // Records never change client, so there is nothing to press.
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("asks nothing in an organisation without clients", async () => {
    show(<ClientChip kind="ticket" id="t1" />, { clients: [] });
    await new Promise((resolve) => setTimeout(resolve, 40));
    expect(calls).toHaveLength(0);
  });

  it("gives a mailbox to a client for people who manage that kind", async () => {
    answers = (_, method) => ({ status: 200, body: method === "GET" ? [row("m1")] : row("m1", { clientId: beta.id }) });
    show(<ClientChip kind="mailbox" id="m1" />, { permissions: ["channels.manage"] });
    fireEvent.click(await screen.findByRole("button", { name: /Our own/ }));
    fireEvent.change(screen.getByRole("combobox", { name: "Client" }), { target: { value: beta.id } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(calls.at(-1)).toMatchObject({ url: "/bff/api/v1/client-assignments/mailbox/m1", method: "PUT", body: { clientId: beta.id } });
    expect(screen.getByRole("button", { name: /Beta Clinic/ })).toBeInTheDocument();
  });

  it.each<[ClientKind, string, string, object]>([
    ["service", "Offered to clients", "all", { clientId: null, offeredTo: [] }],
    ["integration", "Records it works with", "All", { access: "All", clientIds: [] }],
  ])("a %s is offered or limited", async (kind, label, value, body) => {
    answers = (_, method) => ({ status: 200, body: method === "GET" ? [row("x", kind === "integration" ? { access: "Own", clientIds: [] } : {})] : row("x") });
    show(<ClientChip kind={kind} id="x" />, { permissions: ["catalog.manage", "integrations.manage"] });
    fireEvent.click(await screen.findByRole("button", { name: /Our own/ }));
    fireEvent.change(screen.getByRole("combobox", { name: label }), { target: { value } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => expect(calls.at(-1)?.method).toBe("PUT"));
    expect(calls.at(-1)?.body).toEqual(body);
  });

  it("says why staff cannot belong to a client", async () => {
    answers = (_, method) => (method === "GET" ? { status: 200, body: [row("u1")] } : { status: 409, body: { code: "person-is-staff" } });
    show(<ClientChip kind="user" id="u1" />, { permissions: ["users.manage"] });
    fireEvent.click(await screen.findByRole("button", { name: /Our own/ }));
    fireEvent.change(screen.getByRole("combobox", { name: "Client" }), { target: { value: alpha.id } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(await screen.findByText(/has a staff role/)).toBeInTheDocument();
  });
});

describe("client settings", () => {
  it("client mode stays on while there are clients", () => {
    show(<ClientModeForm initial={{ enabled: true, clients: 2, activeClients: 1, maxClients: 10 }} csrfToken="csrf" />);
    expect(screen.getByRole("checkbox", { name: /We serve clients/ })).toBeDisabled();
    expect(screen.getByTestId("client-limit")).toHaveTextContent("1 active clients of the 10");
  });

  it("adds a client and says when the license allows no more", async () => {
    answers = () => ({ status: 409, body: { code: "client-limit" } });
    show(<NewClientForm csrfToken="csrf" />);
    fireEvent.change(screen.getByRole("textbox", { name: "Name in English" }), { target: { value: "Gamma" } });
    fireEvent.change(screen.getByRole("textbox", { name: "Email domains" }), { target: { value: "gamma.example, gamma.test" } });
    fireEvent.change(screen.getByRole("textbox", { name: "Key" }), { target: { value: "gamma" } });
    fireEvent.click(screen.getByRole("button", { name: "Add client" }));
    expect(await screen.findByText("Your license allows no more active clients.")).toBeInTheDocument();
    expect(calls[0]?.body).toEqual({ key: "gamma", name: { en: "Gamma", ar: null }, emailDomains: ["gamma.example", "gamma.test"] });
  });

  it("saves the groups and people who serve a client", async () => {
    const detail: ClientDetail = { client: { ...alpha, active: true, emailDomains: [], createdAt: "2026-12-01T08:00:00Z" }, people: 1, openTickets: 0, users: [{ id: "u1", displayName: "Sara" }], groups: [] };
    answers = (url) => ({ status: 200, body: url.includes("/v1/users") ? { items: [{ id: "u2", displayName: "Omar" }], page: 1, pageSize: 20, totalCount: 1 } : detail });
    show(<ClientAccessForm detail={detail} csrfToken="csrf" groups={[{ id: "g1", name: { en: "Service desk", ar: null }, description: null, active: true, memberCount: 1, leadCount: 1 }]} />);
    fireEvent.click(screen.getByRole("checkbox", { name: "Service desk" }));
    fireEvent.click(screen.getByRole("button", { name: "Remove Sara" }));
    fireEvent.change(screen.getByRole("searchbox", { name: "Find staff" }), { target: { value: "omar" } });
    fireEvent.click(screen.getByRole("button", { name: "Find" }));
    fireEvent.click(await screen.findByRole("button", { name: "Add Omar" }));
    fireEvent.click(screen.getByRole("button", { name: "Save access" }));
    await waitFor(() => expect(calls.at(-1)).toMatchObject({ url: `/bff/api/v1/clients/${alpha.id}/access`, body: { userIds: ["u2"], groupIds: ["g1"] } }));
  });
});
