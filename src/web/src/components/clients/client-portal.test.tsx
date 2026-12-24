import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import type { Client } from "@/lib/clients";
import { dashboardsFor } from "@/lib/reports";
import { sectionsFor } from "@/lib/settings-sections";
import { ConfirmProvider } from "@/components/ui/useConfirm";
import { ClientAdministratorForm, ClientLeavingCard, ClientPortalCard } from "./ClientPortal";
import { ClientsProvider } from "./ClientsProvider";
import { ClientSettingsPicker } from "./ClientSettingsPicker";

const router = { push: vi.fn(), refresh: vi.fn() };
let search = new URLSearchParams();
vi.mock("next/navigation", () => ({ useSearchParams: () => search }));
vi.mock("@/i18n/navigation", () => ({
  useRouter: () => router,
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

const alpha = { id: "0190aaaa-0000-7000-8000-000000000001", key: "alpha", name: { en: "Alpha Trading", ar: "ألفا للتجارة", missing: [] }, active: true } as unknown as Client;
const calls: { url: string; body: unknown }[] = [];
let answer: () => Response;

beforeEach(() => {
  calls.length = 0;
  search = new URLSearchParams();
  vi.stubGlobal("fetch", vi.fn(async (url: string, init?: RequestInit) => {
    calls.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined });
    return answer();
  }));
});
afterEach(() => {
  vi.unstubAllGlobals();
  router.push.mockReset();
  router.refresh.mockReset();
});
const json = (body: unknown, status = 200) => () => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const show = (ui: React.ReactNode, locale: "en" | "ar" = "en", clients = [alpha]) =>
  render(
    <NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">
      <ConfirmProvider><ClientsProvider clients={clients} choice={null} permissions={[]} csrfToken="csrf">{ui}</ClientsProvider></ConfirmProvider>
    </NextIntlClientProvider>,
  );

describe("a client's own settings (task T2)", () => {
  it("are chosen by address, and nothing shows without clients", () => {
    search = new URLSearchParams({ client: alpha.id });
    const { unmount } = show(<ClientSettingsPicker />, "ar");
    expect(screen.getByRole("combobox")).toHaveValue(alpha.id);
    expect(screen.getByRole("option", { name: "ألفا للتجارة" })).toBeInTheDocument();
    unmount();
    show(<ClientSettingsPicker />, "en", []);
    expect(screen.queryByTestId("client-settings-picker")).toBeNull();
  });

  it("offers a web address, only the settings the person may change, and a department template after asking", async () => {
    answer = json({ id: "d", host: "help.alpha.example" }, 201);
    show(<ClientPortalCard client={alpha} domains={[]} templates={[{ key: "it-service-desk", name: { en: "IT service desk", ar: "مكتب خدمات تقنية المعلومات", missing: [] } }]} permissions={["branding.manage"]} csrfToken="csrf" />);
    expect(screen.getByRole("link", { name: "Name, logo and colours" })).toHaveAttribute("href", `/settings/branding?client=${alpha.id}`);
    expect(screen.queryByRole("link", { name: "Privacy notice" })).toBeNull();
    fireEvent.change(screen.getByLabelText("New web address"), { target: { value: " help.alpha.example " } });
    fireEvent.click(screen.getByRole("button", { name: "Add" }));
    await waitFor(() => expect(calls[0]).toEqual({ url: `/bff/api/v1/settings/branding/domains?client=${alpha.id}`, body: { host: "help.alpha.example" } }));

    answer = json({});
    fireEvent.click(screen.getByRole("button", { name: "Apply" }));
    fireEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Apply" }));
    await waitFor(() => expect(calls[1]).toEqual({
      url: `/bff/api/v1/setup/templates/it-service-desk/apply?client=${alpha.id}`,
      body: { departmentName: { en: "Alpha Trading, IT service desk", ar: "ألفا للتجارة، مكتب خدمات تقنية المعلومات" } },
    }));
  });
});

describe("a client's administrator (task T2)", () => {
  it("gets a one-time link on the client's own address, with the token in the fragment only", async () => {
    const token = crypto.randomUUID();
    answer = json({ userId: "u", email: "boss@alpha.example", token, host: "help.alpha.example", expiresAt: "2026-12-26T00:00:00Z" }, 201);
    show(<ClientAdministratorForm client={alpha} csrfToken="csrf" />);
    fireEvent.change(screen.getByLabelText("Email address"), { target: { value: "boss@alpha.example" } });
    fireEvent.click(screen.getByRole("button", { name: "Add administrator" }));
    expect(await screen.findByLabelText("Setup link")).toHaveValue(`https://help.alpha.example/en/account-setup#${token}`);
    expect(calls[0]).toEqual({ url: `/bff/api/v1/clients/${alpha.id}/administrators`, body: { email: "boss@alpha.example", displayName: null } });
  });

  it("sees no dashboards about staff and no settings of the organisation", () => {
    expect(dashboardsFor({ mode: "Client" }).map((d) => d.kind)).not.toEqual(expect.arrayContaining(["Agents"]));
    // Task T3: client service reports only with billing.read.
    expect(dashboardsFor({ mode: "Client" }).map((d) => d.kind)).not.toContain("Billing");
    expect(dashboardsFor({ mode: "Client", canReadBilling: true }).map((d) => d.kind)).toContain("Billing");
    expect(dashboardsFor({ mode: "All" }).map((d) => d.kind)).toEqual(expect.arrayContaining(["Agents", "Improvement"]));
    const permissions = ["users.read", "users.manage", "statuspage.manage", "reports.all"];
    expect(sectionsFor(permissions, alpha.id).map((s) => s.key)).not.toContain("statusPage");
    expect(sectionsFor(permissions, alpha.id).map((s) => s.key)).toContain("users");
    expect(sectionsFor(permissions).map((s) => s.key)).toContain("statusPage");
  });
});

describe("a client that leaves (task T2)", () => {
  it("is erased only when no longer served and its key is typed", async () => {
    const { unmount } = show(<ClientLeavingCard client={alpha} csrfToken="csrf" />);
    expect(screen.getByRole("button", { name: "Erase the client" })).toBeDisabled();
    unmount();
    answer = json({ rows: 10, people: 1, files: 0 });
    show(<ClientLeavingCard client={{ ...alpha, active: false } as Client} csrfToken="csrf" />);
    fireEvent.click(screen.getByRole("button", { name: "Erase the client" }));
    const now = await screen.findByRole("button", { name: "Erase for good" });
    expect(now).toBeDisabled();
    fireEvent.change(screen.getByLabelText("Type alpha to confirm"), { target: { value: "alpha" } });
    fireEvent.click(now);
    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/clients"));
    expect(calls[0]).toEqual({ url: `/bff/api/v1/clients/${alpha.id}/erase`, body: { key: "alpha" } });
  });
});
