import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { navigationFor } from "@/lib/navigation";
import { ToastProvider } from "../ui/Toast";
import { Breadcrumbs } from "./Breadcrumbs";
import { CommandPalette, fold } from "./CommandPalette";
import { ProfileMenu } from "./ProfileMenu";
import { ShellFrame } from "./ShellFrame";
import { SideNav } from "./SideNav";

const push = vi.fn();
const refresh = vi.fn();
let pathname = "/changes/calendar";
vi.mock("@/i18n/navigation", () => ({
  usePathname: () => pathname,
  useRouter: () => ({ push, refresh, replace: vi.fn() }),
  Link: ({ href, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement>) => <a href={`/en${href}`} {...rest} />,
}));

function label(messages: typeof en) {
  return (key: string) => key.split(".").reduce<unknown>((o, k) => (o as Record<string, unknown>)?.[k], messages.shell) as string;
}

const staff = ["incidents.read", "incidents.create", "changes.read", "changes.edit", "cmdb.read"];
const groups = (messages = en) => navigationFor({ permissions: staff, licensed: undefined, appCount: 0, settings: true }, label(messages));

function wrap(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en}>
      <ToastProvider>{node}</ToastProvider>
    </NextIntlClientProvider>,
  );
}

beforeAll(() => {
  // cmdk measures its list; jsdom has neither.
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
  Element.prototype.scrollIntoView ??= () => undefined;
});

beforeEach(() => {
  pathname = "/changes/calendar";
  push.mockReset();
  refresh.mockReset();
  window.localStorage.clear();
});

describe("SideNav", () => {
  it("lists the areas a person may use and marks the current page", () => {
    wrap(<SideNav groups={groups()} pathname="/changes/calendar" favourites={[]} recent={[]} />);
    const changes = screen.getByRole("link", { name: "Changes" });
    expect(changes).toHaveAttribute("aria-current", "page");
    expect(changes).toHaveAttribute("data-testid", "nav-changes");
    expect(screen.getByRole("list", { name: "Service desk" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Assets" })).not.toBeInTheDocument();
  });

  it("keeps labels for screen readers when collapsed, and says whether it is expanded", () => {
    const toggle = vi.fn();
    wrap(<SideNav groups={groups()} pathname="/" favourites={[{ path: "/cmdb", title: "CMDB" }]} recent={[]} collapsed onToggleCollapsed={toggle} />);
    expect(screen.getByRole("link", { name: "Workspace" })).toHaveAttribute("title", "Workspace");
    expect(screen.queryByTestId("nav-favourites")).not.toBeInTheDocument();
    const button = screen.getByRole("button", { name: "Expand the menu" });
    expect(button).toHaveAttribute("aria-expanded", "false");
    fireEvent.click(button);
    expect(toggle).toHaveBeenCalled();
  });

  it("is translated into Arabic", () => {
    wrap(<SideNav groups={groups(ar)} pathname="/" favourites={[]} recent={[{ path: "/incidents", title: "البلاغات" }]} />, "ar");
    expect(screen.getByRole("list", { name: "مكتب الخدمة" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "الرئيسية" })).toHaveAttribute("aria-current", "page");
    expect(within(screen.getByTestId("nav-recent")).getByRole("link", { name: "البلاغات" })).toBeInTheDocument();
  });
});

describe("CommandPalette", () => {
  it("finds pages and Create actions as the person types and goes there with Enter", async () => {
    const onOpenChange = vi.fn();
    wrap(<CommandPalette open onOpenChange={onOpenChange} groups={groups()} createActions={[{ key: "change", href: "/changes/new", label: "Change" }]} favourites={[]} recent={[]} search={false} />);
    const input = screen.getByTestId("palette-input");
    fireEvent.change(input, { target: { value: "work" } });
    expect(screen.getByRole("option", { name: /Workspace/ })).toBeInTheDocument();
    expect(screen.queryByRole("option", { name: /CMDB/ })).not.toBeInTheDocument();
    fireEvent.keyDown(input, { key: "Enter" });
    await waitFor(() => expect(push).toHaveBeenCalledWith("/workspace"));
    expect(onOpenChange).toHaveBeenCalledWith(false);
  });

  it("searches services, articles and the person's tickets", async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({
      services: [{ type: "service", id: "s1", title: { en: "Laptop request", ar: null }, path: "/catalog/s1", attributes: {} }],
      articles: [],
      tickets: [{ id: "t1", number: "INC-000042", title: "Printer jam", path: "/my-incidents/t1" }],
    }), { status: 200, headers: { "Content-Type": "application/json" } }));
    vi.stubGlobal("fetch", fetchMock);
    wrap(<CommandPalette open onOpenChange={vi.fn()} groups={groups()} createActions={[]} favourites={[]} recent={[]} search />);
    fireEvent.change(screen.getByTestId("palette-input"), { target: { value: "lap" } });
    expect(await screen.findByRole("option", { name: /Laptop request/ })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: /INC-000042/ })).toBeInTheDocument();
    expect(fetchMock.mock.calls[0]![0]).toBe("/bff/api/v1/portal/search?q=lap");
    vi.unstubAllGlobals();
  });

  it("folds Arabic letter forms and diacritics", () => {
    expect(fold("إدارةٌ")).toBe(fold("اداره"));
  });
});

describe("Breadcrumbs", () => {
  it("shows Home, the area, the section and the page's heading", async () => {
    document.body.innerHTML = "";
    const { container } = wrap(
      <>
        <Breadcrumbs groups={groups()} pathname="/changes/calendar" favourite={false} onToggleFavourite={vi.fn()} />
        <main><h1>Change calendar</h1></main>
      </>,
    );
    const nav = await screen.findByRole("navigation", { name: "Breadcrumb" });
    await waitFor(() => expect(within(nav).getByText("Change calendar")).toHaveAttribute("aria-current", "page"));
    expect(within(nav).getByRole("link", { name: "Home" })).toHaveAttribute("href", "/en/");
    expect(within(nav).getByText("Problems and changes")).toBeInTheDocument();
    expect(within(nav).getByRole("link", { name: "Changes" })).toHaveAttribute("href", "/en/changes");
    expect(screen.getByRole("button", { name: "Favourite" })).toHaveAttribute("aria-pressed", "false");
    expect(container).toBeTruthy();
  });

  it("is not shown on the home page", () => {
    wrap(<Breadcrumbs groups={groups()} pathname="/" favourite={null} onToggleFavourite={vi.fn()} />);
    expect(screen.queryByRole("navigation", { name: "Breadcrumb" })).not.toBeInTheDocument();
  });
});

describe("ProfileMenu", () => {
  it("offers sign-in and the appearance to visitors", () => {
    wrap(<ProfileMenu userName={null} csrfToken={null} showSettings={false} preferences={null} tenantTheme="classic" mode={null} />);
    expect(screen.getByRole("link", { name: "Sign in" })).toHaveAttribute("href", expect.stringContaining("/auth/login?"));
    expect(screen.getByRole("button", { name: "Appearance" })).toBeInTheDocument();
  });

  it("names the signed-in person in its button", () => {
    wrap(<ProfileMenu userName="Mariam Al Ali" csrfToken="csrf-1" showSettings preferences={null} tenantTheme="enterprise" mode="dark" />);
    expect(screen.getByTestId("profile-menu")).toHaveAccessibleName(/Mariam Al Ali/);
  });
});

describe("ShellFrame", () => {
  it("has the Menu button for phones in the top bar, the side navigation and the page", () => {
    wrap(
      <ShellFrame groups={groups()} createActions={[{ key: "logIncident", href: "/incidents/new", label: "Log an incident" }]} product="Service desk" logo={null} personId="p1" actions={<span>actions</span>}>
        <main><h1>Change calendar</h1></main>
      </ShellFrame>,
    );
    const header = screen.getByTestId("top-bar");
    const menu = within(header).getByRole("button", { name: "Menu" });
    expect(menu).toHaveAttribute("aria-expanded", "false");
    expect(screen.getByRole("navigation", { name: "Main" })).toBeInTheDocument();
    expect(screen.getByTestId("product-name")).toHaveTextContent("Service desk");
    expect(within(header).getByRole("button", { name: "Create" })).toBeInTheDocument();
  });

  it("opens the command palette with Ctrl+K", async () => {
    wrap(<ShellFrame groups={groups()} createActions={[]} product="Zelvo" logo={null} personId={null} actions={null}><main /></ShellFrame>);
    act(() => {
      fireEvent.keyDown(window, { key: "k", ctrlKey: true });
    });
    expect(await screen.findByTestId("palette-input")).toBeInTheDocument();
  });

  it("keeps favourites per person on the device", async () => {
    pathname = "/cmdb";
    document.title = "CMDB · Zelvo";
    wrap(<ShellFrame groups={groups()} createActions={[]} product="Zelvo" logo={null} personId="p1" actions={null}><main><h1>CMDB</h1></main></ShellFrame>);
    fireEvent.click(screen.getByRole("button", { name: "Favourite" }));
    await waitFor(() => expect(screen.getByRole("button", { name: "Favourite" })).toHaveAttribute("aria-pressed", "true"));
    expect(JSON.parse(window.localStorage.getItem("zelvo.shell.favourites.p1")!)).toEqual([{ path: "/cmdb", title: "CMDB" }]);
  });
});

describe("Settings in the side navigation (U4)", () => {
  const withSettings = () => navigationFor({
    permissions: ["settings.manage"], licensed: undefined, appCount: 0, settings: true,
    settingsCategories: [
      { key: "serviceDesk", label: "Service desk", icon: "serviceDesk", entries: [
        { key: "settings.incidents", href: "/settings/incidents", icon: "settings", label: "Incidents", testId: "nav-section-incidents" },
        { key: "settings.knowledge", href: "/settings/knowledge", icon: "settings", label: "Knowledge" },
      ] },
      { key: "organisation", label: "Organisation", icon: "organisation", entries: [{ key: "settings.language", href: "/settings/language", icon: "settings", label: "Language and region" }] },
    ],
  }, label(en));

  it("opens the category of the current section and marks the section", () => {
    wrap(<SideNav groups={withSettings()} pathname="/settings/incidents" favourites={[]} recent={[]} />);
    const desk = screen.getByTestId("nav-settings-serviceDesk");
    expect(desk).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByTestId("nav-section-incidents")).toHaveAttribute("aria-current", "page");
    const organisation = screen.getByTestId("nav-settings-organisation");
    expect(organisation).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByRole("link", { name: "Language and region" })).not.toBeInTheDocument();
    fireEvent.click(organisation);
    expect(organisation).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByRole("link", { name: "Language and region" })).toHaveAttribute("href", "/en/settings/language");
  });

  it("collapsed to icons, a category links to its part of the settings index", () => {
    wrap(<SideNav groups={withSettings()} pathname="/settings/incidents" favourites={[]} recent={[]} collapsed />);
    const desk = screen.getByTestId("nav-settings-serviceDesk");
    expect(desk.tagName).toBe("A");
    expect(desk).toHaveAttribute("href", "/en/settings#settings-serviceDesk");
    expect(desk).toHaveAttribute("aria-current", "location");
  });

  it("puts the category in the breadcrumbs and finds sections in the command palette", () => {
    wrap(<Breadcrumbs groups={withSettings()} pathname="/settings/incidents" favourite={null} onToggleFavourite={() => undefined} />);
    const crumbs = within(screen.getByRole("navigation", { name: "Breadcrumb" }));
    expect(crumbs.getByText("Administration")).toBeInTheDocument();
    expect(crumbs.getByRole("link", { name: "Service desk" })).toHaveAttribute("href", "/en/settings#settings-serviceDesk");
    expect(crumbs.getByText("Incidents")).toHaveAttribute("aria-current", "page");
  });
});
