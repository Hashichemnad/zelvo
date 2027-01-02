import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { ReactNode } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import {
  clickRefusal, isMaskedElement, isPrivatePath, maskInput, portalPath, splitBatches, typeInto, typeRefusal, type CobrowseSession,
} from "@/lib/cobrowse";
import { CobrowseHost } from "./CobrowseHost";
import { GetHelpCode } from "./GetHelpCode";
import { JoinWithCode } from "./JoinWithCode";

const push = vi.fn();
vi.mock("@/i18n/navigation", () => ({
  usePathname: () => "/my-tickets",
  useRouter: () => ({ push, refresh: vi.fn(), replace: vi.fn() }),
  Link: ({ children, href }: { children: ReactNode; href: string }) => <a href={href}>{children}</a>,
}));
const live = vi.hoisted(() => ({ status: "offline" as "connecting" | "live" | "offline" }));
vi.mock("@/lib/live", () => ({ useLive: () => live.status }));
vi.mock("rrweb", () => ({ record: Object.assign(() => () => {}, { mirror: { getNode: () => null }, takeFullSnapshot: () => {} }) }));

function wrap(node: ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en}>{node}</NextIntlClientProvider>);
}

function session(overrides: Partial<CobrowseSession> = {}): CobrowseSession {
  return {
    id: "s1", state: "Requested", control: "None", requesterId: "r1", requesterName: "Requester", agentId: "a1", agentName: "Aisha Agent",
    ticketId: null, ticketNumber: null, ticketType: null, chatSessionId: null, createdAt: "2026-12-14T08:00:00Z", acceptedAt: null,
    endedAt: null, endReason: null, expiresAt: null, agentNote: null, ...overrides,
  };
}

function json(body: unknown, status = 200) {
  return Promise.resolve(new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } }));
}

afterEach(() => {
  live.status = "offline";
  window.sessionStorage.clear();
  vi.unstubAllGlobals();
  push.mockReset();
  document.body.innerHTML = "";
});

describe("co-browse rules in the requester's browser (task S2)", () => {
  it("keeps sign-in, account, privacy and payment pages private in both languages", () => {
    expect(portalPath("/ar/payments/1")).toBe("/payments/1");
    expect(portalPath("/en")).toBe("/");
    for (const path of ["/en/account", "/ar/account/security", "/en/privacy", "/en/payments/x", "/auth/login", "/en/account-setup", "/ar/assistant/verify"]) {
      expect(isPrivatePath(path)).toBe(true);
    }
    for (const path of ["/en/my-tickets", "/ar/catalog/1", "/en", "/en/accountant"]) {
      expect(isPrivatePath(path)).toBe(false);
    }
  });

  it("masks passwords, card and code fields and anything marked, and nothing else", () => {
    document.body.innerHTML = `
      <input id="password" type="password" /><input id="card" autocomplete="cc-number" /><input id="code" autocomplete="one-time-code" />
      <div data-cobrowse="mask"><input id="emirates" /></div><input id="title" />`;
    const el = (id: string) => document.getElementById(id) as HTMLInputElement;
    expect(["password", "card", "code", "emirates"].every((id) => isMaskedElement(el(id)))).toBe(true);
    expect(isMaskedElement(el("title"))).toBe(false);
    expect(maskInput("784-1990", el("emirates"))).toBe("********");
    expect(maskInput("Printer", el("title"))).toBe("Printer");
  });

  it("carries out clicks only with control, never sending forms, in masked fields or out of the portal", () => {
    document.body.innerHTML = `
      <form><button id="send" type="submit">Send</button><button id="add" type="button">Add</button></form>
      <a id="out" href="https://example.org/x">Out</a><a id="in" href="/en/catalog">In</a>
      <div data-cobrowse="mask"><button id="secret" type="button">Secret</button></div>`;
    const el = (id: string) => document.getElementById(id);
    const origin = window.location.origin;
    expect(clickRefusal(el("add"), false, "/en/catalog", origin)).toBe("no-control");
    expect(clickRefusal(el("add"), true, "/en/payments/1", origin)).toBe("private-page");
    expect(clickRefusal(el("send"), true, "/en/catalog", origin)).toBe("submit");
    expect(clickRefusal(el("out"), true, "/en/catalog", origin)).toBe("outside");
    expect(clickRefusal(el("secret"), true, "/en/catalog", origin)).toBe("masked");
    expect(clickRefusal(null, true, "/en/catalog", origin)).toBe("not-found");
    expect(clickRefusal(el("add"), true, "/en/catalog", origin)).toBeNull();
    expect(clickRefusal(el("in"), true, "/en/catalog", origin)).toBeNull();
  });

  it("types only into text fields that are not masked, as a person would", () => {
    document.body.innerHTML = `<input id="title" /><input id="pw" type="password" /><input id="box" type="checkbox" /><textarea id="notes"></textarea>`;
    const el = (id: string) => document.getElementById(id) as HTMLInputElement;
    expect(typeRefusal(el("pw"), true, "/en/catalog")).toBe("masked");
    expect(typeRefusal(el("box"), true, "/en/catalog")).toBe("not-typeable");
    expect(typeRefusal(el("title"), false, "/en/catalog")).toBe("no-control");
    expect(typeRefusal(el("notes"), true, "/en/catalog")).toBeNull();
    const seen: string[] = [];
    el("title").addEventListener("input", (e) => seen.push((e.target as HTMLInputElement).value));
    typeInto(el("title"), "Laptop");
    expect(el("title").value).toBe("Laptop");
    expect(seen).toEqual(["Laptop"]);
  });

  it("starts a new batch at every full snapshot and keeps batches small", () => {
    const events = [{ type: 3 }, { type: 3 }, { type: 4 }, { type: 2 }, { type: 3 }];
    expect(splitBatches(events)).toEqual([
      { events: [{ type: 3 }, { type: 3 }], snapshot: false },
      { events: [{ type: 4 }, { type: 2 }, { type: 3 }], snapshot: true },
    ]);
    expect(splitBatches(Array.from({ length: 1001 }, () => ({ type: 3 }))).map((b) => b.events.length)).toEqual([500, 500, 1]);
  });
});

describe("co-browse screens (task S2)", () => {
  it("asks the requester first, naming the agent and what stays hidden, and sends the answer", async () => {
    const calls: { url: string; init?: RequestInit }[] = [];
    vi.stubGlobal("fetch", vi.fn((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      if (url.endsWith("/accept")) return json(session({ state: "Active", acceptedAt: "2026-12-14T08:01:00Z" }));
      if (url.includes("/commands") || url.includes("/events")) return json({ state: "Active", control: "None", items: [] });
      return json(session());
    }));
    wrap(<CobrowseHost csrfToken="csrf" />);
    expect(await screen.findByRole("dialog", { name: "Aisha Agent asks to see this tab" })).toBeInTheDocument();
    expect(screen.getByText(/Passwords, personal details in forms/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Allow viewing" }));
    expect(await screen.findByTestId("cobrowse-bar")).toHaveTextContent("Aisha Agent is viewing this tab");
    expect(calls.find((c) => c.url.endsWith("/accept"))?.init?.method).toBe("POST");
    expect(screen.getByRole("button", { name: "Stop sharing" })).toBeInTheDocument();
  });

  it("asks a second time before control and lets the requester take it back", async () => {
    let current = session({ state: "Active", control: "Requested" });
    vi.stubGlobal("fetch", vi.fn((url: string, init?: RequestInit) => {
      if (url.endsWith("/control")) {
        const granted = JSON.parse(String(init?.body)).granted as boolean;
        current = { ...current, control: granted ? "Granted" : "None" };
        return json(current);
      }
      if (url.includes("/commands") || url.includes("/events")) return json({ state: "Active", control: current.control, items: [] });
      return json(current);
    }));
    window.sessionStorage.setItem("zelvo.cobrowse.session", current.id);
    wrap(<CobrowseHost csrfToken="csrf" />, "ar");
    expect(await screen.findByRole("dialog", { name: "يطلب Aisha Agent النقر والكتابة نيابةً عنكم" })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "السماح بالتحكم" }));
    fireEvent.click(await screen.findByRole("button", { name: "استعادة التحكم" }));
    await waitFor(() => expect(screen.getByTestId("cobrowse-bar")).toHaveTextContent("يطّلع Aisha Agent على هذه الصفحة"));
  });

  it("leaves the person's other tabs alone: only the tab that allowed it is mirrored and shows the bar", async () => {
    const urls: string[] = [];
    vi.stubGlobal("fetch", vi.fn((url: string) => {
      urls.push(url);
      return json(session({ state: "Active", control: "Requested" }));
    }));
    wrap(<CobrowseHost csrfToken="csrf" />);
    await waitFor(() => expect(urls.some((u) => u.endsWith("/me/cobrowse"))).toBe(true));
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByTestId("cobrowse-bar")).not.toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(urls.some((u) => u.includes("/events") || u.includes("/commands"))).toBe(false);
  });

  it("asks once per page, not again when the live channel connects, and again after it was offline", async () => {
    const fetch = vi.fn(() => Promise.resolve(new Response(null, { status: 204 })));
    vi.stubGlobal("fetch", fetch);
    live.status = "connecting";
    const view = wrap(<CobrowseHost csrfToken="csrf" />);
    await waitFor(() => expect(fetch).toHaveBeenCalledTimes(1));
    live.status = "live";
    view.rerender(<NextIntlClientProvider locale="en" messages={en}><CobrowseHost csrfToken="csrf" /></NextIntlClientProvider>);
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(fetch).toHaveBeenCalledTimes(1);
    live.status = "offline";
    view.rerender(<NextIntlClientProvider locale="en" messages={en}><CobrowseHost csrfToken="csrf" /></NextIntlClientProvider>);
    live.status = "live";
    view.rerender(<NextIntlClientProvider locale="en" messages={en}><CobrowseHost csrfToken="csrf" /></NextIntlClientProvider>);
    await waitFor(() => expect(fetch).toHaveBeenCalledTimes(2));
  });

  it("shows nothing when no one asks", async () => {
    const fetch = vi.fn(() => Promise.resolve(new Response(null, { status: 204 })));
    vi.stubGlobal("fetch", fetch);
    wrap(<CobrowseHost csrfToken="csrf" />);
    await waitFor(() => expect(fetch).toHaveBeenCalled());
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.queryByTestId("cobrowse-bar")).not.toBeInTheDocument();
  });

  it("makes a Get help code shown in the person's digits and read out digit by digit", async () => {
    vi.stubGlobal("fetch", vi.fn(() => json({ sessionId: "s1", code: "042917", expiresAt: "2026-12-14T08:10:00Z" })));
    wrap(<GetHelpCode csrfToken="csrf" digits="arab" />, "ar");
    fireEvent.click(screen.getByRole("button", { name: "إنشاء رمز" }));
    expect(await screen.findByTestId("get-help-code-value")).toHaveTextContent("٠٤٢٩١٧");
    expect(screen.getByText("0 4 2 9 1 7")).toBeInTheDocument();
  });

  it("joins with a code typed in Arabic-Indic digits and explains a wrong one", async () => {
    const bodies: unknown[] = [];
    vi.stubGlobal("fetch", vi.fn((_url: string, init?: RequestInit) => {
      bodies.push(JSON.parse(String(init?.body)));
      return bodies.length === 1
        ? json({ code: "cobrowse-code-unknown" }, 404)
        : json(session({ id: "s9" }));
    }));
    wrap(<JoinWithCode csrfToken="csrf" />);
    const input = screen.getByLabelText("Code");
    fireEvent.change(input, { target: { value: "12" } });
    fireEvent.click(screen.getByRole("button", { name: "Join" }));
    expect(await screen.findByText("Enter the six digits of the code.")).toBeInTheDocument();
    fireEvent.change(input, { target: { value: "١٢٣ ٤٥٦" } });
    fireEvent.click(screen.getByRole("button", { name: "Join" }));
    expect(await screen.findByText(/No one is waiting with this code/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Join" }));
    await waitFor(() => expect(push).toHaveBeenCalledWith("/cobrowse/s9"));
    expect(bodies[0]).toEqual({ code: "123456" });
  });
});
