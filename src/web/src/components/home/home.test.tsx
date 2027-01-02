import { render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes, ReactNode } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { chooseHome, homesFor } from "@/lib/home";
import { FigureTile, HomeSwitch } from "./HomeParts";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement>) => <a href={`/en${href}`} {...rest} />,
}));

const wrap = (node: ReactNode, locale: "en" | "ar" = "en") =>
  render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en}>{node}</NextIntlClientProvider>);

const person = (permissions: string[], roles: string[] = [], lead = false) => ({
  permissions,
  roles: roles.map((key) => ({ key, name: { en: key, ar: key, missing: [] }, requiresMfa: false })),
  groups: [{ id: "g", name: { en: "Desk", ar: "المكتب", missing: [] }, isLead: lead }],
});

describe("homes per role (UI-4, decision 7)", () => {
  it("follows the highest role: team lead, then agent, then the portal", () => {
    expect(homesFor(null)).toEqual(["portal"]);
    expect(homesFor(person([]))).toEqual(["portal"]);
    expect(homesFor(person(["incidents.read"]))).toEqual(["agent", "portal"]);
    expect(homesFor(person(["incidents.read"], ["team-lead"]))).toEqual(["lead", "agent", "portal"]);
    // Leading a group counts as the team lead role.
    expect(homesFor(person(["requests.read"], [], true))).toEqual(["lead", "agent", "portal"]);
    // Leading without working on tickets gives no staff home.
    expect(homesFor(person([], ["team-lead"]))).toEqual(["portal"]);
    // Task U4: administrators get their own home first.
    expect(homesFor(person(["settings.manage", "incidents.read"], ["team-lead"]))).toEqual(["admin", "lead", "agent", "portal"]);
    expect(homesFor(person(["installation.manage"]))).toEqual(["admin", "portal"]);
    // Task T2: a client's administrator.
    expect(homesFor({ ...person(["reports.all", "users.manage"], ["client-admin"]), clientId: "c1" })).toEqual(["client", "portal"]);
    expect(homesFor(person(["reports.all"]))).toEqual(["portal"]);
  });

  it("opens the home asked for only when the person has it", () => {
    expect(chooseHome(["agent", "portal"], "portal")).toBe("portal");
    expect(chooseHome(["agent", "portal"], "lead")).toBe("agent");
    expect(chooseHome(["portal"], undefined)).toBe("portal");
  });

  it("the switch marks the current home and is left out for one home", () => {
    const { rerender } = wrap(<HomeSwitch homes={["lead", "agent", "portal"]} current="agent" />, "ar");
    const nav = screen.getByRole("navigation", { name: "الصفحات الرئيسية" });
    expect(within(nav).getByRole("link", { name: "عملي" })).toHaveAttribute("aria-current", "page");
    expect(within(nav).getByRole("link", { name: "قائد الفريق" })).toHaveAttribute("href", "/en/?home=lead");
    rerender(<NextIntlClientProvider locale="en" messages={en}><HomeSwitch homes={["portal"]} current="portal" /></NextIntlClientProvider>);
    expect(screen.queryByRole("navigation")).toBeNull();
  });

  it("figure tiles show the number in the person's digits, or a dash when it could not be loaded", () => {
    wrap(
      <>
        <FigureTile label="SLA breached" value={12} href="/incidents?sla=breached" tone="bad" display={{ locale: "ar", digits: "arab", calendar: "gregory", timeZone: "Asia/Dubai" }} />
        <FigureTile label="My approvals" value={null} href="/approvals" display={{ locale: "en", digits: "latn", calendar: "gregory", timeZone: "Asia/Dubai" }} />
      </>,
    );
    expect(screen.getByRole("link", { name: /SLA breached/ })).toHaveTextContent("١٢");
    expect(screen.getByRole("link", { name: /My approvals/ })).toHaveTextContent("—");
  });
});
